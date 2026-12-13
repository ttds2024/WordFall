# VK Gems shop

The first shop implementation is deliberately VK-only. Requests authenticated as Yandex or
Guest receive `404` from the VK shop routes. The database provider and player ID are taken
from the verified WordFall JWT; neither is accepted from the request body.

## Server configuration

Set these server-side values in the VK server environment (or its configuration provider):

- `Economy__VkShop__JokerPriceGems`
- `Economy__VkShop__ShieldPriceGems`

Both must be integers from 1 through 1,000,000. An unset or invalid price makes that item
unavailable. The client never supplies price or quantity. Bundle quantity is currently one
item per purchase.

## API

- `GET /economy/v3/shop` — returns the configured catalog and the authenticated VK player's
  purchased/free/total Gems balance.
- `POST /economy/v3/shop/purchase` — JSON body: `{"itemKey":"joker","idempotencyKey":"<unique-key>"}`
  or `{"itemKey":"shield","idempotencyKey":"<unique-key>"}`.

The server charges free Gems first, then purchased Gems. A purchase atomically debits the wallet,
grants inventory, and writes the corresponding currency and inventory ledgers in one serializable
database transaction. A repeated identical idempotency key is safe; reusing it for another item,
quantity, or price is rejected. Insufficient balance returns HTTP 409.

## Scope and fairness

This change does not add real-money VK payments, rewarded-ad verification, client UI, or PvP
loadout enforcement. It does not grant Gems and does not change Yandex or Guest flows. Those
integrations must only credit Gems after a verified platform event. Competitive PvP should
continue to enforce its own server-authoritative item limits independently of shop ownership.
