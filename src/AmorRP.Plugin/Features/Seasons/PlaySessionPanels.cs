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
    private bool sessionInvitesOpen;
    private int enemyStatsVersion;
    private PlaySessionEnemyStats? enemyStats, savedEnemyStats;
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
        controlledEnemyId = null;
        sessionTarget = null;
        boardSettingsSlide = default;
        sessionInvitesOpen = false;
        enemyStats = savedEnemyStats = null;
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

    private void DrawSessionEnemyWindow(PlaySessionView room, bool host)
    {
        if (sessionDrawer.Open) controlledEnemyId = null;
        if (!host || controlledEnemyId == null) return;
        var enemy = (room.Figurines ?? []).FirstOrDefault(figure => figure.Id == controlledEnemyId && figure.Enemy != null);
        if (enemy == null) { controlledEnemyId = null; return; }
        var viewport = ImGui.GetMainViewport();
        var mainPosition = ImGui.GetWindowPos();
        var mainSize = ImGui.GetWindowSize();
        var width = Math.Min(ImGui.GetFontSize() * 19, viewport.WorkSize.X * .65f);
        var height = Math.Min(mainSize.Y, ImGui.GetFrameHeightWithSpacing() * 22);
        var right = mainPosition.X + mainSize.X;
        var outside = right + width <= viewport.WorkPos.X + viewport.WorkSize.X;
        var position = new Vector2(outside ? right : right - width, mainPosition.Y + ImGui.GetFrameHeight());
        SideDrawer.DrawFloating("PlaySessionEnemyWindow", position, new(width, height), width, true,
            () => DrawEnemyControls(room, enemy));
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

    private void DrawSessionActions(PlaySessionView room)
    {
        DrawSectionHeading("Actions");
        var characterId = session?.Character.Id;
        var target = sessionTarget;
        var targetName = target is { } selected ? SessionTargetName(room, selected) : null;
        if (targetName != null) Wrapped($"Target: {targetName}");
        else ImGui.TextDisabled("Select a target.");
        var canAct = CanEditBoard && room.CanAct;
        var canTarget = targetName != null && target?.Player != characterId;
        var combatPath = $"api/v2/seasons/{playSessionSeason}/combat";
        var label = $"Attack · {(room.Attack?.Weapon ?? "Unarmed").Replace("##", "# #")}";
        UiPanels.ContinueLine(ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2);
        ImGui.BeginDisabled(!canAct || !canTarget);
        if (UiPanels.TintedButton(label + "###SessionAttack", Vector2.Zero, PluginTheme.SelectedButton))
            Mutate("POST", combatPath + "/attacks", new CombatAttack(target?.Player ?? Guid.Empty, CombatDestination(), room.Id, target?.Enemy),
                activity: $"Attack {targetName}");
        ImGui.EndDisabled();
        foreach (var skill in room.Skills ?? [])
        {
            var self = skill.Target == "self";
            var enoughAp = room.AbilityPoints >= skill.ApCost;
            ImGui.BeginDisabled(!canAct || room.SkillLibraryVersion == null || !enoughAp || !self && !canTarget);
            if (ImGui.Selectable($"{SkillLabel(skill)} · {skill.ApCost} AP###SessionSkill{skill.Id}"))
                Mutate("POST", combatPath + "/skill-uses", new SkillUse(skill.Id, room.SkillLibraryVersion!.Value,
                    self ? null : target?.Player, CombatDestination(), room.Id, self ? null : target?.Enemy),
                    activity: $"Use {skill.Name} on {(self ? "yourself" : targetName)}");
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                if (!enoughAp) ImGui.SetTooltip($"Requires {skill.ApCost} AP. You have {room.AbilityPoints} AP.");
                else if (skill.Description.Length > 0) ImGui.SetTooltip(skill.Description);
            }
        }
    }

    private void DrawSessionEnemies(PlaySessionView room, bool host)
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
            if (host)
            {
                UiPanels.ContinueLine(ImGui.CalcTextSize("Control").X + ImGui.GetStyle().FramePadding.X * 2);
                if (ImGui.Button("Control")) OpenEnemyControls(figure);
            }
            EndContentCard(SessionEnemyOutline);
            ImGui.PopID();
        }
    }

    private void OpenEnemyControls(PlaySessionFigurine figure)
    {
        controlledEnemyId = figure.Id;
        sessionDrawer.Open = false;
        LoadEnemyStats(figure);
        enemyHitDice = new(1, 20, 0);
        enemyDamageDice = new(1, 6, 0);
    }

    private void LoadEnemyStats(PlaySessionFigurine figure)
    {
        enemyStats = savedEnemyStats = figure.Enemy;
        enemyStatsVersion = figure.Version;
    }

    private void DrawEnemyControls(PlaySessionView room, PlaySessionFigurine figure)
    {
        ImGui.PushID(figure.Id.ToString());
        var name = figure.Enemy!.Name;
        if (UiPanels.HeadingButton(name, "Close", "Close")) controlledEnemyId = null;
        var target = sessionTarget;
        var targetName = target is { } selected ? SessionTargetName(room, selected) : null;
        Wrapped(targetName == null ? "Select a target on the board or in the roster." : $"Target: {targetName}");
        enemyHitDice = DrawEnemyDice("To hit", enemyHitDice);
        enemyDamageDice = DrawEnemyDice("Damage on hit", enemyDamageDice);
        ImGui.BeginDisabled(!CanEditBoard || figure.Enemy.HitPoints == 0 || targetName == null || target?.Enemy == figure.Id
            || !enemyHitDice.IsValid || !enemyDamageDice.IsValid);
        if (ActionButton("Roll attack"))
            ChangePlaySession(new("enemy_attack", room.Id, EnemyAttack: new(figure.Id, enemyHitDice, enemyDamageDice, target?.Player, target?.Enemy)),
                $"Roll {name}’s attack");
        ImGui.EndDisabled();
        ImGui.Separator();
        DrawSectionHeading("Enemy stats");
        if (enemyStats == null || enemyStatsVersion != figure.Version && enemyStats == savedEnemyStats) LoadEnemyStats(figure);
        var draft = enemyStats!;
        var (enemyName, hp, maxHp, movement, ac) = draft;
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##EnemyName", "Enemy name", ref enemyName, PlaySessionEdit.MaximumEnemyName * 4 + 1);
        ImGui.InputInt("HP", ref hp);
        ImGui.InputInt("Maximum HP", ref maxHp);
        ImGui.InputInt("Movement", ref movement);
        ImGui.InputInt("AC", ref ac);
        enemyStats = new(enemyName, hp, maxHp, movement, ac);
        if (enemyStatsVersion != figure.Version && ImGui.Button("Reload stats")) LoadEnemyStats(figure);
        ImGui.BeginDisabled(!CanEditBoard || enemyStatsVersion != figure.Version || enemyStats == savedEnemyStats
            || PlainText.Error(enemyName, PlaySessionEdit.MaximumEnemyName) != null || hp < 0 || hp > maxHp
            || maxHp is < 1 or > PlaySessionEdit.MaximumEnemyHitPoints || movement is < 0 or > PlaySessionEdit.MaximumEnemyMovement
            || ac is < 0 or > PlaySessionEdit.MaximumEnemyArmorClass);
        if (ActionButton("Save enemy stats"))
        {
            ChangePlaySession(new("enemy_stats", room.Id, Figurine: new(Id: figure.Id, Version: enemyStatsVersion, Stats: enemyStats)), "Save enemy stats");
            savedEnemyStats = enemyStats;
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
