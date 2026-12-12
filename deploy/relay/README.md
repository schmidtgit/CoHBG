# The relay on a server

The relay (`src/CohBoardGame.Server`, docs/MULTIPLAYER.md) behind nginx with a Let's Encrypt certificate, at
`relay.302.name`. GitHub Actions builds the image (`.github/workflows/relay-image.yml`, on every push to `main` that
touches the relay, or by hand) and pushes it to `ghcr.io/schmidtgit/coh-relay` (`latest` and the commit's short sha).

## Once

1. DNS: an `A` (and `AAAA`, if the server has IPv6) record for `relay.302.name` pointing at the server. Ports 80 and
   443 open.
2. If the repository is private, so is the image: log the server in to the registry with a GitHub token that has
   `read:packages`:
   ```bash
   echo <token> | docker login ghcr.io -u schmidtgit --password-stdin
   ```
3. Copy this folder to the server (or clone the repository), then:
   ```bash
   cp .env.example .env    # set LETSENCRYPT_EMAIL, and VIEWER_ORIGIN once the viewer has a home
   docker compose up -d
   ```

nginx starts on http only; certbot gets the certificate as soon as the domain points at the server (it tries every 10
minutes; `docker compose logs -f certbot`), and nginx switches to https by itself within a minute. Renewals are
checked twice a day and picked up the same way. Starting certbot accepts Let's Encrypt's subscriber agreement.

## Updating

```bash
docker compose pull && docker compose up -d
```

## Where things are

- Games and replays: the `coh-relay_relay-data` volume (`/data` in the relay). Back it up with
  ```bash
  docker run --rm -v coh-relay_relay-data:/data -v "$PWD":/out alpine tar czf /out/relay-data.tgz -C /data .
  ```
- Certificates: `certbot/conf` next to this file.
- Check it answers: `curl https://relay.302.name/` gives `{"name":"coh-relay","protocol":1}`.

The published viewer looks for the relay at `https://relay.302.name` (`src/CohBoardGame.Viewer/wwwroot/appsettings.json`;
`dotnet run` uses a local one, `appsettings.Development.json`).
