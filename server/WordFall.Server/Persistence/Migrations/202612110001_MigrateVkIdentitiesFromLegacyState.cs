using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace WordFall.Server.Persistence.Migrations;

/// <summary>
/// Copies legacy VK provider-subject to PlayerId mappings into the normalized identity table.
/// Player IDs are copied verbatim; this migration never links different providers or merges players.
/// </summary>
[DbContext(typeof(WordFallDbContext))]
[Migration("202612110001_MigrateVkIdentitiesFromLegacyState")]
public sealed class MigrateVkIdentitiesFromLegacyState : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS pgcrypto;");
        migrationBuilder.Sql("""
            DO $migration$
            DECLARE
                legacy_payload jsonb;
                conflicting_mapping boolean;
            BEGIN
                -- The old state table is intentionally optional: fresh databases have nothing to import.
                IF to_regclass('wordfall_state') IS NULL THEN
                    RETURN;
                END IF;

                -- PR #116 moved the ratings document to ratings-v2. Support pre-#116 installs too.
                SELECT payload INTO legacy_payload
                FROM wordfall_state
                WHERE state_key = 'ratings-v2';

                IF legacy_payload IS NULL THEN
                    SELECT payload INTO legacy_payload
                    FROM wordfall_state
                    WHERE state_key = 'ratings';
                END IF;

                IF legacy_payload IS NULL THEN
                    RETURN;
                END IF;

                IF jsonb_typeof(legacy_payload->'vkAccounts') IS DISTINCT FROM 'object' THEN
                    RAISE EXCEPTION 'Legacy ratings document has no valid vkAccounts object; refusing identity migration';
                END IF;

                -- Preserve every legacy PlayerId, including players which have not yet played a rated match.
                INSERT INTO players(player_id)
                SELECT player_id
                FROM (
                    SELECT jsonb_object_keys(
                        CASE WHEN jsonb_typeof(legacy_payload->'players') = 'object'
                             THEN legacy_payload->'players' ELSE '{}'::jsonb END
                    ) AS player_id
                    UNION
                    SELECT value AS player_id
                    FROM jsonb_each_text(legacy_payload->'vkAccounts')
                ) AS legacy_players
                WHERE player_id IS NOT NULL AND length(player_id) BETWEEN 1 AND 128
                ON CONFLICT (player_id) DO NOTHING;

                -- A provider subject must never silently move to a different PlayerId.
                SELECT EXISTS (
                    SELECT 1
                    FROM jsonb_each_text(legacy_payload->'vkAccounts') AS legacy(vk_subject, player_id)
                    JOIN player_identities existing
                      ON existing.provider = 'vk'
                     AND existing.provider_subject_hash = digest(convert_to(legacy.vk_subject, 'UTF8'), 'sha256')
                    WHERE existing.player_id <> legacy.player_id
                ) INTO conflicting_mapping;

                IF conflicting_mapping THEN
                    RAISE EXCEPTION 'VK identity conflict: an existing provider subject maps to a different PlayerId';
                END IF;

                -- Hash VK subjects using SHA-256, matching the normalized identity key format.
                -- Do not copy plaintext provider subjects into the ciphertext column.
                INSERT INTO player_identities(
                    player_id, provider, provider_subject_hash, provider_subject_ciphertext, linked_at
                )
                SELECT legacy.player_id,
                       'vk',
                       digest(convert_to(legacy.vk_subject, 'UTF8'), 'sha256'),
                       NULL,
                       now()
                FROM jsonb_each_text(legacy_payload->'vkAccounts') AS legacy(vk_subject, player_id)
                JOIN players p ON p.player_id = legacy.player_id
                ON CONFLICT (provider, provider_subject_hash) DO NOTHING;

                -- Validate the complete mapping before allowing the migration transaction to commit.
                IF EXISTS (
                    SELECT 1
                    FROM jsonb_each_text(legacy_payload->'vkAccounts') AS legacy(vk_subject, player_id)
                    LEFT JOIN player_identities migrated
                      ON migrated.provider = 'vk'
                     AND migrated.provider_subject_hash = digest(convert_to(legacy.vk_subject, 'UTF8'), 'sha256')
                     AND migrated.player_id = legacy.player_id
                    WHERE migrated.identity_id IS NULL
                ) THEN
                    RAISE EXCEPTION 'VK identity migration validation failed; transaction rolled back';
                END IF;
            END
            $migration$;
            """);
    }

    // Identity mappings are durable account data. Down deliberately does not delete them.
    protected override void Down(MigrationBuilder migrationBuilder) { }
}
