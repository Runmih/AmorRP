using AmorRP.Contracts.Seasons;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private bool initialAllowancesEdited;
    private Guid? copyFromSeason;
    private bool copySeasonInventory = true;
    public Action? OpenCreateCommunity { get; set; }
    public Action? CloseCreateCommunity { get; set; }
    public bool CanDrawCommunityForms => CanCreateSeasons && session != null && session.AccessExpiresAt > DateTimeOffset.UtcNow
        && player.IsLoaded && player.HomeWorld.IsValid
        && session.Character.DisplayName == player.CharacterName
        && session.Character.HomeWorldName == player.HomeWorld.Value.Name.ToString();

    public void DrawCreateCommunity() => DrawCommunityForm();

    private void DrawCommunityForm()
    {
        if (!CanDrawCommunityForms) return;
        if (!CanCreateSeasons) return;
        ImGui.BeginChild("CommunityFormContent", System.Numerics.Vector2.Zero, false);
        ImGui.PushItemWidth(-1);
        ImGui.TextUnformatted($"{session!.Character.DisplayName} @ {session.Character.HomeWorldName}");
        ImGui.TextUnformatted($"Seasons: {communities.Length}");
        ImGui.Spacing();
        DrawCreateCommunityForm();
        ImGui.PopItemWidth();
        ImGui.EndChild();

    }

    private void DrawCreateCommunityForm()
    {
        FieldLabel("Season name"); LimitedInput("##NewCommunityName", ref name, 80, countCodeUnits: true);
        var sources = communities.Where(entry => entry.OwnerCharacterId == session!.Character.Id && entry.SeasonState != "draft").ToArray();
        var source = Array.Find(sources, entry => entry.Id == copyFromSeason);
        FieldLabel("Copy from season");
        if (ImGui.BeginCombo("##SeasonCopySource", source?.Name ?? "Start empty"))
        {
            if (ImGui.Selectable("Start empty", source == null)) copyFromSeason = null;
            foreach (var entry in sources)
                if (ImGui.Selectable($"{entry.Name} · {entry.SeasonState}###SeasonCopy{entry.Id}", entry.Id == copyFromSeason)) copyFromSeason = entry.Id;
            ImGui.EndCombo();
            source = Array.Find(sources, entry => entry.Id == copyFromSeason);
        }
        if (source == null)
        {
            FieldLabel("Description"); WrappedInput("##NewCommunityDescription", ref description, 8192, new(-1, 85), maximumCharacters: SeasonEdit.MaximumDescriptionCharacters);
            FieldLabel("Currency name"); LimitedInput("##NewCurrencyName", ref currencyName, 80, countCodeUnits: true);
            FieldLabel("Initial written items / character / week"); initialAllowancesEdited |= ImGui.InputInt("##InitialWrittenItems", ref initialLetters);
        }
        else
        {
            Wrapped("Copies the season settings, World guide, groups, classes, skills, effects, recipes and shop listings as they are now.");
            ImGui.Checkbox("Carry over player items and group stock", ref copySeasonInventory);
        }
        Wrapped("You can edit the private draft before activating it for everyone.");
        ImGui.BeginDisabled(WriteBlocked);
        if (ImGui.Button("Create draft"))
            Mutate("POST", "api/v2/seasons", source == null
                ? new SeasonCreate(name, description, currencyName, symbol, initialLetters)
                : new SeasonCreate(name, "", source.Currency.Name, source.Currency.Symbol, 0, source.Id, copySeasonInventory));
        ImGui.EndDisabled();
    }

    private void ResetCommunityForms()
    {
        name = description = ""; currencyName = "Coins"; symbol = "C";
        initialLetters = serviceLimits?.DefaultLettersPerWeek ?? 5;
        initialAllowancesEdited = false;
        copyFromSeason = null;
        copySeasonInventory = true;
        CloseCreateCommunity?.Invoke();
    }
}
