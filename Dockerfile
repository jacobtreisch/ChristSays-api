# Christ Says API. Coolify builds this file from the repo root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ChristSays.sln ./
COPY src/ChristSays.Core/ChristSays.Core.csproj src/ChristSays.Core/
COPY src/ChristSays.Api/ChristSays.Api.csproj src/ChristSays.Api/
RUN dotnet restore src/ChristSays.Api/ChristSays.Api.csproj
COPY src/ src/
RUN dotnet publish src/ChristSays.Api/ChristSays.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_RUNNING_IN_CONTAINER=true
EXPOSE 8080
USER $APP_UID
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
  CMD ["dotnet", "ChristSays.Api.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "ChristSays.Api.dll"]
