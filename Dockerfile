# Railway builds this from the repository root (the folder with Qartuli-Dasi.csproj).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Qartuli-Dasi.csproj ./
RUN dotnet restore Qartuli-Dasi.csproj
COPY . .
RUN dotnet publish Qartuli-Dasi.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_ENVIRONMENT=Production
USER app
ENTRYPOINT ["dotnet", "Qartuli-Dasi.dll"]
