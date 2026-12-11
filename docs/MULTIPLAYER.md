# WordFall online: player vs player

**Play vs player** on the start menu plays a 2-minute round against another person over the
internet: a **quick match** with whoever else is waiting in the same language, or **Play with a
friend**, which opens a private room with a 4-letter code (no I, L or O) for the friend to type in.

## How a round works

- **The same field for both.** The server picks a random seed; each tile's kind, letter and
  entry point follow from the seed and the tile's number (`tileSpec` in `src/core/tiles.ts`), so
  both players see the same letters fall in the same order. Each game runs its own physics, so
  positions are not shared and can drift apart (a different screen width, a bomb going off a
  moment earlier); nothing depends on them.
- **First come, first served.** A word goes to the server when the player checks it. The server
  scores it unless one of its tiles, or the word itself, was taken first; then the other player
  hears "Your opponent was faster". A scored word's tiles leave both fields, with the scorer's
  name and points rising over them in blue on the other side. Found words are shared, as against
  the bot.
- **You see the other player pick.** The tiles in their word being built glow blue on your field.
  You can still take them: whoever claims the word first gets the letters.
- **Stars** are handed out by the server too, so the same star cannot be taken twice. Each player
  starts with one and holds at most three; a word with a star from the stock spends it.
- **Bombs and green pumpkins** go off on each field separately.
- **Ghost pumpkins** count as letters: a tapped one vanishes from your field only, and from the
  other player's once your word scores. If they score with it first, it leaves your word.
- **Magic hats** work on each field separately too, but the letters stay the same for both: a
  hat that changes letters on your field tells the server which, and the same tiles change on
  the other player's field (each to its next letter, so two hats changing one tile at once still
  agree). The server keeps count, and checks words against the letters as they are now.
- **No pause.** ☰ opens the menu but the round goes on behind it; starting another game, or
  closing the page, leaves the match, and the other player wins.
- The server's clock ends the round and decides the result: win, loss or draw, or "Your
  opponent left: you win!". A lost connection ends the round on your side with "Connection lost".

## Architecture

```
 browser (TypeScript, Vite)               server/ (ASP.NET Core, .NET 10)
 ┌────────────────────────┐   wss:// JSON  ┌───────────────────────────────┐
 │ src/net/match.ts       │ ─────────────▶ │ PlayerSession (one WebSocket) │
 │ src/net/protocol.ts    │ ◀───────────── │ Lobby: queue + rooms          │
 │ src/core/tiles.ts      │                │ Match: lock, clock, messages  │
 └────────────────────────┘                │ MatchState: the rules         │
                                           │ Tiles, WordList (data/)       │
                                           └───────────────────────────────┘
```

- **Transport:** plain WebSockets (`System.Net.WebSockets` in ASP.NET Core), JSON text frames.
  Only game events go over the wire (a pick, a word, a star), a few per second at most, never
  positions or physics, so JSON is plenty and a binary format would gain nothing.
- **The server is the referee.** It knows every tile from the seed (`server/WordFall.Server/Tiles.cs`
  ports `tileSpec` bit for bit) and loads the same word lists (`data/words_<lang>.txt`, cleaned
  the same way). For each word it checks that the tiles exist by now (one per 900 ms
  since the start on average, plus a little slack: they fall one or two at a time), are letters (ghost pumpkins included; not bombs, magic hats, green pumpkins or stars), are
  untaken, spell the word with the letters magic hats have left them (a star from the stock standing for any one letter) and that the word
  is in the list and not found yet; then it scores it (`src/core/scoring.ts`: 100 per letter,
  ×2 per ×2 tile) and tells both players. A player cannot score a word the game would not.
- `server/fixtures/tiles.json` holds tiles both sides must agree on; the game's tests
  (`src/core/tiles.test.ts`) and the server's (`TilesTests`) both check it. If the tile rules or
  letter weights change, change `Tiles.cs` too and regenerate the fixture.

### Messages

See `src/net/protocol.ts` (the game) and `server/WordFall.Server/Protocol.cs` (the server). Tiles
are named by their number in the round; `null` in a word is a star from the stock.

