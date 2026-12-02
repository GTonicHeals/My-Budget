# syntax=docker/dockerfile:1

# 1. Build the React frontend (Vite, base path /money/) into dist/.
FROM node:22 AS web
WORKDIR /src
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
RUN npm run build

# 2. Publish the ASP.NET Core server with the frontend bundled into wwwroot/money.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS publish
WORKDIR /src
COPY server/ server/
COPY --from=web /src/dist/ dist/
RUN dotnet publish server/MyBudget.Api -c Release -o /app

# 3. Runtime image.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=publish /app ./
# App_Data holds the SQLite database and the Data Protection keys; mount a volume here.
RUN mkdir -p /app/App_Data && chown -R $APP_UID /app/App_Data
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "MyBudget.Api.dll"]
