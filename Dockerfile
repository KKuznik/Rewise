# Build stage: the image carries its own .NET 8 SDK, independent of the developer machine.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy the project file first so the restore layer survives code-only changes.
COPY rewise.csproj ./
RUN dotnet restore

COPY . .
RUN dotnet publish rewise.csproj -c Release -o /app/publish --no-restore

# Runtime stage.
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

# Container Apps routes to --target-port; .NET 8+ images default to 8080, stated
# here explicitly so the two never drift. No HTTPS in the container: TLS ends at
# the ingress.
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "rewise.dll"]
