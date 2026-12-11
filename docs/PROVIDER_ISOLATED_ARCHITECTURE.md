# Provider-isolated identity and persistence

Status: in progress on `feat/provider-isolated-auth-persistence`. The EF schema, initial migration and snapshot, strict provider-specific database selection, VK/Yandex verification, provider-scoped auth service, JWT validation, `/auth/v2/*` endpoints, and EF rating/Daily Challenge repositories are implemented. The repositories are not yet wired into the live game runtime. The WebSocket, game-data stores and legacy migration are not yet switched.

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

The WebSocket handshake requires a valid access token. The server creates the PlayerSession from validated claims; client messages cannot override provider or PlayerId. Lobby queues, rooms, and match records are partitioned by provider as a defense-in-depth check. A match can only contain players with the same provider. Reject cross-provider joins before creating a match.

## Safe legacy migration

Migration is additive and verifiable:

1. Back up the current PostgreSQL database and legacy JSON state.
2. Create the three provider databases and apply EF Core migrations independently.
3. Import existing VK accounts into `wordfall_vk`, preserving every existing VK-linked `PlayerId` and stable VK subject mapping.
4. Import any existing Yandex and Guest records only when their provenance is explicit and unambiguous. Never infer provider ownership from a display name or client-supplied ID.
5. Compare source and destination counts, IDs, provider-subject mappings, ratings, match history, Daily Challenge results, wallets, and inventory. Abort on collisions or unexplained differences.
6. Run the application in verification/read-only mode against the imported data.
7. Switch traffic to the new stores.
8. Only after a successful backup, import, verification, and production smoke test, remove the legacy `wordfall_state` table and old JSON stores in a separate destructive migration/release.

The migration must be restartable and must not overwrite an existing destination row with conflicting data.

## Acceptance criteria

- VK, Yandex, and Guest login each issue valid JWTs with the correct provider-local PlayerId.
- Invalid, expired, wrong-issuer, wrong-audience, and tampered tokens are rejected.
- A token from one provider cannot read or mutate another provider's data.
- WebSocket sessions are authenticated; client-supplied identity is ignored.
- Cross-provider matchmaking is impossible, including direct room joins.
- Ratings, match history, Daily Challenge, and economy are isolated by provider.
- Existing VK PlayerIds and VK mappings survive migration exactly.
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

Do not point two provider variables at the same database. The API's new auth routes require the corresponding schema to have been migrated. The existing game runtime still uses legacy file-backed rating and Daily Challenge stores; do not switch production traffic to the new auth API until WebSocket authentication, provider-partitioned matchmaking, and provider-local game-data repositories are completed.
