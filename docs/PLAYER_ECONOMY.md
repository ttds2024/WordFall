# WordFall player identity and economy

## Core rule

The internal WordFall `Player ID` owns ratings, progress, wallet and inventory. VK, Odnoklassniki, Yandex and Web are identity/payment/ad providers attached to that internal player. Platform display names and avatars are fetched from the platform SDK at runtime and are not identity keys.

Never merge accounts by matching names. Linking a platform identity requires proof that the user controls that identity and an authenticated WordFall session for the target Player ID. A provider identity must be unique and may belong to only one WordFall player.

## PostgreSQL model

The economy migration creates normalized tables:

- `players`, `player_identities`: internal players and platform identity links.
- `player_wallets`: future platform-independent soft currency balance.
- `player_inventory`: current item counts.
- `reward_catalog`: server-controlled rewards and daily limits.
- `ad_reward_events`: verified rewarded-ad callbacks, unique by provider event ID.
- `inventory_transactions`: append-only grant/spend ledger with idempotency keys.
- `payment_transactions`, `platform_payment_events`: provider purchase state and callback deduplication.

The current VK identity/session implementation is retained for compatibility while the identity-linking flow is migrated. The new schema does not store platform display names or avatars. Provider subject hashes/ciphertext columns are reserved for a future identity migration; encryption keys must live outside PostgreSQL and outside source control.

## Test-data reset migration

The first startup with the reset release creates versioned state documents:

- `ratings-v2`: preserves existing Player IDs, VK account mappings and hashed session tokens, but resets all Elo values to 1500 and clears match statistics, language rating boards and completed-match IDs.
- `daily-challenge-v2`: starts empty. Existing Daily Challenge scores are not imported.

The previous PostgreSQL `ratings` document is deleted only after its identity/session fields have been copied into `ratings-v2`. The old JSON files are left untouched as offline backups and are not used to seed Daily Challenge results. Player inventory, reward catalog and economy ledger tables are not reset.

This is a safe one-time reset for test match/challenge data, not a deletion of player accounts. The `wordfall_state` JSONB compatibility layer remains in this release; moving identity/session state and game results to fully normalized relational tables is a separate migration.

## Rewarded ads (initial monetization)

A reward is granted only after a trusted provider server callback / server-side verification (SSV) has been validated by a concrete provider adapter. A client-side SDK callback such as `onRewarded` is not proof of completion. The provider event ID is unique, so retries cannot credit the same view twice. The server enforces reward catalog configuration and daily limits. The grant and inventory ledger entry are committed in one PostgreSQL transaction.

Initial catalog entries: `ad_jokers_2` (+2 `joker`), `ad_shield_1` (+1 `shield`), and `ad_anti_bad_1` (+1 `anti_bad`), each capped at 10 verified rewards per UTC day. These are configuration defaults, not platform SDK integrations.

## Platform purchases (later phase)

Payment adapters are separate from the economy. VK Votes, OK currency and any future Yandex/web payment mechanism must each verify the platform's server callback or signed receipt before WordFall changes the player's wallet/inventory. A client success message is never authoritative. Payment and callback IDs are unique; refunds must be recorded as compensating ledger transactions rather than deleting history.

No paid purchase endpoint is enabled until a provider-specific adapter and its signature/receipt verification are implemented and tested.

## Security and operations

- Require HTTPS/TLS between clients, platform callbacks and WordFall.
- Keep provider secrets and encryption keys in deployment secrets, never in the database or repository.
- Restrict database access to the application network and use a least-privilege PostgreSQL role.
- Hash or encrypt provider subject identifiers; do not persist profile names/photos.
- Back up PostgreSQL and test restoration; define retention/deletion and incident procedures.
- Encryption is only one part of 152-FZ compliance. Confirm data-controller roles, data location/localization, consent, retention and cross-border transfer requirements with qualified counsel before launch.


## EF Core persistence layer

The normalized economy tables are mapped by `WordFallDbContext` in
`server/WordFall.Server/Persistence`. The Npgsql EF Core provider is used for
PostgreSQL. `PlayerEconomyRepository` is the application-facing persistence
API for inventory reads, verified reward grants and item spending. Economy
HTTP endpoints resolve this repository through dependency injection.

The model maps players, platform identities, wallets, inventory, reward
catalog, verified ad events, inventory ledger and payment records. Database
uniqueness constraints remain the final protection for provider-event and
ledger idempotency. Reward grants and spending run inside database transactions.
Provider callbacks must still be cryptographically verified before the
repository is called.

The existing SQL initializer remains responsible for creating/seeding these
tables during this transition. The EF model is mapped to that existing schema;
this change does not yet convert the legacy rating and Daily Challenge JSONB
stores to relational entities, nor does it remove `wordfall_state`. Those
require a separate data-preserving migration.
