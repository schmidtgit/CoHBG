# The relay for games over the internet (docs/MULTIPLAYER.md). Build context: this folder (the relay references no
# other project). Built and pushed by .github/workflows/relay-image.yml; run with deploy/relay/docker-compose.yml.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY CohBoardGame.Server.csproj .
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Games and replays, kept forever: mount a volume here. Owned by the image's non-root user.
RUN mkdir -p /data && chown "$APP_UID" /data
ENV Relay__StoragePath=/data \
    ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
VOLUME /data
ENTRYPOINT ["dotnet", "CohBoardGame.Server.dll"]
