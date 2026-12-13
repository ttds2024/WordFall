# Multi-platform architecture: VK, Yandex Games and Odnoklassniki

Status: implementation guidance. Platform payments and ad rewards remain disabled until their server-side verification flows are implemented.

## Core decision: independent platform populations

WordFall is one game codebase distributed through several platforms. It is **not** one cross-platform player community.

Each distribution platform has its own independent player population and economy:
- VK Games players are identified and stored in the VK partition.
- Yandex Games players are identified and stored in the Yandex partition.
- Legacy Odnoklassniki players, if supported, use a separate OK partition.
- Standalone web and native builds use their explicitly configured identity partition.

A person who plays on two platforms has two separate WordFall profiles. Do not link or merge them. Do not share ratings, matchmaking, match history, Daily Challenge scores, Gems, purchases or inventory between platforms.

The existing backend already isolates provider data in separate databases:
- `wordfall_vk`
- `wordfall_yandex`
- `wordfall_guest`

The authenticated provider is derived from the verified credential/JWT, never from a client-supplied PlayerId or provider value. Every repository operation remains scoped to that provider and player ID. When adding a new independently published platform, add a separate identity provider and storage partition rather than mapping it to an existing platform's players.

## Runtime platform versus player identity

Keep these concepts separate:
1. **Runtime platform** describes where the client is running: `vk_games`, `vk_mini_apps`, `yandex_games`, `ok_legacy`, `web`, `android` or `ios`.
2. **Identity provider** determines which independent player population owns the session and its data.

Runtime detection must not silently decide that two platforms share player identities. In particular, do not treat VK Mini Apps as an account-linking bridge to VK Games, or legacy OK as the same player database without a deliberate product decision.

Odnoklassniki support is conditional: retain a legacy adapter only if the existing OK game placement is supported. New distribution requirements must be verified before treating OK as a separately publishable target.

## Client-side platform adapters

Keep vendor SDK calls behind platform-neutral contracts:
- `PlatformAdapter`: initialize the host and expose launch context/profile data.
- `PaymentAdapter`: initiate a platform purchase and return an opaque receipt.
- `RewardedAdsAdapter`: present a rewarded ad and report presentation outcome.

The game and Shop must not call vendor SDK methods directly. An adapter capability remains unavailable until its platform SDK integration and backend verification are complete. Profile names and avatars are display data, not identity proof.

## Backend authority and isolated economy

Each platform's player database owns that platform's:
- Gems wallet and ledger;
- Shop inventory;
- purchase orders and payment events;
- rewarded-ad events;
- ratings, match history and Daily Challenge records.

Use provider-scoped repositories and transactions. A payment or ad event must be idempotent within its platform partition. Never credit Gems based only on a client success callback. Verify platform receipts/callbacks server-side, derive the provider from the verified session/event, and resolve product prices and reward amounts from server-side configuration.

The approved economy constraints remain:
- Free rewarded Gems may be claimed repeatedly, but the free-reward balance must not exceed 500. Purchased Gems are not counted against this free-reward cap.
- Existing tentative item prices (Joker x5 = 100 Gems, Shield x3 = 120 Gems) are not approved product decisions and must remain configurable.
- Ranked PvP uses equal server-defined starting loadouts and server-enforced item caps; purchased inventory must not create a ranked advantage.

## Gems persistence currently implemented

Each provider database now has its own `gem_wallets` and `gem_ledger` tables:
- `purchased_balance` and `free_balance` are separate buckets;
- the database enforces non-negative balances and a maximum free balance of 500;
- each ledger row records its source, reason, external event reference and player-scoped idempotency key;
- payment/ad credit operations are backend repository methods and are not exposed as client minting endpoints;
- `GET /economy/v3/gems` returns the authenticated player's balances from the database selected by the verified JWT provider.

Migration: `202612130002_AddProviderGemWallet`. Apply provider migrations independently to VK, Yandex and Guest databases. This schema does not activate any platform payment or rewarded-ad integration. Those integrations must verify the provider's server-side event before calling the corresponding credit operation.

## Platform integration sequence

1. Keep runtime detection and platform-neutral adapters independent of identity storage.
2. Implement and verify each platform's identity flow; add a separate provider partition for each distinct player population.
3. Implement Shop and wallet operations against the authenticated provider's own database.
4. Implement payment verification separately for each platform before enabling purchases.
5. Implement rewarded-ad verification separately for each platform before enabling grants.
6. Add platform-specific smoke tests, configuration and deployment checklists.

## Security and rollout

- Do not accept client-supplied provider, PlayerId, item price, Gems amount, payment status or ad reward amount as authoritative.
- Keep secrets server-side; never embed them in Vite variables or client bundles.
- Feature-flag payments and rewarded-ad grants independently per platform.
- Log payment lifecycle states without raw access tokens, receipts, signatures or secrets.
- Provide an operator reconciliation path for verified payments whose fulfillment was interrupted.
- Do not migrate or merge player data between platform partitions.
