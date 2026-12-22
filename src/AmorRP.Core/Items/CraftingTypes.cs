namespace AmorRP.Core.Items;

public enum CraftingDiscipline { Alchemy, Cooking, Blacksmithing, Tomes }

// Item families are independent of external API versions and wire addresses.
public static class CraftingTypes
{
    public const string GatherPermission = "items.gather.create";
    public const string BlacksmithPermission = "items.blacksmith.create";
    public const string BlacksmithRecipePermission = "items.blacksmith.define";
    public const string AlchemySupplies = "alchemy-supplies";
    public const string CookingSupplies = "cooking-supplies";
    public const string Tome = "tome";
    public const string OtherItem = "other";
    public const string RewardSupply = "supply";
    public static readonly string[] Alchemy = ["potion", "poison", "explosive", "drug", "medicine"];
    public static readonly string[] Cooking = ["meal", "drink", "dessert"];
    public const string TempArmor = "temp-armor";
    public static readonly string[] Blacksmithing = ["weapon", "armor", "shield", TempArmor];

    public static bool HasStackLimit(string type) => Alchemy.Contains(type) || type == TempArmor;
    private static readonly string[] TomeRecipes = [Tome];
    public static readonly string[] Writing = ["book", "letter", "note"];
    public static readonly string[] RewardItems = [OtherItem, RewardSupply];
    public static readonly string[] Consumables = [..Alchemy, ..Cooking, AlchemySupplies, CookingSupplies, Tome];
    public static readonly string[] Stackable = [..Consumables, ..Blacksmithing, ..RewardItems];
    public static readonly string[] All = [..Stackable, ..Writing];

    public static string[] Types(CraftingDiscipline discipline) => discipline switch
    {
        CraftingDiscipline.Cooking => Cooking,
        CraftingDiscipline.Blacksmithing => Blacksmithing,
        CraftingDiscipline.Tomes => TomeRecipes,
        _ => Alchemy
    };

    public static readonly string[] Inventory = [..Stackable];

    public static bool IsConsumable(string type) => Consumables.Contains(type);
    public static bool IsStackable(string type) => Stackable.Contains(type);
    public static bool IsSupply(string type) => type is AlchemySupplies or CookingSupplies;
    public static bool IsGear(string type) => Blacksmithing.Contains(type);
    public static bool IsRecipe(string type) => Alchemy.Contains(type) || Cooking.Contains(type) || IsGear(type) || type == Tome;
    public static bool IsRewardItem(string type) => type is OtherItem or RewardSupply;
    public static bool CanUse(string type, bool appliesWhileCarried) => !appliesWhileCarried
        && (Alchemy.Contains(type) || Cooking.Contains(type) || type == Tome || IsRewardItem(type));
    public static bool IsCooking(string type) => Cooking.Contains(type);
    public static string CraftPermission(string type) => IsGear(type) ? BlacksmithPermission : IsCooking(type) ? "items.cooking.create" : "items.potion.create";
    public static string RecipePermission(string type) => IsGear(type) ? BlacksmithRecipePermission : IsCooking(type) ? "items.cooking.define" : "items.potion.define";
    public static IReadOnlyList<string> ClassGameplayGrants { get; } =
        Array.AsReadOnly(new[] { "items.potion.create", "items.cooking.create", GatherPermission, BlacksmithPermission });

    public static string QuotaKind(string type) => type == Tome ? "letters" : IsGear(type) ? AmorRP.Core.Combat.CombatRules.BlacksmithingQuota : IsCooking(type) ? "cooking_points" : "potion_points";
}
