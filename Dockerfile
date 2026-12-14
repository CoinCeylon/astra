FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ASono.csproj .
RUN dotnet restore -p:Postgres=true
COPY . .
RUN dotnet publish --no-restore -p:Postgres=true -c Release -o /out
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_URLS=http://+:8080
ENTRYPOINT ["dotnet","ASono.dll"]
