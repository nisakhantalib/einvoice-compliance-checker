# Build:  docker build -t semak .
# Run:    docker run -p 8080:8080 -e Database__ConnectionString=... -e DocumentStore__MongoConnectionString=... semak
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY . .
RUN dotnet publish src/Semak.Web/Semak.Web.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Semak.Web.dll"]
