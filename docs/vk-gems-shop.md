# VK Gems shop and starter pack

The first shop implementation is deliberately VK-only. Requests authenticated as Yandex or
Guest receive `404` from the VK shop routes. The database provider and player ID are taken
from the verified WordFall JWT; neither is accepted from the request body.

## One currency

Gems is a single balance. There is no distinction between free and purchased Gems, and there
is no free-Gems cap. Initial Gems, verified payment credits and verified ad rewards all increase
the same balance. Shop purchases debit that balance.

The migration preserves existing balances by combining the former purchased and free amounts.
Historical ledger rows are retained and normalized to the single `unified` bucket.

## VK starter pack configuration

Configure these values on the VK server before enabling new VK registrations:

- `Economy__VkStarterPack__Gems`
- `Economy__VkStarterPack__Jokers`
- `Economy__VkStarterPack__Shields`

The configured pack is granted exactly once to every VK player. New players receive it on first
VK authentication; existing VK players receive it on their next VK authentication if they have
not already received the starter-pack ledger entries. Repeated logins do not grant it again.
Defaults in `server/.env.example`: 500 Gems, 100 Jokers and 100 Shields. Gems must be
0..1,000,000 and item quantities 0..1,000.

## Shop configuration

Set server-side prices:

- `Economy__VkShop__JokerPriceGems`
- `Economy__VkShop__ShieldPriceGems`

**Joker costs 1 Gem and Shield costs 1 Gem** by default (`server/.env.example`).
Both prices must be integers from 1 through 1,000,000. An unset or invalid price makes that
item unavailable. The client never supplies price or quantity. Bundle quantity is currently
one item per purchase.

## API

- `GET /economy/v3/gems` — returns the authenticated player's single Gems balance.
- `GET /economy/v3/shop` — returns the configured catalog and current Gems balance.
- `POST /economy/v3/shop/purchase` — JSON body: `{"itemKey":"joker","idempotencyKey":"<unique-key>"}`
  or `{"itemKey":"shield","idempotencyKey":"<unique-key>"}`.

A purchase atomically debits Gems, grants inventory, and writes currency and inventory ledgers
in one serializable database transaction. A repeated identical idempotency key is safe; reusing
it for another item, quantity, or price is rejected. Insufficient balance returns HTTP 409.

## Scope

This change does not add real-money VK payments, rewarded-ad verification, client UI, or PvP
loadout enforcement. Those integrations must only credit Gems after a verified platform event.
Competitive PvP should enforce server-authoritative item limits independently of shop ownership.
