using System.Numerics;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private static readonly Vector4 SessionPlayerOutline = new(.37f, .62f, .86f, .58f);
    private static readonly Vector4 SessionEnemyOutline = new(.83f, .36f, .40f, .58f);
    private readonly record struct SessionTarget(Guid? Player, Guid? Enemy);
    private Guid? sessionPanelRoom, controlledEnemyId;
    private SessionTarget? sessionTarget;
    private readonly SideDrawer sessionDrawer = new();
    private PanelSlide boardSettingsSlide;
    private PlaySessionDice enemyHitDice = new(1, 20, 0), enemyDamageDice = new(1, 6, 0);

    private void ResetSessionPanels()
    {
        sessionDrawer.Reset();
        sessionNoteDrafts.Clear();
        sessionPanelRoom = null;
        ClearSessionSelection();
    }

    private void ClearSessionSelection()
    {
        areaSkill = null;
        areaCenter = null;
        controlledEnemyId = null;
        sessionTarget = null;
        boardSettingsSlide = default;
        boardMode = 0; stroke.Clear(); undoStroke = null;
        enemySlide = default;
    }

    private void PrepareSessionPanels(PlaySessionView room)
    {
        if (sessionPanelRoom != room.Id)
        {
            ClearSessionSelection();
            sessionPanelRoom = room.Id;
        }
        if (sessionTarget is { } target && SessionTargetName(room, target) == null) sessionTarget = null;
    }

    private static SessionTarget FigurineTarget(PlaySessionFigurine figure) =>
        figure.OwnerId is { } playerId ? new(playerId, null) : new(null, figure.Id);

    private static string? SessionTargetName(PlaySessionView room, SessionTarget target) => target.Player is { } playerId
        ? room.Players.FirstOrDefault(player => player.Id == playerId && !player.Invited)?.Name
        : (room.Figurines ?? []).FirstOrDefault(figure => figure.Id == target.Enemy)?.Enemy?.Name;

    private void DrawSessionTargetButton(SessionTarget target)
    {
        var selected = sessionTarget == target;
        if (ImGui.Button(selected ? "Targeted###UnitTarget" : "Target###UnitTarget"))
            sessionTarget = selected ? null : target;
    }

    private void DrawSessionMoodles(PlaySessionView room, Guid id)
    {
        if (room.Moodles?.GetValueOrDefault(id) is not { Length: > 0 } icons) return;
        var size = ImGui.GetFrameHeight();
        var columns = Math.Max(1, (int)(ImGui.GetContentRegionAvail().X / (size + ImGui.GetStyle().ItemSpacing.X)));
        var drawn = 0;
        foreach (var status in icons)
        {
            var effect = status.Effect;
            if (status.ExpiresAt <= DateTimeOffset.UtcNow) continue;
            if (drawn++ % columns != 0) ImGui.SameLine();
            if (ValidMoodle(effect, out var texture) && texture != null && texture.TryGetWrap(out var wrap, out _))
                ImGui.Image(wrap.Handle, new(size, size * 4 / 3));
            else ImGui.TextColored(InventoryGold, effect.Debuff ? "−" : "+");
            if (!ImGui.IsItemHovered()) continue;
            using (UiTooltip.Begin())
            {
                ImGui.TextColored(InventoryGold, effect.Name);
                Wrapped(effect.Description);
                if (status.Turns is { } turns) ImGui.TextDisabled($"{turns} turn(s) remaining");
                else if (status.ExpiresAt is { } until)
                {
                    var seconds = Math.Max(0, (int)Math.Ceiling((until - DateTimeOffset.UtcNow).TotalSeconds));
                    ImGui.TextDisabled($"{seconds / 60}:{seconds % 60:00} remaining");
                }
            }
        }
    }

    private void DrawSessionEnemies(PlaySessionView room)
    {
        DrawSectionHeading("Enemies");
        var enemies = (room.Figurines ?? []).Where(figure => figure.Enemy != null).OrderBy(figure => figure.Label).ToArray();
        if (enemies.Length == 0) ImGui.TextDisabled("No enemies on the board.");
        foreach (var figure in enemies)
        {
            var stats = figure.Enemy!;
            ImGui.PushID(figure.Id.ToString());
            BeginContentCard("SessionEnemy", stats.Name == figure.Label ? stats.Name : $"{stats.Name} · {figure.Label}");
            var pools = (figure.Effects ?? []).Where(effect => effect.ArmorPoints > 0 && effect.ExpiresAt > DateTimeOffset.UtcNow).ToArray();
            var protection = pools.Length == 0 ? null : new ArmorProtection(0, 0,
                pools.Sum(pool => pool.ArmorPoints!.Value), pools.Sum(pool => pool.Definition.Amount));
            DrawSessionUnitVitals(new(stats.HitPoints, stats.MaxHitPoints, stats.Movement, Protection: protection), stats.ArmorClass);
            DrawSessionMoodles(room, figure.Id);
            DrawSessionTargetButton(new(null, figure.Id));
            EndContentCard(SessionEnemyOutline);
            ImGui.PopID();
        }
    }

    private void OpenEnemyControls(PlaySessionFigurine figure)
    {
        controlledEnemyId = figure.Id;
        enemySlide.Open = false;
        enemyHitDice = figure.Design?.Hit ?? new(1, 20, 0);
        enemyDamageDice = figure.Design?.Damage ?? new(1, 6, 0);
        areaCenter = null;
        areaSkill = null;
    }

    private void DrawEnemyControls(PlaySessionView room, PlaySessionFigurine figure)
    {
        ImGui.PushID(figure.Id.ToString());
        var name = figure.Enemy!.Name;
        DrawSectionHeading($"{figure.Label} · {name}");
        var stats = figure.Enemy!;
        DrawSessionUnitVitals(new(stats.HitPoints, stats.MaxHitPoints, stats.Movement), stats.ArmorClass);
        DrawSectionHeading("Enemy actions · " + (room.Encounter!.Acted ? "0 actions" : "1 action"));
        var target = sessionTarget;
        var targetName = target is { } selected ? SessionTargetName(room, selected) : null;
        Wrapped(targetName == null ? "Select a target on the board or in the roster." : $"Target: {targetName}");
        static string Dice(PlaySessionDice d) => $"{d.Count}d{d.Sides}{d.Bonus:+0;-0;''}";
        Wrapped($"Hit {Dice(enemyHitDice)} · Damage {Dice(enemyDamageDice)}");
        var blocked = room.Encounter is { } battle && (battle.Acted || battle.Current.Pawn != figure.Id);
        var pawn = (room.Figurines ?? []).FirstOrDefault(f => target != null && FigurineTarget(f) == target);
        ImGui.BeginDisabled(blocked || !CanEditBoard || stats.HitPoints == 0);
        ImGui.BeginDisabled(targetName == null || target?.Enemy == figure.Id || !enemyHitDice.IsValid || !enemyDamageDice.IsValid);
        if (ActionButton("Roll attack"))
            ChangePlaySession(new("enemy_attack", room.Id, EnemyAttack: new(figure.Id, enemyHitDice, enemyDamageDice,
                target?.Player, target?.Enemy), TurnId: room.Encounter?.TurnId), $"Roll {name}’s attack");
        ImGui.EndDisabled();

        void Cast(CombatSkill skill, int? aim = null, Guid[]? preview = null)
        {
            var single = skill.Target != "self" && aim == null;
            ChangePlaySession(new("enemy_attack", room.Id, EnemyAttack: new(figure.Id, enemyHitDice, enemyDamageDice,
                single ? target?.Player : null, single ? target?.Enemy : null, Center: aim, Preview: preview,
                SkillId: skill.Id, LibraryVersion: room.SkillLibraryVersion), TurnId: room.Encounter?.TurnId), $"Use {skill.Name}");
            areaSkill = null;
        }
        foreach (var group in (room.EnemySkills ?? []).GroupBy(s => s.Kind))
        {
            DrawSectionHeading(group.Key == "spell" ? "Spells" : "Skills");
            foreach (var skill in group)
            {
                var area = skill.Pattern != null || skill.Radius > 0;
                var self = skill.Target == "self";
                var label = self ? "Self" : skill.Range == 0 ? "Unlimited" : $"Range {skill.Range}";
                ImGui.BeginDisabled(!self && !area && (pawn == null || pawn.Id == figure.Id || !InRange(room, pawn.Index, skill.Range)));
                if (ImGui.Button($"{SkillLabel(skill)} · {label}###EnemySkill{skill.Id}"))
                {
                    if (!area) Cast(skill);
                    else
                    {
                        areaTurn = room.Encounter?.TurnId;
                        areaCenter = null;
                        areaSkill = skill.Id;
                    }
                }
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && skill.Description.Length > 0)
                {
                    using (UiTooltip.Begin()) Wrapped(skill.Description);
                }
            }
        }
        if (AreaSkill(room) is { } chosen)
        {
            Wrapped(chosen.Pattern == null || chosen.AnchorAtTarget ? "Choose an area center." : "Aim from the enemy pawn.");
            if (areaCenter is { } center && center < room.Layout.CellCount)
            {
                var targets = SessionGrid.AimedTargets(room.Figurines ?? [], room.GridSize, figure.Index, center, chosen, true)
                    .Where(f => f.OwnerId == null || room.Players.Any(p => p.Id == f.OwnerId && p.Vitals?.HitPoints > 0)).ToArray();
                var reachable = InRange(room, center, chosen.Range);
                Wrapped(!reachable ? "Out of range." : targets.Length == 0 ? "No targets." :
                    "Targets: " + string.Join(", ", targets.Select(f => SessionTargetName(room, FigurineTarget(f)))));
                ImGui.BeginDisabled(!reachable || targets.Length == 0);
                if (ImGui.Button("Confirm area")) Cast(chosen, center, targets.Select(f => f.Id).ToArray());
                ImGui.EndDisabled();
                ImGui.SameLine();
            }
            if (ImGui.Button("Cancel area")) areaSkill = null;
        }
        ImGui.EndDisabled();
        ImGui.PopID();
    }

    private static PlaySessionDice DrawEnemyDice(string label, PlaySessionDice dice)
    {
        ImGui.PushID(label);
        ImGui.TextUnformatted(label);
        var (count, sides, bonus) = dice;
        if (BeginFormColumns("Dice", 10, 1, 1, 1))
        {
            ImGui.TableNextColumn();
            FieldLabel("Dice");
            ImGui.InputInt("##Count", ref count, 0);
            ImGui.TableNextColumn();
            FieldLabel("Sides");
            ImGui.InputInt("##Sides", ref sides, 0);
            ImGui.TableNextColumn();
            FieldLabel("Bonus");
            ImGui.InputInt("##Bonus", ref bonus, 0);
            ImGui.EndTable();
        }
        ImGui.PopID();
        return new(count, sides, bonus);
    }
}
