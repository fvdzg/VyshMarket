# ВышМаркет

Домашнее задание №4 по КПО: асинхронное межсервисное взаимодействие.
Две микросервисные части маркетплейса (оплаты и заказы) и API Gateway.

## Архитектура

```
Клиент ──► API Gateway ──► Orders Service ──► orders-db
              (YARP)   └─► Payments Service ──► payments-db

Orders   ──[payments.requests]──────► Payments
Orders   ◄──[orders.payment-results]── Payments
```

- **API Gateway** (YARP) только маршрутизирует запросы: `/api/orders/**` в Orders, `/api/payments/**` в Payments.
- **Orders Service** создаёт заказы, показывает список заказов и статус заказа.
- **Payments Service** создаёт счета, пополняет их, показывает баланс и списывает деньги за заказы.
- **VyshMarket.Common** хранит общие контракты сообщений, код работы с RabbitMQ и универсальный отправщик outbox.
- **RabbitMQ** служит брокером сообщений. **PostgreSQL**: у каждого сервиса своя БД.

Идентификатор пользователя передаётся в заголовке `X-User-Id`. У одного пользователя не более одного счёта.

## Сценарий создания заказа

1. Пользователь вызывает `POST /api/orders`. Orders одной транзакцией сохраняет заказ со статусом `NEW` и задачу на оплату в таблицу `OutboxMessages` (Transactional Outbox, часть 1). Клиент сразу получает ответ.
2. Фоновый `OutboxPublisher` Orders читает неотправленные задачи и публикует их в очередь `payments.requests` с подтверждением брокера, затем помечает как отправленные (Outbox, часть 2).
3. Payments получает сообщение и в одной транзакции БД выполняет всё остальное: записывает сообщение в `InboxMessages`, списывает деньги, пишет `Payments` и кладёт событие о результате в свой `OutboxMessages` (Inbox + Outbox). Затем подтверждает сообщение брокеру.
   - Нет счёта: событие неудачи (`Account not found`).
   - Не хватает денег: событие неудачи (`Insufficient funds`).
   - Деньги списаны: событие успеха.
4. `OutboxPublisher` Payments отправляет событие в очередь `orders.payment-results`.
5. Orders получает результат и переводит заказ в `FINISHED` (успех) или `CANCELLED` (неудача). Операция идемпотентна, поэтому inbox в Orders не нужен.

## Отказоустойчивость

- **At-least-once.** Сообщение не теряется: оно сначала сохраняется в БД вместе с бизнес-данными (outbox), отправляется с publisher confirms и подтверждается получателем (`ack`) только после коммита. При ошибке обработки сообщение возвращается в очередь (`nack` с requeue).
- **Transactional Outbox** (Orders и Payments). Изменение данных и намерение отправить сообщение попадают в одну транзакцию. Нет ситуации, когда заказ создан, а задача на оплату потеряна.
- **Transactional Inbox** (Payments). Идентификатор сообщения (`MessageId`) хранится в таблице с уникальным ключом. Повторно доставленное сообщение не обрабатывается.
- **Effectively exactly-once при списании.** Дубликаты отсекаются на двух уровнях: по `MessageId` в inbox и по `OrderId` в таблице `Payments` (один заказ, одно списание). Запись inbox, списание и событие результата сохраняются одной транзакцией.
- **Параллельные операции с балансом.** Используется CAS: поле `Version` счёта является concurrency token. Пополнение и списание выполняют `UPDATE ... WHERE Version = <прочитанная>`. Если конкурент успел раньше, операция перечитывает счёт и повторяется (до 5 попыток).
- **Повторная отправка из outbox.** Если сервис упал после публикации, но до пометки `SentAt`, сообщение уйдёт повторно с тем же `MessageId`. Получатель его отсечёт.

## API

Все запросы идут через шлюз: `http://localhost:8081`. Во всех запросах нужен заголовок `X-User-Id`.

| Метод | Путь | Описание |
|-------|------|----------|
| POST | `/api/payments/accounts` | Создать счёт (409, если уже есть) |
| POST | `/api/payments/accounts/deposit` | Пополнить счёт, тело `{"amount": 1000}` |
| GET | `/api/payments/accounts/balance` | Посмотреть баланс |
| POST | `/api/orders` | Создать заказ, тело `{"amount": 300, "description": "..."}` |
| GET | `/api/orders` | Список заказов пользователя |
| GET | `/api/orders/{id}` | Статус и данные заказа |

Статусы заказа: `NEW` (сразу после создания), `FINISHED` (оплата прошла), `CANCELLED` (оплата не удалась).

Коды ответов: 400 (нет заголовка `X-User-Id` или некорректная сумма), 404 (счёт или заказ не найден), 409 (счёт уже существует).

## Запуск

Для запуска нужен только Docker (Docker Desktop на Windows и macOS, Docker Engine с плагином Compose на Linux). Установленный .NET для запуска не требуется: сборка выполняется внутри контейнеров.

Команды одинаковы для Windows, macOS и Linux. Выполняйте их в корне репозитория:

```
docker compose up --build
```

Запуск в фоне и проверка состояния:

```
docker compose up -d --build
docker compose ps
```

Первая сборка занимает несколько минут: скачиваются образы. Дождитесь, пока все 6 контейнеров перейдут в состояние `running` или `healthy`.

Остановка с удалением данных:

```
docker compose down -v
```

Порты на компьютере: шлюз `8081` (внутри контейнера `8080`), RabbitMQ `5672`, веб-интерфейс RabbitMQ `15672` (логин и пароль `guest`), БД платежей `5433`, БД заказов `5434`.