| From the game                          | From the server                                                |
| -------------------------------------- | -------------------------------------------------------------- |
| `quick {lang, name}`                   | `waiting`                                                      |
| `create {lang, name}`                  | `room {code}`                                                  |
| `join {code, lang, name}`              | `error {reason: noRoom \| language \| badRequest}`             |
|                                        | `start {seed, lang, durationMs, opponent, stars}`              |
| `pick {tiles}`                         | `pick {tiles}` (the other player's)                            |
| `star {tile}`                          | `star {by, tile, stars}`                                       |
| `hat {hat, tiles}`                     | `hat {tiles}` (the other player's)                             |
| `word {id, tiles, word}`               | `claimed {by, id?, word, tiles, points, you, opponent, stars}` |
|                                        | `rejected {id?, reason: taken \| used \| invalid \| full}`     |
| `leave` (or just close the connection) | `end {you, opponent, reason: time \| left}`                    |

## Running it locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and Node.js.

```sh
dotnet run --project server/WordFall.Server   # http://localhost:8080, finds data/ by itself
npm run dev                                   # the game; in development it uses ws://localhost:8080/ws
dotnet test server/WordFall.slnx              # the server's tests
```

Open the game in two browser windows (one of them private, so they do not share anything) and
pick **Play with a friend** in one and type the code in the other.

## Deploying the server

The game is static (GitHub Pages); the multiplayer server runs on a VPS or another host that
supports Docker. The recommended VPS setup uses Docker Compose with Caddy in front of the
server. Caddy obtains and renews the TLS certificate automatically, and forwards WebSocket
connections.

On the VPS, clone the repository and enter the server directory:

```sh
git clone https://github.com/ttds2024/WordFall.git
cd WordFall/server
cp .env.example .env
```

Edit `.env` and set `DOMAIN` to a DNS name pointing to the VPS. Set
`ALLOWED_ORIGIN_0` to the origin of the game page (the default is GitHub Pages). For additional
game hosts, set `ALLOWED_ORIGIN_1`, `ALLOWED_ORIGIN_2`, and so on; the Compose file maps these
to ASP.NET Core's `Multiplayer__AllowedOrigins__N` settings.

Start the server and Caddy:

```sh
docker compose up -d --build
docker compose ps
docker compose logs -f server
```

Open ports 80 and 443 (TCP) on the VPS and point the domain's DNS A/AAAA records to it. Caddy
needs these ports to obtain and renew its certificate. The game server itself is not published
to the internet; it is reachable only by Caddy on the internal Compose network.

Check the deployment at `https://DOMAIN/healthz`; it should return
`{"status":"ok","matches":0}`. The game connects to `wss://DOMAIN/ws`.

To update after pulling new code:

```sh
git pull
docker compose up -d --build
```

To stop the stack, run `docker compose down`. Caddy's certificate data is kept in named
volumes and survives container recreation; do not remove those volumes unless you intend to
discard the stored certificates.

For a quick local/container test without TLS, from the repository root run:

```sh
docker build -f server/Dockerfile -t wordfall-server .
docker run --rm -p 8080:8080 wordfall-server
```

Then check `http://localhost:8080/healthz`. A browser game served over HTTPS must use the
production `wss://` endpoint; browsers block insecure `ws://` connections from HTTPS pages.

- The server listens on plain HTTP on `PORT` (default 8080). In production, keep it behind a TLS
  reverse proxy; Caddy handles the WebSocket upgrade automatically.
- `Multiplayer__DataPath` points to the folder containing `words_<lang>.txt`; the Docker image
  sets it to `/app/data`.
- `Multiplayer__AllowedOrigins__0`, `__1`, … restrict which page origins may open WebSockets.
  The Compose deployment defaults to `https://ttds2024.github.io`. Configure additional origins
  explicitly in `.env`; do not leave the list unrestricted in a public deployment.
- `GET /healthz` returns `{"status":"ok","matches":N}`.
- Matches live in process memory. Run one server instance; restarting it ends matches in progress.

Then point the game at the server: in GitHub **Settings → Secrets and variables → Actions → Variables**
set `MULTIPLAYER_URL` to `wss://your-domain/ws`. For a local frontend build, set
`VITE_MULTIPLAYER_URL=ws://localhost:8080/ws` in `.env.local`.

### Yandex Games

Yandex Games runs no server code, so the server is hosted as above. Its pages may only connect to
domains allowed in the game's **Content Security Policy**: in the Yandex Games developer console,
open the game's settings and add the server's domain (`wss://your-server`) to the CSP rules,
explaining that it is the multiplayer server. Add the game's page origin on Yandex Games to
`AllowedOrigins` too.

## Player ratings and leaderboard

PvP matches update a persistent Elo rating. New guest profiles start at **1500**; the K-factor is **32**. A win gains rating points and the opponent loses the same amount; a draw leaves both ratings unchanged. Leaving or disconnecting during a match counts as a loss. The server applies each match result once, after its authoritative timer/leave decision.

The start menu has a **Leaderboard** entry. Guests use `GET /leaderboard?limit=50&playerId=<guest-id>`; linked VK accounts use the same endpoint with their WordFall session in `Authorization: Bearer <session-token>`. Both return the top players and mark the current player with `isYou`. Guest IDs are generated once per browser profile and stored locally; clearing browser storage or switching devices creates a new guest rating identity. Linking a VK account gives the player one rating across devices.

The current compatibility layer stores server state in PostgreSQL (`wordfall_state`, JSONB). The server requires `ConnectionStrings__WordFall` / `POSTGRES_CONNECTION_STRING`; it does not fall back to JSON files. On the first startup after this reset migration, the server creates a new rating state: it retains existing VK account-to-Player-ID mappings and hashed session tokens, but resets all Elo values to 1500 and clears wins, losses, draws, completed-match IDs and language rating boards. Daily Challenge results start empty; old Daily Challenge PostgreSQL/JSON results are not imported. The old JSON files are left untouched as offline backups and are no longer used for Daily Challenge. This is a one-time versioned migration to `ratings-v2` and `daily-challenge-v2`.

For a VPS with PostgreSQL installed directly on the host, set `POSTGRES_CONNECTION_STRING` in `server/.env` to use `Host=host.docker.internal;Port=5432;Database=wordfall;Username=wordfall;Password=...`. Compose maps `host.docker.internal` to the host gateway. Create a dedicated database and least-privilege user, configure PostgreSQL to listen on the Docker bridge interface and allow that bridge subnet in `pg_hba.conf`. Do not expose port 5432 publicly; restrict it to localhost/private interfaces and the Docker network. Use a strong password and keep `.env` out of version control.

Example host-side setup (run as a PostgreSQL administrator; choose your own strong password):

```sql
CREATE USER wordfall WITH PASSWORD 'REPLACE_WITH_A_LONG_RANDOM_PASSWORD';
CREATE DATABASE wordfall OWNER wordfall;
```

Before deploying this reset, back up the existing `wordfall_data` Docker volume and PostgreSQL database. Keep the volume mounted so the one-time migration can retain VK account/session mappings from `ratings.json`; match results are intentionally discarded. Daily Challenge JSON is not imported. PostgreSQL backups should be taken independently (for example with `pg_dump`).

## Not yet

- Adding Yandex ID account synchronization and merging guest profiles from multiple devices.
- Rematch in the same room, more than two players, ranked matchmaking.
- Reconnecting after a dropped connection.

## Cross-device rating synchronization

Ratings are linked to a verified VK account, not to browser storage. Sign in with the same
VK ID on desktop web and on Android/iOS to use one WordFall player identity and one Elo rating.
A new linked account starts at 1500. On the first VK link, the current device's guest rating is
carried over to the VK account; guest ratings from other devices are not automatically merged.

When WordFall is opened as a VK Game, the client sends the original VK launch query to
`POST /auth/vk/launch`. The server validates the HMAC-SHA256 `sign`, checks the app ID and
15-minute timestamp window using the VK app's protected secret, and only then trusts
`vk_user_id`. This is the primary login path on VK desktop web, Android and iOS. Outside VK,
the existing VK ID OAuth flow exchanges its access token through `POST /auth/vk`.

The server creates a stable internal player ID for the verified VK user and issues a random
WordFall session token. Only a hash of the session token is stored in PostgreSQL; the VK ID
OAuth access token, when used outside VK, is only used for the exchange and is not saved.
Authenticated lobby requests and leaderboard reads use the server-issued session. Guest play
continues to use the browser-local UUID and is not synced.

Deployment configuration:

- Set `VK_APP_ID` in `server/.env` to the VK application ID used by the client, and set
  `VK_APP_SECRET` to the app's protected secret (server only; never put it in a frontend build).
- Set the GitHub Actions variable `VITE_VK_APP_ID` (or the corresponding build environment
  variable) to that VK ID application ID.
- Keep the `wordfall_data` volume for the one-time identity/session migration. The old
  `ratings.json` file is retained as a backup, but test match results are not imported.
- Use the same HTTPS game origin / registered VK ID redirect URI on each browser-based client.
- For Capacitor builds, set `VITE_MULTIPLAYER_URL` and `VITE_VK_APP_ID` in the Mobile builds
  workflow too (the workflow now reads the same repository variables as the web deployment).
  Add the native WebView origins used by your Android/iOS builds to the server's
  `ALLOWED_ORIGIN_1`, `ALLOWED_ORIGIN_2`, etc. (commonly `https://localhost` and
  `capacitor://localhost`); otherwise the server's origin allow-list will reject WebSocket and
  account-session requests from the native wrapper.

On a device that has an old VK profile saved but no server session, launching the game inside VK
links it automatically using the signed launch parameters; outside VK, the player signs in with
VK ID once. Signing out removes the local session but does not erase the server-side rating or
the account link.

## Daily Challenge

The server exposes `GET /daily-challenge/today?language=en|ru`, which returns a UTC date, a deterministic daily seed and a 60-second duration. The browser uses that seed to create the same pre-filled field for every player; tile spawning is disabled for this mode. English and Russian challenges have separate leaderboards. `POST /daily-challenge/score` stores only the best submitted score per player, UTC date and language; `GET /daily-challenge/leaderboard?date=YYYY-MM-DD&language=en|ru` returns that day's top scores. Scores are persisted in PostgreSQL. Existing test scores are deliberately discarded during the reset migration; the old `/data/daily-challenge.json` file is not imported.

**Anti-cheat limitation:** this first implementation validates the date, language and score bounds, but the client currently submits its final score. It does not replay/verify every word claim on the server, so the public score table is not cheat-proof yet. Treat this as an MVP leaderboard until server-authoritative Daily Challenge word validation is added.
