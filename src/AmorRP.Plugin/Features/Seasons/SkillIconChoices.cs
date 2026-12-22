using AmorRP.Core.Combat;

namespace AmorRP.Plugin.Features.Seasons;

internal static class SkillIconChoices
{
    internal readonly record struct Choice(string Id, string Label);

    private static readonly Choice[] Choices =
    [
        new(SkillIconIds.Strike, "Strike"),
        new(SkillIconIds.Magic, "Magic"),
        new(SkillIconIds.Heal, "Healing"),
        new(SkillIconIds.Shield, "Shield"),
        new(SkillIconIds.Spark, "Spark")
    ];

    public static ReadOnlySpan<Choice> All => Choices;
}
