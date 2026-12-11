# VK Games global PvP leaderboard

WordFall uses its own leaderboard UI inside VK Games. It is not backed by the native VK Games
achievement table: the native table's monotonic score/level constraint cannot represent an Elo
rating that decreases after a loss.

## Scope

- The VK table includes only Player IDs mapped to a verified VK identity by the server.
- Guest, Yandex, Odnoklassniki and standalone Web identities are excluded.
- One VK account maps to one WordFall Player ID. Different platform accounts remain separate
  players even when they belong to the same person.
- The table uses current PvP Elo, so both wins and losses affect ordering.
- Ratings remain separated by game language, matching the existing WordFall rating model.
- The global list is public; the current player's highlighted row and exact position are returned
  only when the request has a valid WordFall bearer session.

## API

`GET /leaderboard/vk?language=ru&limit=50`

- `language`: `ru` or `en`.
- `limit`: clamped to 1..100.
- Optional `Authorization: Bearer <session-token>`: authenticates the current VK player and
  enables `isYou` in the list and the separate `player` position object.
- A client-supplied Player ID is never used to authenticate or highlight a player.

The endpoint reads the existing authoritative RatingStore data and filters it through verified
VK account mappings. It does not accept score/rating submissions from the client.

## Profile presentation

The current rating model already contains display names, so this first iteration displays those
names. A later identity/profile migration should remove display names from persistent rating
records and resolve VK display names and avatars at runtime. Avatar lookup for every row is not
part of this change.