Если какой-то порт занят, поменяйте левое число в `ports` нужного сервиса в `docker-compose.yml`. Для шлюза также поменяйте значение переменной `baseUrl` в Postman-коллекции и адреса в примерах ниже.

## Проверка

### Вариант 1. Postman (любая ОС)

Импортируйте `VyshMarket.postman_collection.json` и выполните запросы по порядку: создать счёт, пополнить, создать заказ, посмотреть статус. Статус заказа обновляется асинхронно, обычно в течение пары секунд. В папке «Неуспешные сценарии» лежат два запроса, после которых заказ получает статус `CANCELLED`: сумма больше баланса и пользователь без счёта.

### Вариант 2. curl (macOS и Linux, bash или zsh)

```bash
curl -X POST localhost:8081/api/payments/accounts -H "X-User-Id: user-1"
curl -X POST localhost:8081/api/payments/accounts/deposit -H "X-User-Id: user-1" -H "Content-Type: application/json" -d '{"amount": 1000}'
curl -X POST localhost:8081/api/orders -H "X-User-Id: user-1" -H "Content-Type: application/json" -d '{"amount": 300, "description": "Новогодний набор"}'
sleep 3
curl localhost:8081/api/orders -H "X-User-Id: user-1"
curl localhost:8081/api/payments/accounts/balance -H "X-User-Id: user-1"
```

### Вариант 3. PowerShell (Windows)

```powershell
$h = @{ "X-User-Id" = "user-1" }
Invoke-RestMethod -Method Post -Uri http://localhost:8081/api/payments/accounts -Headers $h
Invoke-RestMethod -Method Post -Uri http://localhost:8081/api/payments/accounts/deposit -Headers $h -ContentType "application/json" -Body '{"amount": 1000}'

$body = [System.Text.Encoding]::UTF8.GetBytes('{"amount": 300, "description": "Новогодний набор"}')
Invoke-RestMethod -Method Post -Uri http://localhost:8081/api/orders -Headers $h -ContentType "application/json; charset=utf-8" -Body $body

Start-Sleep -Seconds 3
Invoke-RestMethod -Method Get -Uri http://localhost:8081/api/orders -Headers $h
Invoke-RestMethod -Method Get -Uri http://localhost:8081/api/payments/accounts/balance -Headers $h
```

В Windows PowerShell тело запроса с русским текстом отправляется в UTF-8 через `GetBytes`, иначе описание заказа превратится в `?????`.

Ожидаемый результат для любого варианта: заказ в статусе `FINISHED`, баланс 700.

### Неуспешная оплата

Создайте заказ на сумму больше баланса, например 1000000. Через пару секунд он получит статус `CANCELLED`, баланс не изменится. То же произойдёт для пользователя без счёта (любой другой `X-User-Id`, для которого не создан счёт).

### Устойчивость к остановке сервиса

1. Остановите Payments: `docker compose stop payments-service`.
2. Создайте заказ. Он остаётся в статусе `NEW`, потому что оплачивать его некому.
3. Запустите Payments: `docker compose start payments-service`. Через несколько секунд заказ станет `FINISHED`. Сообщение дождалось сервиса в очереди и не потерялось.

### Как проверить идемпотентность вручную

1. Создайте заказ (сумма 300 при балансе 1000), дождитесь статуса `FINISHED`. Баланс станет 700.
2. Откройте `http://localhost:15672`, раздел Queues, очередь `payments.requests`, блок Publish message.
3. В поле Properties укажите `message_id=<любой GUID>`. Новый GUID можно получить так: `uuidgen` (macOS и Linux) или `[guid]::NewGuid()` (PowerShell). В Payload вставьте (имена полей с большой буквы):
   `{"OrderId":"<id заказа>","UserId":"user-1","Amount":300}`
4. Отправьте сообщение несколько раз, в том числе с другим `message_id`. Баланс останется 700: повторное списание за тот же заказ не произойдёт.

## Тесты

Для тестов нужен .NET 10 SDK. Выполняйте в корне репозитория (команда одинакова для всех ОС):

```
dotnet test
```

Тесты Payments (`tests/PaymentsService.Tests`) работают на SQLite в памяти и не требуют Docker. Они проверяют: успешное списание, дубликат сообщения, дубликат заказа с другим `MessageId`, нехватку средств, отсутствие счёта и срабатывание CAS при конкурентном изменении баланса.

При сборке тестового проекта может появиться предупреждение `NU1903` про пакет SQLite. Оно относится только к тестовой зависимости и на работу системы не влияет.

## Структура проекта

```
src/
  VyshMarket.Common/   общие сообщения, очереди, RabbitMQ, OutboxPublisher
  PaymentsService/     счета, списание, inbox/outbox
  OrdersService/       заказы, outbox, обработка результата оплаты
  ApiGateway/          маршрутизация (YARP)
tests/
  PaymentsService.Tests/
docker-compose.yml
VyshMarket.postman_collection.json
```

## Допущения и ограничения

- Остатки на складе не моделируются.
- Схемы БД создаются при старте сервиса (`EnsureCreated`), миграций нет.
- Сообщение, которое всегда падает при обработке, возвращается в очередь бесконечно (dead-letter очереди нет).
- Аутентификации нет: `user_id` приходит из заголовка `X-User-Id`.
- В логах сервисов при старте может появиться сообщение `Cannot load library libgssapi_krb5.so.2`. Это безвредное уведомление драйвера PostgreSQL о Kerberos, которым мы не пользуемся.