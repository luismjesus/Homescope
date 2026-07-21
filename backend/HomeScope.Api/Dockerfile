FROM mcr.microsoft.com/dotnet/sdk:8.0-bookworm-slim AS build
WORKDIR /src

COPY backend/HomeScope.Api/HomeScope.Api.csproj backend/HomeScope.Api/
RUN dotnet restore backend/HomeScope.Api/HomeScope.Api.csproj

COPY backend/HomeScope.Api/ backend/HomeScope.Api/
RUN dotnet publish backend/HomeScope.Api/HomeScope.Api.csproj \
    --configuration Release \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0-bookworm-slim AS runtime
RUN apt-get update \
    && apt-get install --yes --no-install-recommends ca-certificates curl iproute2 iputils-ping \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://127.0.0.1:5080

HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
    CMD curl --fail --silent http://127.0.0.1:5080/health || exit 1

ENTRYPOINT ["dotnet", "HomeScope.Api.dll"]
