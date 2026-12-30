FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/BudgetPlan.Web/BudgetPlan.Web.csproj src/BudgetPlan.Web/
RUN dotnet restore src/BudgetPlan.Web/BudgetPlan.Web.csproj
COPY src/BudgetPlan.Web/ src/BudgetPlan.Web/
RUN dotnet publish src/BudgetPlan.Web/BudgetPlan.Web.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
RUN mkdir -p /data && chown "$APP_UID:$APP_UID" /data
COPY --from=build /app/publish/ ./
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DataDirectory=/data
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "BudgetPlan.Web.dll"]
