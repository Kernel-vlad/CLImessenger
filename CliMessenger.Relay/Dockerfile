FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY CliMessenger.Core/CliMessenger.Core.csproj CliMessenger.Core/
COPY CliMessenger.Relay/CliMessenger.Relay.csproj CliMessenger.Relay/
RUN dotnet restore CliMessenger.Relay/CliMessenger.Relay.csproj

COPY CliMessenger.Core/ CliMessenger.Core/
COPY CliMessenger.Relay/ CliMessenger.Relay/
RUN dotnet publish CliMessenger.Relay/CliMessenger.Relay.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "CliMessenger.Relay.dll"]
