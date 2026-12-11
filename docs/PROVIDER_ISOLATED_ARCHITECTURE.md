# Provider-isolated identity and persistence

Status: implementation in progress on `feat/provider-isolated-auth-persistence`.

Implemented in this branch:
- Three-target EF Core schema, initial migration and model snapshot.
- Strict provider database selection; all three connection strings are required and database targets must be distinct.
- VK launch / VK ID and Yandex OAuth verification, plus Guest identity creation.
- Short-lived JWT access tokens with provider-local subject and display name; rotating hashed refresh tokens.
- Browser token refresh and guest-session initialization.
- WebSocket first-frame JWT authentication; unauthenticated sockets are rejected and client identity fields are ignored.
- Provider-partitioned quick-match queues and private-room membership.
- Provider-local EF Elo / match-history repository wired into completed multiplayer matches.
- JWT-protected provider-local leaderboard and Daily Challenge score/leaderboard endpoints.
- Provider-local EF Core wallet, inventory, reward catalog, rewarded-ad event, inventory ledger, payment and platform-payment event tables.
- JWT-protected inventory, wallet, reward-catalog and idempotent item-spend APIs; rewarded-ad grants are exposed only as an internal repository method pending SSV verification.
- Integration tests for authenticated WebSockets and cross-provider matchmaking isolation.

Still outstanding:
- Provision and migrate the three production databases; no production data import has been performed.
- Run the one-shot VK identity/economy import against a backed-up legacy database; it imports `ratings-v2` (or fallback `ratings`) mappings using the exact SHA-256 subject hash, preserves each VK PlayerId, and imports normalized economy rows only when PlayerId provenance is verified.
- Import the old Daily Challenge JSON file separately; only scores whose PlayerId is backed by a VK identity are copied to `wordfall_vk`. Unmapped rows are counted and skipped, never guessed to be VK.
- Finish provider-side rewarded-ad SSV and payment callback verification before enabling any grant/credit API.
- Remove legacy `wordfall_state` only after a separate production backup, complete import, count/balance comparison and smoke test.
- Verify imported counts, ratings, balances, inventory and payment references against the backup before any destructive cleanup.

## Non-negotiable isolation boundary

WordFall has three independent player populations:

- VK: database `wordfall_vk`
- Yandex: database `wordfall_yandex`
- Guest: database `wordfall_guest`

A player belongs to exactly one provider. A player ID is unique within its provider database; it is not a cross-provider identity. The same person signing in through two providers receives two unrelated player records. There is no account linking between providers.

The provider is established by server-side verification of the external identity and then carried in a signed JWT. Client-supplied provider, player ID, display name, rating, or match result is never authoritative.

## Authentication contract

JWT access tokens contain:

- `sub`: provider-local PlayerId
- `provider`: `vk`, `yandex`, or `guest`
- `iss`, `aud`, `iat`, `exp`, and `jti`

The API validates signature, issuer, audience, expiry, and required claims. The server derives the database and player identity from validated claims only. Access tokens are short-lived. Refresh credentials are random, rotated on use, stored hashed, and provider-local; revocation invalidates the prior credential.

Provider login flows:

- VK: verify VK ID / launch parameters on the server; never trust a client-supplied VK user ID.
- Yandex: validate the Yandex OAuth token / ID token server-side and resolve its stable subject.
- Guest: issue a cryptographically random guest identity and refresh credential; never accept an arbitrary client-chosen PlayerId as an identity.

## Persistence boundary

Each provider database owns its own schema and migrations. Every game-data query is executed against the database selected from the authenticated provider claim. Do not use a shared player table, shared rating table, shared match ledger, or shared Daily Challenge table.

Use EF Core for identity, sessions, player profile, rating, match history, Daily Challenge, wallet, inventory, and economy. No runtime store may persist domain state in JSON files or a catch-all JSONB document. JSONB is permitted only for narrowly scoped metadata whose schema is intentionally extensible, never as a replacement for relational domain tables.

## WebSocket and matchmaking

The WebSocket accepts an upgrade, then requires the first text frame to be `{ type: "auth", accessToken }`. The server validates the JWT before admitting the connection; unauthenticated sessions are closed. The server derives provider, PlayerId, and display name from validated claims. Game messages cannot override identity. Quick-match queues are keyed by provider and language; private rooms record their provider and reject other providers. Match construction also asserts that both players have the same provider. Completed match Elo and history are written to that provider's EF database.

## Clean cutover from test data

The legacy database and JSON stores contain test gameplay data only. They are not a source of production player state and must not be imported.

1. Provision three empty PostgreSQL databases: `wordfall_vk`, `wordfall_yandex`, and `wordfall_guest`.
2. Apply the EF Core migrations independently to all three databases.
3. Configure the application with three distinct connection strings and the JWT signing settings.
4. Deploy the new server/client and verify VK, Yandex, and Guest authentication, provider-local player creation, matchmaking isolation, ratings, Daily Challenge, and economy.
5. Once the new deployment passes smoke tests, stop the old server and delete the legacy test database (including `wordfall_state`) and obsolete JSON files. No gameplay rows, old PlayerIds, ratings, match history, Daily Challenge scores, wallets, or inventory are migrated.
6. Existing users authenticate again through their provider and receive new provider-local PlayerIds. Existing VK subject mappings are also recreated by VK authentication; there is no need to preserve test PlayerIds.

Do not point the new application at the legacy database. Do not copy test records into any provider database.

## Acceptance criteria

- VK, Yandex, and Guest login each issue valid JWTs with the correct provider-local PlayerId.
- Invalid, expired, wrong-issuer, wrong-audience, and tampered tokens are rejected.
- A token from one provider cannot read or mutate another provider's data.
- WebSocket sessions are authenticated; client-supplied identity is ignored.
- Cross-provider matchmaking is impossible, including direct room joins.
- Ratings, match history, Daily Challenge, and economy are isolated by provider.
- New provider databases start empty; player records and provider-subject mappings are created on first successful authentication.
- All persistence paths use EF Core; no runtime dependency on `wordfall_state` or file-backed rating / Daily Challenge stores remains.
- CI runs server tests, migration tests, frontend checks, and container build before merge.


## Applying the initial EF migration

The migration is applied independently to each provider database. Run from the repository root after installing the EF CLI and creating the three empty databases. Set exactly one provider per invocation:

```bash
export WORDFALL_PROVIDER=vk
export ConnectionStrings__WordFallVk='Host=...;Database=wordfall_vk;Username=...;Password=...'
dotnet ef database update --project server/WordFall.Server --startup-project server/WordFall.Server --context ProviderDbContext

export WORDFALL_PROVIDER=yandex
export ConnectionStrings__WordFallYandex='Host=...;Database=wordfall_yandex;Username=...;Password=...'
dotnet ef database update --project server/WordFall.Server --startup-project server/WordFall.Server --context ProviderDbContext

export WORDFALL_PROVIDER=guest
export ConnectionStrings__WordFallGuest='Host=...;Database=wordfall_guest;Username=...;Password=...'
dotnet ef database update --project server/WordFall.Server --startup-project server/WordFall.Server --context ProviderDbContext
```

Do not point two provider variables at the same database. The API's new auth routes require the corresponding schema to have been migrated. The new WebSocket, leaderboard, and Daily Challenge v2 paths require the three databases to exist and their EF migrations to have been applied. No legacy import command is part of the clean cutover. The old database and test JSON files are deleted after the new deployment is verified. The legacy database is not used by the new runtime.
