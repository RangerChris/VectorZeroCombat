# build from the repo root so the slnx resolves both projects
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY VectorZeroCombat.slnx backend/ ./
COPY backend/ ./backend/
RUN dotnet publish backend/VectorZeroCombat.Api.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "VectorZeroCombat.Api.dll"]
