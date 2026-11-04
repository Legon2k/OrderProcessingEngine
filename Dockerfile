# ==========================================
# Stage 1: Build & Publish
# ==========================================
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src

# Copy CPM, Directory build props, and editorconfig for consistent analysis
COPY Directory.Build.props Directory.Packages.props .editorconfig* ./

# Copy all project files to restore dependencies
COPY src/OrderProcessingEngine.Domain/*.csproj src/OrderProcessingEngine.Domain/
COPY src/OrderProcessingEngine.Application/*.csproj src/OrderProcessingEngine.Application/
COPY src/OrderProcessingEngine.Infrastructure/*.csproj src/OrderProcessingEngine.Infrastructure/
COPY src/OrderProcessingEngine.Api/*.csproj src/OrderProcessingEngine.Api/

# Restore NuGet packages for the startup API project (and transitive dependencies)
RUN dotnet restore src/OrderProcessingEngine.Api/OrderProcessingEngine.Api.csproj

# Copy remaining source code
COPY src/ src/

# Build and publish application artifacts
WORKDIR /src/src/OrderProcessingEngine.Api
RUN dotnet publish OrderProcessingEngine.Api.csproj \
    -c $BUILD_CONFIGURATION \
    -o /app/publish \
    --no-restore \
    /p:UseAppHost=false

# ==========================================
# Stage 2: Production Runtime
# Ubuntu Chiseled delivers ultra-minimal attack surface and tiny footprint
# ==========================================
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS final
WORKDIR /app

# Switch to standard non-root user (UID 1654, default in .NET 8+)
USER $APP_UID

# ASP.NET Core in .NET 8+ defaults to port 8080 for non-root users
EXPOSE 8080
ENV ASPNETCORE_HTTP_PORTS=8080

# Copy compiled artifacts from the build stage
COPY --from=build --chown=$APP_UID:$APP_UID /app/publish .

ENTRYPOINT ["dotnet", "OrderProcessingEngine.Api.dll"]
