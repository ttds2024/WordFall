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

## 3. Test through Caddy/TLS

Point the test at the externally reachable staging domain. Set `ORIGIN` to an allowed
game-page origin:

```sh
BASE_URL=https://staging.example.com \
WS_URL=wss://staging.example.com/ws \
ORIGIN=https://ttds2024.github.io \
VUS=20 SESSION_SECONDS=30 \
k6 run tests/load/pvp.js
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
