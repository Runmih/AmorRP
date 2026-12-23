using System.Numerics;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Roleplay;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private Guid? areaSkill, areaTurn;
    private int? areaCenter, bossCenter;
    private int areaRotation, bossRotation;
    private int[]? bossPattern;

    private CombatSkill? AreaSkill(PlaySessionView room) =>
        areaTurn == room.Encounter?.TurnId && room.Encounter?.Acted != true
            ? room.Skills?.FirstOrDefault(s => s.Id == areaSkill && (s.Radius > 0 || s.Pattern != null)) : null;

    private bool InRange(PlaySessionView room, int index, int range)
    {
        var caster = room.Figurines?.FirstOrDefault(f => f.OwnerId == session?.Character.Id);
        return caster != null && (range == 0 || SessionGrid.Distance(caster.Index, index, room.GridSize) <= range);
    }

    private void DrawInitiative(PlaySessionView room, bool host)
    {
        if (room.Encounter is not { } battle)
        {
            if (host)
            {
                ImGui.BeginDisabled(!CanEditBoard || room.Figurines is not { Length: > 0 });
                if (ImGui.Button("Start combat")) ChangePlaySession(new("begin_combat", room.Id), "Roll initiative");
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip("Place all participants first. Initiative uses 1d20 + DEX for players and 1d20 for enemies.");
            }
            return;
        }
        string Label(SessionUnit unit)
        {
            var figure = room.Figurines?.FirstOrDefault(f => f.Id == unit.Pawn);
            if (figure == null) return "?";
            if (figure.Enemy is not { } enemy) return $"Player {figure.Label}";
            return enemy.Name == figure.Label ? $"Enemy {figure.Label}" : $"Enemy {figure.Label} ({enemy.Name})";
        }
        var current = battle.Current;
        var mine = current.Player == session?.Character.Id || current.Player == null && host;
        BeginContentCard("TurnOrder", $"Round {battle.Round}   ·   {Label(current)} to act");
        Wrapped(string.Join("   |   ", battle.Order.Select(u =>
            $"{(u == current ? "Now: " : "")}{Label(u)} ({u.Initiative})" + (u.Stun > 0 ? $" · stun {u.Stun}" : ""))));
        if (battle.Skipped.Length > 0) ImGui.TextDisabled("Skipped due to stun: " + battle.Skipped);
        ImGui.TextColored(InventoryGold, $"Movement {Math.Max(0, current.Movement - battle.Moved)}/{current.Movement}   ·   {(battle.Acted ? "Action used" : "1 action")}");
        ImGui.BeginDisabled(!CanEditBoard);
        if ((mine || host) && ImGui.Button(mine ? "End turn" : "Skip turn"))
            ChangePlaySession(new("end_turn", room.Id, TurnId: battle.TurnId), "End turn");
        if (host)
        {
            ImGui.SameLine();
            if (ImGui.Button("End combat")) ChangePlaySession(new("end_combat", room.Id, TurnId: battle.TurnId), "End combat");
        }
        ImGui.EndDisabled();
        EndContentCard();
    }

    private void DrawSessionActions(PlaySessionView room)
    {
        var battle = room.Encounter;
        var target = sessionTarget;
        var targetName = target is { } selected ? SessionTargetName(room, selected) : null;
        var targetPawn = room.Figurines?.FirstOrDefault(f => FigurineTarget(f) == target);
        var canAct = CanEditBoard && room.CanAct && (battle == null || !battle.Acted && battle.Current.Player == session?.Character.Id);
        var path = $"api/v2/seasons/{playSessionSeason}/combat";
        bool CanReach(int range) => targetName != null && target?.Player != session?.Character.Id &&
            (range == 0 && battle == null || targetPawn != null && InRange(room, targetPawn.Index, range));

        BeginContentCard("SessionActions", $"Actions   ·   {room.AbilityPoints} AP");
        Wrapped(targetName == null ? "Select a pawn or choose an area skill." : $"Target: {targetName}");
        DrawSectionHeading("Ability checks");
        ImGui.BeginDisabled(!canAct);
        foreach (var ability in SkillAbilities)
        {
            UiPanels.ContinueLine(ImGui.CalcTextSize(ability).X + ImGui.GetStyle().FramePadding.X * 2);
            if (ImGui.Button(ability + "###Check" + ability))
                Mutate("POST", path + "/checks", new CombatCheck(ability, CombatDestination(), battle?.TurnId),
                    activity: $"Roll {ability} check");
        }
        ImGui.EndDisabled();
        DrawSectionHeading("Attack");
        ImGui.BeginDisabled(!canAct || !CanReach(battle == null ? 0 : 1));
        var label = $"Attack · {(room.Attack?.Weapon ?? "Unarmed").Replace("##", "# #")}";
        if (UiPanels.TintedButton(label + "###SessionAttack", Vector2.Zero, PluginTheme.SelectedButton))
            Mutate("POST", path + "/attacks", new CombatAttack(target?.Player ?? Guid.Empty, CombatDestination(), room.Id, target?.Enemy, battle?.TurnId),
                activity: $"Attack {targetName}");
        ImGui.EndDisabled();
        if (battle != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Range 1");
        foreach (var group in (room.Skills ?? []).GroupBy(s => s.Kind))
        {
            DrawSectionHeading(group.Key == "spell" ? "Spells" : "Skills");
            foreach (var skill in group)
            {
                var self = skill.Target == "self";
                var area = skill.Radius > 0 || skill.Pattern != null;
                var weapons = skill.Effects.FirstOrDefault(e => e.Kind == "weapon")?.WeaponTypes;
                var text = $"{SkillLabel(skill)} · {skill.ApCost} AP" + (skill.Pattern != null ? " · Custom area" : area ? $" · Area {skill.Radius}" : "");
                UiPanels.ContinueLine(ImGui.CalcTextSize(text).X + ImGui.GetStyle().FramePadding.X * 2);
                ImGui.BeginDisabled(!canAct || room.SkillLibraryVersion == null || room.AbilityPoints < skill.ApCost ||
                    !self && !area && !CanReach(skill.Range));
                if (ImGui.Button(text + "###SessionSkill" + skill.Id))
                {
                    areaCenter = null;
                    areaRotation = 0;
                    controlledEnemyId = null;
                    areaTurn = battle?.TurnId;
                    areaSkill = area ? skill.Id : null;
                    if (!area)
                        Mutate("POST", path + "/skill-uses", new SkillUse(skill.Id, room.SkillLibraryVersion!.Value,
                            self ? null : target?.Player, CombatDestination(), room.Id, self ? null : target?.Enemy, battle?.TurnId),
                            activity: $"Use {skill.Name} on {(self ? "yourself" : targetName)}");
                }
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip($"{skill.Description}\n{(weapons == null ? "" : "Requires " + string.Join(" or ", weapons) + "\n")}{(self ? "Self" : skill.Range == 0 ? "Unlimited range" : $"Range {skill.Range}")}");
            }
        }
        if (AreaSkill(room) is { } chosen)
        {
            ImGui.Separator();
            Wrapped($"{chosen.Name} · Choose a center on the board. Highlighted squares show the area.");
            if (chosen.Pattern != null && ImGui.Button("Rotate 90 degrees")) areaRotation = (areaRotation + 1) % 4;
            if (areaCenter is { } center && center < room.Layout.CellCount)
            {
                var targets = SessionGrid.Targets(room.Figurines ?? [], room.GridSize, center, chosen, areaRotation);
                var reachable = InRange(room, center, chosen.Range);
                Wrapped(!reachable ? "Out of range." : targets.Length == 0 ? "No targets." :
                    "Targets: " + string.Join(", ", targets.Select(f => SessionTargetName(room, FigurineTarget(f)))));
                ImGui.BeginDisabled(!reachable || !canAct || targets.Length == 0 || room.AbilityPoints < chosen.ApCost);
                if (ImGui.Button($"Confirm · {chosen.ApCost} AP"))
                {
                    Mutate("POST", path + "/skill-uses", new SkillUse(chosen.Id, room.SkillLibraryVersion!.Value,
                        null, CombatDestination(), room.Id, TurnId: battle?.TurnId, Center: center, Preview: targets.Select(f => f.Id).ToArray(), Rotation: areaRotation),
                        activity: $"Use {chosen.Name} on {targets.Length} targets");
                    areaSkill = null;
                }
                ImGui.EndDisabled();
                ImGui.SameLine();
            }
            if (ImGui.Button("Cancel area")) areaSkill = null;
        }
        EndContentCard();
    }
}
