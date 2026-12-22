namespace AmorRP.Core.Combat;

public static class SkillLibraryRules
{
    public const int MaximumSkills = 64;
    public const int MaximumNameLength = 80;
    public const int MaximumDescriptionLength = 300;
}

public static class SkillIconIds
{
    public const string Strike = "strike";
    public const string Magic = "magic";
    public const string Heal = "heal";
    public const string Shield = "shield";
    public const string Spark = "spark";

    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly<string>([Strike, Magic, Heal, Shield, Spark]);
}
