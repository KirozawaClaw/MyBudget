# syntax=docker/dockerfile:1
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:8.0 AS build
ARG TARGETARCH
WORKDIR /src
COPY src/BudgetPlan.Web/BudgetPlan.Web.csproj src/BudgetPlan.Web/
RUN dotnet restore src/BudgetPlan.Web/BudgetPlan.Web.csproj -a "$TARGETARCH"
COPY src/BudgetPlan.Web/ src/BudgetPlan.Web/
RUN dotnet publish src/BudgetPlan.Web/BudgetPlan.Web.csproj -c Release -a "$TARGETARCH" \
    --self-contained false -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
LABEL org.opencontainers.image.source="https://github.com/KirozawaClaw/MyBudget"
RUN mkdir -p /data && chown "$APP_UID:$APP_UID" /data
COPY --from=build /app/publish/ ./
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DataDirectory=/data
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "BudgetPlan.Web.dll"]
