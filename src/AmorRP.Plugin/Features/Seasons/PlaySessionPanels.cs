using System.Numerics;
using System.Text.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private static readonly Vector4 SessionPlayerOutline = new(.37f, .62f, .86f, .58f);
    private static readonly Vector4 SessionEnemyOutline = new(.83f, .36f, .40f, .58f);
    private readonly record struct SessionTarget(Guid? Player, Guid? Enemy);
    private Guid? sessionPanelRoom, controlledEnemyId;
    private SessionTarget? sessionTarget;
    private bool sessionDrawerOpen, boardSettingsOpen;
    private float sessionDrawerProgress, boardSettingsProgress;
    private int enemyStatsVersion;
    private PlaySessionEnemyStats? enemyStats, savedEnemyStats;
    private PlaySessionDice enemyHitDice = new(1, 20, 0), enemyDamageDice = new(1, 6, 0);

    private void ResetSessionPanels()
    {
        sessionDrawerOpen = false;
        sessionDrawerProgress = 0;
        sessionNoteDrafts.Clear();
        sessionPanelRoom = null;
        ClearSessionSelection();
    }

    private void ClearSessionSelection()
    {
        controlledEnemyId = null;
        sessionTarget = null;
        boardSettingsOpen = false;
        boardSettingsProgress = 0;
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

    private static float SlideProgress(ref float position, bool open, float duration)
    {
        var step = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, .05f) / duration;
        position = Math.Clamp(position + (open ? step : -step), 0, 1);
        return position * position * (3 - 2 * position);
    }

    private void DrawSessionSideWindows(PlaySessionView room, bool host)
    {
        var mainPosition = ImGui.GetWindowPos();
        var mainSize = ImGui.GetWindowSize();
        var progress = SlideProgress(ref sessionDrawerProgress, sessionDrawerOpen, .20f);
        if (progress > 0)
        {
            DrawSessionSideWindow("Sessions###PlaySessionDrawerWindow", mainPosition, mainSize, progress,
                sessionDrawerOpen, Math.Min(mainSize.Y, ImGui.GetFrameHeightWithSpacing() * 21), () =>
                {
                    DrawSessionStart(stacked: true);
                    DrawSessionListings("Hosted", true);
                    DrawSessionListings("Joined", false);
                    DrawSessionInvites();
                });
        }
        if (!host || sessionDrawerOpen) return;
        var enemy = (room.Figurines ?? []).FirstOrDefault(figure => figure.Id == controlledEnemyId && figure.Enemy != null);
        if (enemy == null) { controlledEnemyId = null; return; }
        DrawSessionSideWindow("Enemy actions###PlaySessionEnemyWindow", mainPosition, mainSize, 1, true,
            Math.Min(mainSize.Y, ImGui.GetFrameHeightWithSpacing() * 22), () => DrawEnemyControls(room, enemy));
    }

    private static unsafe void DrawSessionSideWindow(string title, Vector2 mainPosition, Vector2 mainSize,
        float progress, bool interactive, float height, Action draw)
    {
        var viewport = ImGui.GetMainViewport();
        var workEnd = viewport.WorkPos + viewport.WorkSize;
        var font = ImGui.GetFontSize();
        var fullWidth = Math.Min(font * 19, viewport.WorkSize.X * .65f);
        var width = Math.Max(ImGui.GetStyle().WindowMinSize.X, fullWidth * progress);
        var right = mainPosition.X + mainSize.X;
        var outside = right + fullWidth <= workEnd.X;
        var x = Math.Clamp(outside ? right : right - width, viewport.WorkPos.X, Math.Max(viewport.WorkPos.X, workEnd.X - width));
        height = Math.Min(height, viewport.WorkSize.Y);
        var y = Math.Clamp(mainPosition.Y + ImGui.GetFrameHeight(), viewport.WorkPos.Y, Math.Max(viewport.WorkPos.Y, workEnd.Y - height));
        var mainFocused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        ImGui.SetNextWindowPos(new(x, y), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new(width, height), ImGuiCond.Always);
        var flags = ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing;
        if (!interactive) flags |= ImGuiWindowFlags.NoInputs;
        if (ImGui.Begin(title, flags))
        {
            // Keep an overlapping panel above its focused parent without taking board input away.
            if (!outside && mainFocused) ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());
            if (ImGui.BeginChild("SessionSideContent", new(Math.Max(1, fullWidth - ImGui.GetStyle().WindowPadding.X * 2), 0))) draw();
            ImGui.EndChild();
        }
        ImGui.End();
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
        else ImGui.TextDisabled("Select a target on the board or in the roster.");
        var canAct = CanEditBoard && room.CanAct;
        var canTarget = targetName != null && target?.Player != characterId;
        var combatPath = $"api/v2/seasons/{playSessionSeason}/combat";
        ImGui.BeginDisabled(!canAct || !canTarget);
        if (ImGui.Selectable($"Attack · {(room.Attack?.Weapon ?? "Unarmed").Replace("##", "# #")}###SessionAttack"))
            Mutate("POST", combatPath + "/attacks", new CombatAttack(target?.Player ?? Guid.Empty, CombatDestination(), room.Id, target?.Enemy),
                activity: $"Attack {targetName}");
        ImGui.EndDisabled();
        foreach (var skill in room.Skills ?? [])
        {
            var self = skill.Target == "self";
            ImGui.BeginDisabled(!canAct || room.SkillLibraryVersion == null || !self && !canTarget);
            if (ImGui.Selectable(skill.Name.Replace("##", "# #") + "###SessionSkill" + skill.Id))
                Mutate("POST", combatPath + "/skill-uses", new SkillUse(skill.Id, room.SkillLibraryVersion!.Value,
                    self ? null : target?.Player, CombatDestination(), room.Id, self ? null : target?.Enemy),
                    activity: $"Use {skill.Name} on {(self ? "yourself" : targetName)}");
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && skill.Description.Length > 0) ImGui.SetTooltip(skill.Description);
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
            DrawHealthBar(stats.HitPoints, stats.MaxHitPoints);
            ImGui.TextUnformatted($"Movement {stats.Movement} · AC {stats.ArmorClass}");
            DrawSessionTargetButton(new(null, figure.Id));
            if (host)
            {
                ImGui.SameLine();
                if (ImGui.Button("Control")) OpenEnemyControls(figure);
            }
            EndContentCard(SessionEnemyOutline);
            ImGui.PopID();
        }
    }

    private void OpenEnemyControls(PlaySessionFigurine figure)
    {
        controlledEnemyId = figure.Id;
        sessionDrawerOpen = false;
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
        DrawSectionHeading(name);
        if (ImGui.Button("Close")) controlledEnemyId = null;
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
        if (ImGui.BeginTable("Dice", 3, ImGuiTableFlags.SizingStretchSame))
        {
            ImGui.TableNextColumn(); ImGui.SetNextItemWidth(-1); ImGui.InputInt("##Count", ref count, 0); ImGui.TextDisabled("Dice");
            ImGui.TableNextColumn(); ImGui.SetNextItemWidth(-1); ImGui.InputInt("##Sides", ref sides, 0); ImGui.TextDisabled("Sides");
            ImGui.TableNextColumn(); ImGui.SetNextItemWidth(-1); ImGui.InputInt("##Bonus", ref bonus, 0); ImGui.TextDisabled("Bonus");
            ImGui.EndTable();
        }
        ImGui.PopID();
        return new(count, sides, bonus);
    }
}
