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
        bossCenter = areaCenter = null;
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
        bossPattern = figure.Design?.Pattern;
        bossRotation = 0;
        bossCenter = null;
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
        if (bossPattern != null)
        {
            Wrapped("Choose an anchor on the board. Red cells affect players.");
            if (ImGui.Button("Rotate 90 degrees")) bossRotation = (bossRotation + 1) % 4;
            var victims = bossCenter is { } cell && cell < room.Layout.CellCount
                ? AttackPattern.Players(room.Figurines ?? [], room.GridSize, cell, bossPattern, bossRotation)
                    .Where(f => room.Players.Any(p => p.Id == f.OwnerId && p.Vitals?.HitPoints > 0)).ToArray() : [];
            Wrapped("Targets: " + string.Join(", ", victims.Select(p => SessionTargetName(room, FigurineTarget(p)))));
            ImGui.BeginDisabled(blocked || !CanEditBoard || figure.Enemy.HitPoints == 0 || victims.Length == 0 ||
                !enemyHitDice.IsValid || !enemyDamageDice.IsValid);
            if (ActionButton("Confirm area attack"))
                ChangePlaySession(new("enemy_attack", room.Id, EnemyAttack: new(figure.Id, enemyHitDice, enemyDamageDice,
                    Pattern: bossPattern, Center: bossCenter, Rotation: bossRotation, Preview: victims.Select(p => p.Id).ToArray()),
                    TurnId: room.Encounter?.TurnId), "Roll enemy area attack");
            ImGui.EndDisabled();
        }
        else
        {
            ImGui.BeginDisabled(blocked || !CanEditBoard || figure.Enemy.HitPoints == 0 || targetName == null || target?.Enemy == figure.Id
                || !enemyHitDice.IsValid || !enemyDamageDice.IsValid);
            if (ActionButton("Roll attack"))
                ChangePlaySession(new("enemy_attack", room.Id, EnemyAttack: new(figure.Id, enemyHitDice, enemyDamageDice, target?.Player, target?.Enemy), TurnId: room.Encounter?.TurnId),
                    $"Roll {name}’s attack");
            ImGui.EndDisabled();
        }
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
