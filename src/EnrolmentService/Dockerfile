# Build from the repository root:
#   docker build -f src/EnrolmentService/Dockerfile -t enrolment-service-4164:1.0.0 .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY Directory.Build.props assignment-config.json ./
COPY protos/ protos/
COPY src/EnrolmentService/EnrolmentService.csproj src/EnrolmentService/
RUN dotnet restore src/EnrolmentService/EnrolmentService.csproj
COPY src/EnrolmentService/ src/EnrolmentService/
RUN dotnet publish src/EnrolmentService/EnrolmentService.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080 8081
ENTRYPOINT ["dotnet", "EnrolmentService.dll"]
