namespace AmorRP.Core.Combat;

public static class ProgressionRules
{
    public const int MaximumUpgradeAmount = 100;
    public const int MaximumPermanentBonus = 1000;
    public const int MaximumApCost = 1000;
    public const string Health = "hp";
    public const string AbilityPoints = "ap";
    public const string ArmorClass = "ac";
    public const string Movement = "movement";
    public const string PointBuy = "stat_points";

    private static readonly string[] CraftingKinds = ["potion_points", "cooking_points", CombatRules.BlacksmithingQuota, "gathering_points"];
    public static IReadOnlyList<string> CraftingQuotas { get; } = Array.AsReadOnly(CraftingKinds);
    public static IReadOnlyList<string> RecoveryResources { get; } = Array.AsReadOnly<string>([Health, AbilityPoints, .. CraftingKinds, "letters"]);

    public static int CraftingIndex(string kind) => Array.IndexOf(CraftingKinds, kind);
    public static int AbilityIndex(string? ability)
    {
        for (var i = 0; i < CombatRules.Abilities.Count; i++)
            if (CombatRules.Abilities[i] == ability) return i;
        return -1;
    }

    public static bool IsUpgradeTarget(string? resource) => resource is ArmorClass or Health or AbilityPoints or Movement or PointBuy
        || resource != null && (CraftingQuotas.Contains(resource) || CombatRules.Abilities.Contains(resource));

    public static int RecoveryAmount(int current, int maximum, int amount, bool restoreFull = false, bool allowOverflow = false)
    {
        var missing = Math.Max(0, maximum - current);
        if (restoreFull) return missing;
        return Math.Min(amount, allowOverflow ? int.MaxValue - current : missing);
    }

    public static string ResourceName(string? resource) => resource switch
    {
        Health => "HP",
        AbilityPoints => "AP",
        ArmorClass => "AC",
        Movement => "Movement",
        PointBuy => "Point-buy points",
        "potion_points" => "Alchemy points",
        "cooking_points" => "Cooking points",
        CombatRules.BlacksmithingQuota => "Blacksmithing points",
        "gathering_points" => "Gathering and Hunting points",
        "letters" => "Writing points",
        _ => resource ?? "Resource"
    };

    public static int EffectiveScore(int score, int status) => Math.Clamp(score + status, 1, 30);

    public static int StatusTotal(IEnumerable<int> amounts)
    {
        var bonus = 0;
        var penalty = 0;
        foreach (var amount in amounts)
        {
            bonus = Math.Max(bonus, amount);
            penalty = Math.Min(penalty, amount);
        }
        return bonus + penalty;
    }
}
