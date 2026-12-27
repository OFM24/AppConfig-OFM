FROM mcr.microsoft.com/dotnet/sdk:10.0 AS compilacion
WORKDIR /repo
COPY Directory.Build.props nuget.config ./
COPY src/AppConfig.Domain/*.csproj src/AppConfig.Domain/
COPY src/AppConfig.Application/*.csproj src/AppConfig.Application/
COPY src/AppConfig.MySql/*.csproj src/AppConfig.MySql/
COPY src/AppConfig.Api/*.csproj src/AppConfig.Api/
RUN dotnet restore src/AppConfig.Api
COPY src/ src/
RUN dotnet publish src/AppConfig.Api -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=compilacion /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "AppConfig.Api.dll"]
