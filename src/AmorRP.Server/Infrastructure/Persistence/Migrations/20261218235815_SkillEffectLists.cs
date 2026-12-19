using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AmorRP.Server.Infrastructure.Persistence.Migrations;

public partial class SkillEffectLists : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE communities
            SET "SkillCatalog" = (
                SELECT jsonb_agg(
                    (skill - 'Effect' - 'DiceCount' - 'DiceSides' - 'EffectAbility' - 'StatusEffect')
                    || jsonb_build_object('Effects',
                        CASE WHEN skill->>'Effect' = 'status' THEN '[]'::jsonb
                             ELSE jsonb_build_array(jsonb_build_object(
                                 'Kind', skill->>'Effect', 'DiceCount', skill->'DiceCount',
                                 'DiceSides', skill->'DiceSides', 'Ability', skill->'EffectAbility'))
                        END
                        || CASE WHEN skill->>'StatusEffect' IS NULL THEN '[]'::jsonb
                                ELSE jsonb_build_array(jsonb_build_object('Kind', 'status', 'Status', skill->'StatusEffect'))
                           END)
                    ORDER BY position)::text
                FROM jsonb_array_elements("SkillCatalog"::jsonb) WITH ORDINALITY AS items(skill, position))
            WHERE jsonb_array_length("SkillCatalog"::jsonb) > 0
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                IF EXISTS (
                    SELECT 1 FROM communities
                    CROSS JOIN LATERAL jsonb_array_elements("SkillCatalog"::jsonb) AS items(skill)
                    WHERE jsonb_array_length(skill->'Effects') > 2
                       OR (jsonb_array_length(skill->'Effects') = 2 AND
                          (skill->'Effects'->0->>'Kind' = 'status' OR skill->'Effects'->1->>'Kind' <> 'status'))
                ) THEN
                    RAISE EXCEPTION 'The old skill format cannot store all saved effects.';
                END IF;
            END $$;

            UPDATE communities
            SET "SkillCatalog" = (
                SELECT jsonb_agg(
                    (skill - 'Effects') || jsonb_build_object(
                        'Effect', skill->'Effects'->0->>'Kind',
                        'DiceCount', COALESCE((skill->'Effects'->0->>'DiceCount')::int, 0),
                        'DiceSides', COALESCE((skill->'Effects'->0->>'DiceSides')::int, 0),
                        'EffectAbility', skill->'Effects'->0->'Ability',
                        'StatusEffect', CASE WHEN skill->'Effects'->0->>'Kind' = 'status'
                                             THEN skill->'Effects'->0->'Status'
                                             ELSE skill->'Effects'->1->'Status' END)
                    ORDER BY position)::text
                FROM jsonb_array_elements("SkillCatalog"::jsonb) WITH ORDINALITY AS items(skill, position))
            WHERE jsonb_array_length("SkillCatalog"::jsonb) > 0
            """);
    }
}
