# Stage 1: Build & Publish
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    NUGET_XMLDOC_MODE=skip

# Copy solution and restore dependencies
COPY ["Inventory-Management.slnx", "./"]
COPY ["Inventory-Management.Api/Inventory-Management.Api.csproj", "Inventory-Management.Api/"]
COPY ["Inventory-Management.Application/Inventory-Management.Application.csproj", "Inventory-Management.Application/"]
COPY ["Inventory-Management.Domain/Inventory-Management.Domain.csproj", "Inventory-Management.Domain/"]
COPY ["Inventory-Management.Infrastructure/Inventory-Management.Infrastructure.csproj", "Inventory-Management.Infrastructure/"]
RUN dotnet restore "Inventory-Management.Api/Inventory-Management.Api.csproj" --disable-parallel

# Copy the remaining source code and publish in a single pass (lower RAM/time on cloud builders)
COPY . .
WORKDIR "/src/Inventory-Management.Api"
RUN dotnet publish "Inventory-Management.Api.csproj" -c Release --no-restore -o /app/publish /p:UseAppHost=false /p:UseSharedCompilation=false -m:1

# Stage 2: Run
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Install Kerberos library to prevent Npgsql from crashing (Error 139 / libgssapi_krb5.so.2)
RUN apt-get update && apt-get install -y libgssapi-krb5-2 && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

# Cloud platforms (e.g., AletCloud, Render) inject PORT dynamically at runtime.
# Expand PORT at container startup and bind to 0.0.0.0 so platform health checks succeed.
EXPOSE 8080

ENTRYPOINT ["sh", "-c", "export ASPNETCORE_URLS=\"http://0.0.0.0:${PORT:-8080}\"; unset ASPNETCORE_HTTP_PORTS; exec dotnet Inventory-Management.Api.dll"]
