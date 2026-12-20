# WordFall load and performance tests

These tests exercise the **real ASP.NET Core multiplayer server** over HTTP and WebSocket.
The PvP test creates one temporary Guest account per virtual user through the real
`POST /auth/v2/guest` endpoint, authenticates the WebSocket with the returned JWT, and then
uses harmless `pick` and deliberately invalid `word` messages. It does not submit valid words,
change ratings, or modify inventory. It does create guest player/session rows in the Guest
database; use a dedicated staging database/server and clean up test accounts after testing if
required.

## Requirements

- k6 0.49 or newer
- A dedicated test/staging server running the same build and configuration as production
- The game dictionaries available to the server
- A test origin accepted by `Multiplayer:AllowedOrigins`

Do not run stress profiles against a production server with real players. Load tests create
many guest accounts, WebSocket connections and matches, and the PvP test deliberately
disconnects all clients.

## Guest-only staging on the existing VPS

The server supports a Guest-only configuration: `ConnectionStrings:WordFallGuest` is required
for guest authentication, while VK and Yandex connection strings may be omitted. The staging
compose file binds its HTTP port to loopback only and joins a dedicated Docker network.

The existing Guest PostgreSQL container is attached to both the production database network and
the staging database network. The staging server joins **only** the staging network, so it can
reach `wordfall-guest-db` but cannot reach the VK or Yandex database containers.

1. Create the private network and attach the existing Guest DB to it (this does not restart the
   database or detach it from the production network):

   ```sh
   docker network create wordfall-staging-db-network
   docker network connect wordfall-staging-db-network wordfall-guest-db
   ```

   If the network already exists or the DB is already attached, Docker reports that; do not
   disconnect it from `wordfall-db-network`.

2. Create `server/.env.staging` on the VPS. Do not commit this file. Set the existing Guest DB
   connection string and generate a **new, staging-only** JWT key:

   ```dotenv
   POSTGRES_GUEST_CONNECTION_STRING=Host=wordfall-guest-db;Port=5432;Database=wordfall_guest;Username=YOUR_DB_USER;Password=YOUR_DB_PASSWORD
   JWT_SIGNING_KEY=REPLACE_WITH_OUTPUT_OF_openssl_rand_base64_48
   ALLOWED_ORIGIN_0=https://ttds2024.github.io
   ```

   Generate the key with `openssl rand -base64 48`. Do not reuse the production JWT key.
   The Guest database is intentionally shared with production in this first test setup, so
   load-test accounts and sessions will be written to it. Do not use this arrangement for
   sustained or high-volume tests.

3. Start the isolated server from the repository root:

   ```sh
   docker compose -p wordfall-staging \
     -f server/docker-compose.staging.yml \
     --env-file server/.env.staging up -d --build
   ```

   It listens on `127.0.0.1:18081` and has no VK/Yandex database connection strings,
   VK credentials, payment callback configuration, or production JWT key.

4. Verify the staging server locally on the VPS:

   ```sh
   curl -fsS http://127.0.0.1:18081/healthz
   docker inspect wordfall-staging-server-1 --format '{{json .NetworkSettings.Networks}}'
   ```

   Confirm that the container is attached only to `wordfall-staging-db-network`. Do not
   proceed if it has any other network.

5. From the Mac, create an SSH tunnel:

   ```sh
   ssh -L 18081:127.0.0.1:18081 YOUR_VPS_HOST
   ```

   In another Mac terminal, run the smoke test against the tunnel:

   ```sh
   BASE_URL=http://127.0.0.1:18081 VUS=2 SESSION_SECONDS=10 k6 run tests/load/pvp.js
   ```

The Guest DB remains shared with production and test identities will be stored there. The
separate JWT signing key prevents staging-issued access tokens from being accepted by production.
The network separation prevents the staging container from reaching VK/Yandex DB containers.
For sustained load testing, use a separate Guest database instead of the production Guest DB.

## Start a local server

From the repository root:

```sh
dotnet run --project server/WordFall.Server
```

By default the server listens on `http://localhost:8080`.

## 1. WebSocket PvP load test

Each virtual user creates a Guest test identity, opens one WebSocket, authenticates with its
JWT, joins the English quick-match queue, waits for a second player, then sends a harmless
selection update once per second. The test measures:

- Guest authentication success
- WebSocket upgrade success
- time from queue join to match start
- pick event relay latency
- received message volume and connection errors
- cleanup of all active matches after clients disconnect

Start with a small smoke run:

```sh
BASE_URL=http://localhost:8080 VUS=4 SESSION_SECONDS=10 k6 run tests/load/pvp.js
```

One virtual user is one player, so use an **even** VUS count. The script rounds an odd value
up to the next even number. To test 25 simultaneous matches, use 50 VUs:

```sh
BASE_URL=http://localhost:8080 VUS=50 SESSION_SECONDS=60 k6 run tests/load/pvp.js
```

Suggested staged profile (run each stage separately and inspect the server before continuing):

| Simultaneous matches | VUs |
| ---: | ---: |
| 5 | 10 |
| 10 | 20 |
| 25 | 50 |
| 50 | 100 |
| 100 | 200 |
| 250 | 500 |

Do not jump straight to the largest stage. Stop if CPU remains above 85%, memory grows
continuously, p95 pick relay latency exceeds 500 ms, errors appear, or the host starts swapping.

## 2. HTTP read performance

This repeatedly calls `/healthz`, `/leaderboard` and `/daily-challenge/today`:

```sh
BASE_URL=http://localhost:8080 VUS=20 DURATION=60s k6 run tests/load/http.js
```

## Metrics and initial acceptance thresholds

The scripts start with conservative regression thresholds:

- Guest authentication success: 100%
- WebSocket handshake errors: zero
- at least 95% of virtual users reach a match
- p95 match-start latency below 15 seconds (queueing includes waiting for a peer)
- p95 pick relay latency below 500 ms
- HTTP success rate above 99%
- HTTP p95 below 300 ms
- all test matches removed from `/healthz` after disconnect

These are initial test gates, not a certified capacity guarantee. Match-start latency depends on
pairing, while the actual capacity limit depends on the VPS CPU, RAM, network and reverse proxy.
Record CPU, RSS memory, network traffic, active matches and p95/p99 latency at every stage.
A reasonable initial production limit is the highest stage that passes repeatedly with at least
30% resource headroom.

## Notes

- `/healthz` reports active matches, not all connected or queued players.
- PvP state and matchmaking are in-memory and this deployment is a single server instance.
- This is a capacity/latency test, not a browser rendering benchmark. For client FPS and
  Matter.js performance, use browser profiling separately.


## Guest-only mode switch

The staging Compose service enables `Testing__GuestOnlyMode=true`. This is a server-side safety guard, not just a connection-string convention:

- only Guest database contexts can be created;
- only Guest JWTs can be issued or accepted;
- VK/Yandex login routes return `404` before contacting external identity services; non-Guest refresh requests return `404`;
- the VK payment callback returns `404`;
- `--migrate-provider-databases` migrates only the Guest database;
- legacy VK import commands fail fast.

The setting is disabled by default. To use it in another Compose service, set:

```yaml
environment:
  Testing__GuestOnlyMode: "true"
```

Set it to `false` (or omit it) for the normal multi-provider server. Do not enable this on the main production service: it intentionally disables VK/Yandex sessions and payment handling.
