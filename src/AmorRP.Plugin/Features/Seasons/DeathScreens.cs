using AmorRP.Plugin.Services.Ui;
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
        ImGui.SetNextItemWidth(Math.Max(1, (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) * .5f));
        ImGui.InputInt("##Duration", ref amount);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        ImGui.Combo("##Unit", ref unit, ["Minutes", "Hours", "Days"], 3);
        ImGui.PopID();
        return Math.Clamp(amount, 1, DeathPolicy.MaxMinutes / factors[unit]) * factors[unit];
    }

    private int deathMoodleIndex = 1;
    private static readonly string[] DeathLabels = ["Downed", "Weakness", "Dead"];

    private static string FormatDeathDuration(int minutes) => minutes % 1440 == 0 ? $"{minutes / 1440}d" :
        minutes % 60 == 0 ? $"{minutes / 60}h" : $"{minutes}m";

    private void DrawDeathSettings()
    {
        ReadCombatPolicy();
        DrawRefreshState(combatPolicyRefresh, "Death and revival");
        if (combatPolicy is not { } saved || combatDraft is not { } draft || draft.DownedEffect == null) return;
        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
        var rules = draft.Death ?? new DeathPolicy();
        var dc = rules.BaseDc;
        var increase = rules.Increment;
        var weak = rules.WeaknessMinutes;
        if (BeginFormColumns("DeathColumns", 40, 1, 1))
        {
            ImGui.TableNextColumn();
            BeginContentCard("DeathRules", "Death saves");
            if (BeginFormColumns("DeathDifficulty", 16, 1, 1))
            {
                ImGui.TableNextColumn();
                FieldLabel("Base DC");
                ImGui.InputInt("##BaseDC", ref dc, 0);
                ImGui.TableNextColumn();
                FieldLabel("DC per recovery");
                ImGui.InputInt("##Increase", ref increase, 0);
                ImGui.EndTable();
            }
            dc = Math.Max(1, dc);
            increase = Math.Max(0, increase);
            Wrapped("Three successes restore 1 HP. Three failures cause death. A natural 20 restores 1 HP immediately. A natural 1 counts as two failures.");
            ImGui.TextDisabled("First three times downed");
            ImGui.TextColored(InventoryGold, $"DC {dc}   →   DC {dc + (long)increase}   →   DC {dc + 2L * increase}");
            EndContentCard();

            ImGui.TableNextColumn();
            BeginContentCard("WeaknessRules", "Weakness");
            weak = DurationInput("Duration", weak, ref weaknessUnit);
            Wrapped("Surviving death saves or receiving healing while downed adds one stack and restarts the timer.");
            Wrapped("All stacks expire together. There is no cap.");
            EndContentCard();
            ImGui.EndTable();
        }

        BeginContentCard("DeathMoodles", "Moodles");
        MoodleEffect[] effects = [draft.DownedEffect, rules.WeaknessMoodle(), rules.DeadMoodle()];
        bool[] shown = [rules.ShowDowned, rules.ShowWeakness, rules.ShowDead];
        for (var i = 0; i < DeathLabels.Length; i++)
        {
            var label = $"{DeathLabels[i]} · {(shown[i] ? "On" : "Off")}";
            if (i > 0) UiPanels.ContinueLine(ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2);
            if (UiPanels.TintedButton(label + "###DeathState" + i, default,
                deathMoodleIndex == i ? PluginTheme.SelectedButton : ImGui.GetStyle().Colors[(int)ImGuiCol.Button]))
                deathMoodleIndex = i;
        }
        var index = deathMoodleIndex;
        ImGui.PushID(DeathLabels[index]);
        ImGui.Checkbox($"Show {DeathLabels[index]} Moodle", ref shown[index]);
        if (BeginFormColumns("DeathMoodleFields", 32, 1, 1))
        {
            ImGui.TableNextColumn();
            var effect = effects[index];
            var (name, description, icon, _, _) = effect;
            FieldLabel("Display name");
            ImGui.InputText("##Name", ref name, 321);
            FieldLabel("Status icon ID");
            ImGui.InputInt("##Icon", ref icon);
            FieldLabel("Description");
            ImGui.InputTextMultiline("##Description", ref description, 1201, new(-1, ImGui.GetTextLineHeightWithSpacing() * 3));
            effects[index] = effect with { Name = name, Description = description, IconId = icon };
            ImGui.TableNextColumn();
            DrawSectionHeading(index == 1 ? "Player preview · 2 stacks" : "Player preview");
            if (!shown[index]) Wrapped("Hidden in Moodles. Gameplay rules still apply.");
            else
            {
                DrawMoodlePreview(effects[index]);
                if (index == 1)
                    ImGui.TextColored(InventoryGold, $"Death save DC +{2L * increase} · DC {dc + 2L * increase}");
                if (index != 0) ImGui.TextDisabled($"{FormatDeathDuration(index == 1 ? weak : rules.DeathMinutes)} remaining");
            }
            ImGui.EndTable();
        }
        ImGui.PopID();
        EndContentCard();

        BeginContentCard("RevivalRules", "Citadel revival · Active");
        var delay = DurationInput("Time dead", rules.DeathMinutes, ref deathUnit);
        Wrapped("Death blocks rolls, trading, purchases and crafting. Revival restores full HP and AP, clears Weakness and keeps all items. Hell Mode is in Testing.");
        EndContentCard();
        var updated = rules with
        {
            BaseDc = dc, Increment = increase, WeaknessMinutes = weak, DeathMinutes = delay,
            DeadEffect = effects[2] == rules.DeadMoodle() ? rules.DeadEffect : effects[2],
            WeaknessEffect = effects[1] == rules.WeaknessMoodle() ? rules.WeaknessEffect : effects[1],
            ShowDowned = shown[0], ShowWeakness = shown[1], ShowDead = shown[2]
        };
        combatDraft = draft with { DownedEffect = effects[0], Death = updated };
        var invalid = Array.FindIndex(effects, effect => !ValidMoodle(effect, out _));
        if (invalid >= 0) Wrapped($"Check the {DeathLabels[invalid]} Moodle name, icon and description.");
        ImGui.BeginDisabled(invalid >= 0 || effects[0] == saved.DownedEffect && updated == saved.Death);
        if (ActionButton("Save death settings"))
            Mutate("PUT", CombatPolicyPath, saved with { DownedEffect = effects[0], Death = updated });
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
