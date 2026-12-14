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


## VK Payments API (real-money top-ups)

The Shop uses `VKWebAppShowOrderBox` with `type: "item"` and one of these server-owned item keys:
`gems_100`, `gems_500`, `gems_1500`. The client does not send the Gems amount or vote price.
VK calls `POST /payments/vk/callback` for `get_item` and `order_status_change` notifications.
The callback verifies the VK MD5 signature against `VK:PaymentsSecret`, checks the configured app ID,
maps the signed VK user ID to the existing VK identity, and credits the Gems wallet only on
`chargeable`. Repeated order notifications are idempotent. A `refunded` notification removes
up to the remaining Gems from the refunded package and marks the payment refunded.

Configure the callback URL in VK as:

`https://YOUR_DOMAIN/payments/vk/callback`

Set these values in `server/.env` and recreate the server container:

- `VK_PAYMENTS_SECRET` — the Payments API secret key (not the VK ID app secret).
- `VK_GEMS_100_AMOUNT` / `VK_GEMS_100_VOTES`
- `VK_GEMS_500_AMOUNT` / `VK_GEMS_500_VOTES`
- `VK_GEMS_1500_AMOUNT` / `VK_GEMS_1500_VOTES`

The default example values are proposals; create matching VK catalog items/prices and adjust
the environment values to the exact approved VK configuration before enabling purchases.
The callback's `get_item` response is the authoritative price shown by VK.

A successful return from `VKWebAppShowOrderBox` only closes/resolves the client dialog. It does
not credit Gems. The wallet changes only after the signed server-to-server notification.

### Test payments

VK adds the `_test` suffix to test notification names. The callback accepts
`get_item_test` and `order_status_change_test` and uses the same signature verification and
product configuration as production. Test and production order IDs are namespaced separately
because VK may reuse the same numeric `order_id` in both modes.

**Test purchases never credit or debit the production Gems wallet.** The server records the
test payment with status `test_verified` and stores its callback event so that delivery,
signature validation and idempotent retries can be checked safely. A test refund only changes
the recorded test payment status. Therefore, a successful VK test purchase confirms callback
processing, but it does not increase the player's playable Gems balance.

Database/provider failures return VK error code `2` with `critical: false`, allowing VK to retry.

## Rewarded ads

Rewarded video is intentionally not enabled in this change. A client-side Bridge completion
signal alone is not independent proof of a completed view. Add it only after the exact VK Games
ad callback contract and platform availability have been verified; the server must enforce the
daily reward cap and unique event IDs.
