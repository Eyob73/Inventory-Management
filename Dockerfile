# Stage 1: Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy solution and restore dependencies
COPY ["Inventory-Management.slnx", "./"]
COPY ["Inventory-Management.Api/Inventory-Management.Api.csproj", "Inventory-Management.Api/"]
COPY ["Inventory-Management.Application/Inventory-Management.Application.csproj", "Inventory-Management.Application/"]
COPY ["Inventory-Management.Domain/Inventory-Management.Domain.csproj", "Inventory-Management.Domain/"]
COPY ["Inventory-Management.Infrastructure/Inventory-Management.Infrastructure.csproj", "Inventory-Management.Infrastructure/"]
RUN dotnet restore "Inventory-Management.Api/Inventory-Management.Api.csproj"

# Copy the remaining source code and build
COPY . .
WORKDIR "/src/Inventory-Management.Api"
RUN dotnet build "Inventory-Management.Api.csproj" -c Release -o /app/build

# Stage 2: Publish
FROM build AS publish
RUN dotnet publish "Inventory-Management.Api.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Stage 3: Run
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Install Kerberos library to prevent Npgsql from crashing (Error 139 / libgssapi_krb5.so.2)
RUN apt-get update && apt-get install -y libgssapi-krb5-2 && rm -rf /var/lib/apt/lists/*

COPY --from=publish /app/publish .

# Cloud platforms (e.g., AletCloud, Render) inject PORT dynamically at runtime.
# Expand PORT at container startup and bind to 0.0.0.0 so platform health checks succeed.
EXPOSE 8080

ENTRYPOINT ["sh", "-c", "export ASPNETCORE_URLS=\"http://0.0.0.0:${PORT:-8080}\"; unset ASPNETCORE_HTTP_PORTS; exec dotnet Inventory-Management.Api.dll"]
