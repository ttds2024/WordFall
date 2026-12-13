# Multi-platform architecture: VK, Yandex Games and Odnoklassniki

Status: architecture proposal for the Shop and platform expansion. This document does not enable payments or ad rewards by itself.

## Goals

- Run the same WordFall game and Shop on VK Games, Yandex Games, supported legacy Odnoklassniki game placements, and the standalone web build.
- Keep gameplay rules, Shop catalog, Gems, inventory and purchase fulfillment under WordFall backend authority.
- Isolate platform SDK details behind adapters; platform-specific code must not leak into game rules or Shop UI.
- Preserve the existing provider-isolated ratings, match history, Daily Challenge and matchmaking boundaries.
- Support optional account linking so a player can use one WordFall account and one Gems balance across platforms after proving ownership of both identities.

## Important platform distinction

There are two different concepts and they must not be conflated:

1. **Runtime platform** — where the client is running: `vk_games`, `yandex_games`, `ok_legacy`, `vk_mini_apps`, or `web`.
2. **Authenticated identity provider / gameplay partition** — which verified identity owns the current provider-local game profile: currently `vk`, `yandex`, or `guest`.

Odnoklassniki is not currently a fourth provider database. Official OK documentation says creation of new games through the OK interface is no longer supported; new games are created through VK Mini Apps, while games already published in OK continue to work. Therefore:
- retain an `ok_legacy` runtime adapter only if WordFall is distributed as an existing OK game;
- support new distribution through the VK Mini Apps adapter;
- do not assume that an OK legacy app can be created or published as a new independent game.

## Current repository constraints

The current `docs/PROVIDER_ISOLATED_ARCHITECTURE.md` deliberately defines three independent databases:
- `wordfall_vk`
- `wordfall_yandex`
- `wordfall_guest`

The same person signing in through two providers currently gets two unrelated player records. Matchmaking, ratings, match history and Daily Challenge are provider-local. Preserve those boundaries; do not silently merge rating populations or allow cross-provider matchmaking.

The current provider economy tables also live inside each provider database. That is not sufficient for a cross-platform wallet. A shared Gems balance requires a separate account/economy boundary.

## Target architecture

### Client-side contracts

Define a small platform-neutral API. Names below describe responsibilities, not a requirement to use these exact method signatures.

- `IPlatformAdapter`
  - `platformId`
  - `initialize()`
  - `getLaunchContext()`
  - `authenticate()`
  - optional `payments`
  - optional `rewardedAds`
  - optional `profile`

- `IPaymentAdapter`
  - `purchase(productId, orderId)`
  - returns an opaque platform receipt/signature only;
  - never credits Gems or inventory locally.

- `IRewardedAdsAdapter`
  - `showRewardedAd(placementId)`
  - reports presentation outcome to the client;
  - client completion alone is not proof that the backend may grant a reward.

- `IPlatformProfileAdapter`
  - obtains display name/avatar where supported;
  - profile display data is not identity proof.

Suggested platform implementations:
- `VkGamesPlatformAdapter` — VK Bridge and VK Digital Goods.
- `YandexGamesPlatformAdapter` — Yandex Games SDK.
- `OkLegacyPlatformAdapter` — legacy OK FAPI only for an already-published OK game.
- `VkMiniAppsPlatformAdapter` — VK Mini Apps SDK/Bridge for new distribution, including the applicable OK ecosystem route.
- `WebPlatformAdapter` — standalone fallback.

The game and Shop call these contracts, never VK/Yandex/OK SDK methods directly.

### Backend contracts

- `IPlatformIdentityVerifier` — validates a platform credential and returns a stable verified subject.
- `IPlatformPaymentVerifier` — verifies a purchase receipt/callback using the platform's server-side rules.
- `IRewardedAdVerifier` — validates a provider-signed server-to-server reward callback where the ad network offers one. If a platform does not offer SSV, use only its documented completion mechanism plus one-time server-issued reward attempts, idempotency, rate limits and abuse monitoring; do not label a client callback as cryptographically verified.
- `GemWalletService` — atomic wallet credits/debits and ledger entries.
- `ShopService` — catalog, price checks, inventory purchases and PvP item caps.
- `AccountLinkingService` — explicit linking/unlinking of verified platform identities.

The backend derives the account and gameplay provider from validated credentials. Never accept a client-supplied PlayerId, provider, item price, Gems amount, payment status or ad reward amount as authoritative.

## Shared account and economy data model

Add a separate central account/economy database (for example `wordfall_accounts`). Do not put it into one of the provider databases.

Proposed relational tables:

- `accounts`
  - `account_id` (internal stable WordFall account ID)
  - creation/update timestamps
  - account status

- `account_identities`
  - `id`
  - `account_id`
  - `platform` (e.g. `vk`, `yandex`, `ok`)
  - `subject_hash` (hash of the verified immutable platform subject)
  - `verified_at_utc`, `linked_at_utc`
  - unique constraint on (`platform`, `subject_hash`)

- `gem_wallets`
  - `account_id` (one wallet per account)
  - `balance`
  - `updated_at_utc`

- `gem_ledger`
  - `id`, `account_id`, `delta`, `reason`, `source`
  - `external_reference`, `idempotency_key`, `created_at_utc`
  - unique idempotency key; immutable audit history

- `shop_catalog`
  - `item_key`, `price_gems`, `quantity`, `enabled`, `valid_from_utc`, `valid_to_utc`

