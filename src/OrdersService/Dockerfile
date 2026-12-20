FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/VyshMarket.Common/ src/VyshMarket.Common/
COPY src/OrdersService/ src/OrdersService/
RUN dotnet publish src/OrdersService/OrdersService.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "OrdersService.dll"]