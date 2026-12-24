using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private int weaknessUnit = 2, deathUnit = 1;
    private bool hellTest, shadowRealmTest;

    private static int DurationInput(string label, int minutes, ref int unit)
    {
        int[] factors = [1, 60, 1440];
        if (minutes % factors[unit] != 0) unit = 0;
        var amount = minutes / factors[unit];
        ImGui.PushID(label);
        ImGui.TextUnformatted(label);
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 8);
        ImGui.InputInt("##Duration", ref amount);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 8);
        ImGui.Combo("##Unit", ref unit, ["Minutes", "Hours", "Days"], 3);
        ImGui.PopID();
        return Math.Clamp(amount, 1, DeathPolicy.MaxMinutes / factors[unit]) * factors[unit];
    }

    private void DrawDeathSettings()
    {
        ReadCombatPolicy();
        DrawRefreshState(combatPolicyRefresh, "Death and revival");
        if (combatPolicy is not { } saved || combatDraft is not { } draft) return;
        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
        var rules = draft.Death ?? new DeathPolicy();
        var dc = rules.BaseDc;
        var increase = rules.Increment;
        BeginContentCard("DeathRules", "Death saving throws");
        Wrapped("Three successes restore 1 HP. Three failures cause death. A natural 20 immediately restores 1 HP. A natural 1 counts as two failures.");
        ImGui.InputInt("Base DC", ref dc);
        ImGui.InputInt("DC increase per recovery", ref increase);
        Wrapped("Surviving or receiving healing while downed adds weakness and refreshes its duration. The DC has no upper gameplay limit.");
        var weak = DurationInput("Weakness duration", rules.WeaknessMinutes, ref weaknessUnit);
        var downed = draft.DownedEffect;
        var valid = DrawMoodleEditor("Downed", ref downed, ownership: true, persistentDescription: "Displayed while waiting for death saves or healing.");
        EndContentCard();
        BeginContentCard("RevivalRules", "Citadel Revival");
        ImGui.TextColored(InventoryGold, "Active");
        Wrapped("The timer or a resurrection effect restores full HP and AP, clears weakness and keeps all items. Hell Mode is available in Testing only.");
        var delay = DurationInput("Death duration", rules.DeathMinutes, ref deathUnit);
        MoodleEffect? dead = rules.DeadMoodle();
        valid &= DrawMoodleEditor("Dead", ref dead, ownership: true, persistentDescription: "Displayed until revival.");
        EndContentCard();
        var updated = new DeathPolicy(Math.Max(1, dc), Math.Max(0, increase), weak, delay, dead);
        combatDraft = draft with { DownedEffect = downed, Death = updated };
        ImGui.BeginDisabled(!valid || downed == saved.DownedEffect && updated == saved.Death);
        if (ActionButton("Save death settings"))
            Mutate("PUT", CombatPolicyPath, saved with { DownedEffect = downed, Death = updated });
        ImGui.EndDisabled();
        ImGui.EndDisabled();
    }

    private void DrawHellTest()
    {
        BeginContentCard("DeathPreview", "Death mode preview");
        Wrapped("Local simulation only. Live characters use Citadel Revival.");
        var revival = !hellTest;
        if (ImGui.Checkbox("Citadel Revival", ref revival)) hellTest = !revival;
        ImGui.Checkbox("Hell Mode", ref hellTest);
        if (!hellTest) shadowRealmTest = false;
        if (!shadowRealmTest && ImGui.Button("Simulate death"))
        {
            shadowRealmTest = hellTest;
            if (!hellTest) ImGui.OpenPopup("Revival preview");
        }
        if (ImGui.BeginPopup("Revival preview"))
        {
            ImGui.TextUnformatted("Revival timer complete · Full HP and AP");
            ImGui.EndPopup();
        }
        if (shadowRealmTest)
        {
            Wrapped("Shadow Realm · Awaiting rescue");
            if (ImGui.Button("Simulate party rescue")) shadowRealmTest = false;
        }
        EndContentCard();
    }

    private static string DeathTime(DateTimeOffset until)
    {
        var left = until - DateTimeOffset.UtcNow;
        return left <= TimeSpan.Zero ? "Reviving…" : $"{(int)left.TotalHours}h {left.Minutes:00}m {left.Seconds:00}s";
    }

    private void DrawDeathActions(CombatSheet sheet, Guid? room = null)
    {
        if (sheet.Death is not { } state) { Wrapped("Downed · Waiting for character data"); return; }
        if (state.DeadUntil is { } until)
        {
            DrawSectionHeading("Dead");
            Wrapped($"Revival · {DeathTime(until)}");
            Wrapped("Another player can resurrect you early.");
            return;
        }
        DrawSectionHeading($"Death save · DC {state.Dc}");
        Wrapped($"Successes {state.Successes}/3   ·   Failures {state.Failures}/3");
        if (room.HasValue && state.BattleId != null && room != state.BattleId) Wrapped("You are fighting in another session.");
        else if (state.BattleId.HasValue && !state.TurnId.HasValue) Wrapped("Waiting for your turn.");
        else if (ActionButton("Roll death save · d20"))
            Mutate("POST", CombatPath + "/death-saves", new DeathSave(sheet.Version, state.BattleId, state.TurnId));
        if (combatFeedback.StartsWith("Death save ", StringComparison.Ordinal)) Wrapped(combatFeedback);
    }
}