- `account_inventory`
  - `account_id`, `item_key`, `quantity`, `updated_at_utc`
  - unique (`account_id`, `item_key`)

- `payment_orders`
  - internal `order_id`, `account_id`, `platform`, `product_id`, `expected_gems`, `status`, timestamps

- `payment_events`
  - `platform`, `platform_event_id`, `order_id`, verification metadata, processed timestamp
  - unique (`platform`, `platform_event_id`)

- `ad_reward_events`
  - `platform`, `provider_event_id`, `account_id`, `reward_key`, `gems_granted`, timestamp
  - unique provider event ID

All credits and debits must update the wallet and append the ledger row in one database transaction. Every external payment/ad event must be idempotent.

### Account linking and existing player data

- Do not automatically merge VK and Yandex accounts based on matching display names, email-like strings, avatars or device/browser identifiers.
- Linking requires the player to authenticate both identities and explicitly confirm the link.
- The first identity creates an `account_id`; subsequent verified identities may be attached to it only through the linking flow.
- Keep existing provider-local `PlayerId` values for ratings and match history. Add an explicit mapping from `(gameplay provider, PlayerId)` to `account_id` rather than rewriting historic match records.
- When migrating existing economy rows, create one account per existing provider-local player and copy wallet/inventory/ledger state transactionally. Do not merge two accounts unless the player completes account linking.
- Because the documented production cutover currently provisions empty provider databases, confirm actual production data and deployment state before running any migration or import.

## Gems and Shop rules

- Use one internal currency code: `GEM` (display name: Gems).
- Platform prices and platform product IDs remain configuration/catalog data; they are not the internal currency.
- The backend chooses the Gems amount from the server-side product catalog. The client cannot choose an amount.
- Credit Gems only after server-side payment verification.
- Yandex: initialize payments with `signed: true`, send the returned signature to the backend for verification/decryption, credit the account, then consume the purchase only after successful fulfillment. Also process unprocessed purchases on startup/recovery.
- VK: use the VK Digital Goods order flow and the configured platform callback; do not credit based only on the client-side order dialog result.
- OK legacy: use the documented FAPI payment callback flow only if the existing OK app is eligible and active. Verify callback parameters/signature according to current OK docs before fulfillment.
- Rewarded Ads: the approved economy rule is that ad rewards can be claimed repeatedly, but the free Gems balance must not exceed 500. Purchased Gems are not counted against this free-reward cap. Enforce this atomically on the server.
- Existing tentative item prices (Joker x5 = 100 Gems, Shield x3 = 120 Gems) are not approved product decisions and must remain configurable, not hard-coded.

## PvP fairness

The current agreed PvP starting loadout is 10 Jokers and 5 Shields per player. A Shield blocks one Pumpkin Bomb and preserves the collected word.

Purchased inventory must not create a ranked PvP advantage:
- enforce per-match caps on the server;
- ranked PvP uses the same fixed loadout for both players;
- purchased items can be used in modes where item inventory is allowed, but must not exceed the server-defined match caps;
- never trust client-reported inventory or item consumption.

## Configuration and secrets

Use per-platform configuration sections for app IDs, callback URLs, public SDK options and server secrets. Secrets must remain server-side and must not be embedded in Vite variables or client bundles.

Keep platform identifiers distinct from database-provider identifiers. Add a platform only after its identity, payments, ads, privacy and publication requirements have been verified.

## Implementation sequence

1. Add platform-neutral client contracts and runtime detection; retain graceful standalone web behavior.
2. Add central accounts/economy persistence and tests; preserve provider-local gameplay databases.
3. Add account linking and mapping while keeping existing provider-local PlayerIds stable.
4. Implement Shop catalog, wallet ledger, atomic Gems spending and inventory caps.
5. Implement platform payment verification one provider at a time: VK, Yandex, then eligible OK legacy support.
6. Implement rewarded ads one provider at a time; enable grants only after the verification/abuse controls for that provider are complete.
7. Add platform smoke tests and deployment configuration; publish each platform only after its own moderation and integration checklist passes.

## Rollout safety

- Feature-flag Shop payments and rewarded-ad grants independently per platform.
- Keep purchase products disabled until callback/signature verification and reconciliation tests pass.
- Log payment lifecycle states without logging raw access tokens, receipts, signatures or secrets.
- Provide an operator reconciliation path for a verified payment whose fulfillment was interrupted.
- Do not delete the existing provider-local economy tables until central migration is verified and rollback is no longer required.


## First implementation increment

The account registry is a separate PostgreSQL database configured as
`ConnectionStrings:WordFallAccounts`. It must be distinct from all three gameplay databases.
Apply its schema independently with:

```bash
dotnet run --project server/WordFall.Server -- --migrate-account-database
```

When this connection string is configured, successful VK, Yandex and Guest authentication
creates or resolves a stable `account_id` and returns it as `accountId`. Existing
provider-local `PlayerId` values remain unchanged. Without this connection string,
authentication retains its existing behavior and does not create cross-platform mappings.

A player can explicitly link a separately authenticated VK or Yandex identity through
`POST /accounts/link` using the current WordFall bearer token and the second provider's
access token. The primary account ID is retained. This initial registry has no central
wallet or inventory tables yet; add their transactional merge before enabling account
linking for players who already hold central economy assets.
