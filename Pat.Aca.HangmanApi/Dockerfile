# Build stage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src

# Copy csproj and restore
COPY ["Pat.Aca.HangmanApi.csproj", "./"]
RUN dotnet restore "Pat.Aca.HangmanApi.csproj"

# Copy everything else
COPY . .

# Build
RUN dotnet build "Pat.Aca.HangmanApi.csproj" -c $BUILD_CONFIGURATION -o /app/build --no-restore

# Publish
FROM build AS publish
RUN dotnet publish "Pat.Aca.HangmanApi.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false --no-restore

# Final stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Pat.Aca.HangmanApi.dll"]
