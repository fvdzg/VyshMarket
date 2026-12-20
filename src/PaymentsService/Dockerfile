FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/VyshMarket.Common/ src/VyshMarket.Common/
COPY src/PaymentsService/ src/PaymentsService/
RUN dotnet publish src/PaymentsService/PaymentsService.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "PaymentsService.dll"]