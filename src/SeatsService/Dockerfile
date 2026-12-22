# Build from the repository root:
#   docker build -f src/SeatsService/Dockerfile -t seats-service-4164:1.0.0 .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY Directory.Build.props assignment-config.json ./
COPY protos/ protos/
COPY src/SeatsService/SeatsService.csproj src/SeatsService/
RUN dotnet restore src/SeatsService/SeatsService.csproj
COPY src/SeatsService/ src/SeatsService/
RUN dotnet publish src/SeatsService/SeatsService.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 5001
ENTRYPOINT ["dotnet", "SeatsService.dll"]
