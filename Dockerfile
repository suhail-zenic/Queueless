# syntax=docker/dockerfile:1

# ---------- 1. Build the React app ----------
FROM node:22-alpine AS web
WORKDIR /web
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/ ./
RUN npm run build

# ---------- 2. Build and publish the API ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
# Restore first so the dependency layer is cached between code changes.
COPY backend/global.json backend/Directory.Build.props ./
COPY backend/src/QueueLess.Domain/QueueLess.Domain.csproj src/QueueLess.Domain/
COPY backend/src/QueueLess.Application/QueueLess.Application.csproj src/QueueLess.Application/
COPY backend/src/QueueLess.Infrastructure/QueueLess.Infrastructure.csproj src/QueueLess.Infrastructure/
COPY backend/src/QueueLess.Api/QueueLess.Api.csproj src/QueueLess.Api/
RUN dotnet restore src/QueueLess.Api/QueueLess.Api.csproj
COPY backend/src/ src/
RUN dotnet publish src/QueueLess.Api/QueueLess.Api.csproj -c Release -o /app --no-restore

# ---------- 3. Runtime: one container serves the API and the React app ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /app ./
COPY --from=web /web/dist ./wwwroot
ENV ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "QueueLess.Api.dll"]
