# The API as a container image, for Docker. (deploy/deploy.ps1 builds the same
# image with the .NET SDK instead, so deploying needs no Docker.)
# Build from the backend folder:  docker build -t front-desk-api .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/FrontDesk.Api/FrontDesk.Api.csproj src/FrontDesk.Api/
RUN dotnet restore src/FrontDesk.Api/FrontDesk.Api.csproj
COPY src/ src/
RUN dotnet publish src/FrontDesk.Api/FrontDesk.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# The base image runs as a non-root user and listens on 8080.
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "FrontDesk.Api.dll"]
