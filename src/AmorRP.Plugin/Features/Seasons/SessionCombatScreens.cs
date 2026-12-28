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
    private int bossRotation;
    private Guid queueRoom, queueTurn;
    private float queueOffset, chipWidth, previousWidth;
    private string currentChip = "", previousChip = "";

    private int CasterIndex(PlaySessionView room) =>
        room.Figurines?.FirstOrDefault(f => f.OwnerId == session?.Character.Id)?.Index ?? 0;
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
            queueRoom = Guid.Empty;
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
            if (figure.Enemy is not { } enemy)
            {
                var name = room.Players.FirstOrDefault(p => p.Id == unit.Player)?.Name;
                return $"{figure.Label} · {name}";
            }
            return enemy.Name == figure.Label ? $"Enemy {figure.Label}" : $"Enemy {figure.Label} ({enemy.Name})";
        }
        var current = battle.Current;
        ImGui.TextColored(InventoryGold, $"Round {battle.Round}");
        if (battle.Skipped.Length > 0) ImGui.TextDisabled("Skipped due to stun: " + battle.Skipped);
        if (queueTurn != battle.TurnId)
        {
            previousWidth = chipWidth;
            previousChip = currentChip;
            queueOffset = queueRoom == room.Id ? chipWidth : 0;
            queueTurn = battle.TurnId;
            queueRoom = room.Id;
        }
        queueOffset = Math.Max(0, queueOffset - ImGui.GetIO().DeltaTime * previousWidth * 3);
        if (ImGui.BeginChild("Initiative", new(0, ImGui.GetFrameHeight() + ImGui.GetStyle().ScrollbarSize + 3),
            false, ImGuiWindowFlags.HorizontalScrollbar))
        {
            if (queueOffset > 0)
            {
                ImGui.SetScrollX(0);
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + queueOffset - previousWidth);
                ImGui.Button(previousChip + "###Previous");
                ImGui.SameLine();
                ImGui.SetCursorPosX(queueOffset);
            }
            string Chip(SessionUnit unit) => $"{Label(unit)} · {unit.Initiative}" + (unit.Stun > 0 ? $" · stun {unit.Stun}" : "");
            var style = ImGui.GetStyle();
            var upcoming = battle.Order.Where(u => u.Pawn != current.Pawn)
                .Sum(u => ImGui.CalcTextSize(Chip(u)).X + style.FramePadding.X * 2 + style.ItemSpacing.X);
            var right = ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - upcoming + style.ItemSpacing.X;
            for (var i = 0; i < battle.Order.Length; i++)
            {
                var unit = battle.Order[(battle.Index + i) % battle.Order.Length];
                var text = (i == 0 ? "Now · " : "") + Chip(unit);
                if (i > 0)
                {
                    ImGui.SameLine();
                    if (i == 1) ImGui.SetCursorPosX(Math.Max(right, ImGui.GetCursorPosX() + ImGui.GetFontSize()));
                    ImGui.PushStyleColor(ImGuiCol.Text, style.Colors[(int)ImGuiCol.TextDisabled]);
                }
                if (UiPanels.TintedButton(text + "###" + unit.Pawn, Vector2.Zero, i == 0 ? PluginTheme.SelectedButton :
                    style.Colors[(int)ImGuiCol.FrameBg]) &&
                    room.Figurines?.FirstOrDefault(f => f.Id == unit.Pawn) is { } pawn)
                    sessionTarget = FigurineTarget(pawn);
                if (i > 0) ImGui.PopStyleColor();
                if (i == 0)
                {
                    chipWidth = ImGui.GetItemRectSize().X + ImGui.GetStyle().ItemSpacing.X;
                    currentChip = text;
                }
            }
        }
        ImGui.EndChild();
    }

    private void DrawSessionActions(PlaySessionView room)
    {
        var battle = room.Encounter;
        if (combatSheet is { HitPoints: 0 } downed)
        {
            DrawDeathActions(downed, room.Id);
            return;
        }
        var target = sessionTarget;
        var targetName = target is { } selected ? SessionTargetName(room, selected) : null;
        var targetPawn = room.Figurines?.FirstOrDefault(f => FigurineTarget(f) == target);
        var canAct = CanEditBoard && room.CanAct && (battle == null || !battle.Acted && battle.Current.Player == session?.Character.Id);
        var path = $"api/v2/seasons/{playSessionSeason}/combat";
        bool CanReach(int range) => targetName != null && target?.Player != session?.Character.Id &&
            (range == 0 && battle == null || targetPawn != null && InRange(room, targetPawn.Index, range));

        var count = battle == null ? "Free play" : battle.Current.Player != session?.Character.Id ? "Waiting" :
            battle.Acted ? "0 actions" : "1 action";
        BeginContentCard("SessionActions", $"Actions · {count}");
        Wrapped(targetName == null ? "Select a pawn or choose an area skill." : $"Target: {targetName}");
        DrawSectionHeading("Attack");
        ImGui.BeginDisabled(!canAct || !CanReach(battle == null ? 0 : room.Attack?.Range ?? 1));
        var label = $"Attack · {(room.Attack?.Weapon ?? "Unarmed").Replace("##", "# #")}";
        if (UiPanels.TintedButton(label + "###SessionAttack", Vector2.Zero, PluginTheme.SelectedButton))
            Mutate("POST", path + "/attacks", new CombatAttack(target?.Player ?? Guid.Empty, CombatDestination(), room.Id, target?.Enemy, battle?.TurnId),
                activity: $"Attack {targetName}");
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && room.Attack is { } profile)
            UiTooltip.Show(AttackHint(profile) + (battle == null ? "" : $"\nRange {profile.Range}"));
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
            Wrapped(chosen.Pattern == null ? "Choose an area center." : "Aim from your pawn. Select a square in the direction of the attack.");
            if (areaCenter is { } center && center < room.Layout.CellCount)
            {
                var origin = chosen.Pattern == null ? center : CasterIndex(room);
                var targets = SessionGrid.Targets(room.Figurines ?? [], room.GridSize, origin, chosen, AttackPattern.Facing(origin, center, room.GridSize));
                var reachable = InRange(room, center, chosen.Range);
                Wrapped(!reachable ? "Out of range." : targets.Length == 0 ? "No targets." :
                    "Targets: " + string.Join(", ", targets.Select(f => SessionTargetName(room, FigurineTarget(f)))));
                ImGui.BeginDisabled(!reachable || !canAct || targets.Length == 0 || room.AbilityPoints < chosen.ApCost);
                if (ImGui.Button($"Confirm · {chosen.ApCost} AP"))
                {
                    Mutate("POST", path + "/skill-uses", new SkillUse(chosen.Id, room.SkillLibraryVersion!.Value,
                        null, CombatDestination(), room.Id, TurnId: battle?.TurnId, Center: center, Preview: targets.Select(f => f.Id).ToArray()),
                        activity: $"Use {chosen.Name} on {targets.Length} targets");
                    areaSkill = null;
                }
                ImGui.EndDisabled();
                ImGui.SameLine();
            }
            if (ImGui.Button("Cancel area")) areaSkill = null;
        }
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
        EndContentCard();
    }
}
