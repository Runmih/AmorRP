using AmorRP.Plugin.Features.Skills;
using System.Globalization;
using System.Numerics;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private const string AttackAction = "Attack";
    private static readonly (string Id, string Label, FontAwesomeIcon Icon)[] CombatButtons =
    [
        (AttackAction, "Attack", FontAwesomeIcon.Khanda),
        ("STR", "Strength", FontAwesomeIcon.FistRaised),
        ("DEX", "Dexterity", FontAwesomeIcon.ShoePrints),
        ("CON", "Constitution", FontAwesomeIcon.Heartbeat),
        ("INT", "Intelligence", FontAwesomeIcon.Brain),
        ("WIS", "Wisdom", FontAwesomeIcon.BookOpen),
        ("CHA", "Charisma", FontAwesomeIcon.Comments)
    ];
    private static readonly string[] DefaultCombatButtonOrder = CombatButtons.Select(button => button.Id).ToArray();

    private readonly BackgroundRefresh<Member?> actionsTargetRefresh = new(TimeSpan.FromMinutes(1));
    private CharacterTarget? actionsTarget;
    private Member? actionsTargetMember;
    private DateTimeOffset actionsTargetLookupAt;

    private void ResetActionsTarget()
    {
        actionsTargetRefresh.Reset();
        actionsTarget = null;
        actionsTargetMember = null;
    }

    private CharacterTarget? ReadActionsTarget()
    {
        if (targets.Target is not IPlayerCharacter target || target.HomeWorld.RowId == 0) return null;
        var name = target.Name.TextValue;
        var world = target.HomeWorld.RowId;
        return name.Length == 0 || (name == player.CharacterName && world == player.HomeWorld.RowId)
            ? null : new CharacterTarget(name, world);
    }

    private Member? ResolveActionsTarget(CharacterTarget? target)
    {
        var now = DateTimeOffset.UtcNow;
        if (target != actionsTarget)
        {
            ResetActionsTarget();
            actionsTarget = target;
            actionsTargetLookupAt = now.AddMilliseconds(250);
        }
        if (target == null || session is not { } actor || community is not { } season || origin is not { } uri)
            return null;

        var world = target.HomeWorldId.ToString(CultureInfo.InvariantCulture);
        var known = members.FirstOrDefault(member => member.Status == "active"
            && member.Character.DisplayName == target.Name && member.Character.HomeWorldId == world);
        if (known != null) return known;

        if (actionsTargetRefresh.TryCollect(now, dataGeneration, out var resolved)) actionsTargetMember = resolved;
        if (now >= actionsTargetLookupAt)
            actionsTargetRefresh.Start(now, dataGeneration, requests.Token,
                ct => FindSeasonCharacterAsync(uri, actor.AccessToken, season.Id, target, ct));
        return actionsTargetRefresh.Error == null ? actionsTargetMember : null;
    }

    public CombatSheet[] ActionsHudRows() =>
        session is { } actor && actor.AccessExpiresAt > DateTimeOffset.UtcNow && serviceCompatible
        && community != null && combatSheet is { } sheet ? [sheet] : [];

    private string[] OrderedCombatButtons(CombatSheet? sheet)
    {
        var available = DefaultCombatButtonOrder.Concat((sheet?.Skills ?? []).Select(skill => skill.Id.ToString("N"))).ToArray();
        return InterfaceSettings.ActionsGrid.ButtonOrder.Concat(available).Where(available.Contains).Distinct()
            .OrderByDescending(IsAbilityCheck).ToArray();
    }

    private static bool IsAbilityCheck(string id) => AmorRP.Core.Combat.CombatRules.Abilities.Contains(id);
    private int CombatGridColumns => Math.Clamp(InterfaceSettings.ActionsGrid.Columns, 1, CombatButtons.Length);
    private bool CombatButtonVisible(string id) => !InterfaceSettings.ActionsGrid.HiddenButtons.Contains(id);

    public int ActionsHudFrameRows(CombatSheet[] sheets)
    {
        if (sheets.Length == 0) return 2;
        if (sheets[0].HitPoints == 0) return 6;
        var shown = OrderedCombatButtons(sheets[0]).Where(CombatButtonVisible).ToArray();
        var checks = shown.Count(IsAbilityCheck);
        var combat = shown.Length - checks;
        int GroupRows(int count) => count == 0 ? 0 : 1 + (count + CombatGridColumns - 1) / CombatGridColumns;
        var groups = GroupRows(checks) + GroupRows(combat);
        return Math.Max(1, groups) + (checks > 0 && combat > 0 ? 1 : 0) + (combatFeedback.Length > 0 ? 3 : 0);
    }

    public void DrawActionsHud(CombatSheet[] sheets)
    {
        if (InterfaceSettings.ActionsHud.ShowHeader) DrawSectionHeading("Actions");
        if (sheets.Length == 0)
        {
            if (session == null) ImGui.TextWrapped("Sign in to use combat actions.");
            else if (community == null) ImGui.TextWrapped("Combat actions require a season.");
            else DrawRefreshState(combatRefresh, "Combat actions");
            return;
        }
        if (sheets[0].HitPoints == 0) { DrawDeathActions(sheets[0]); return; }
        var shown = OrderedCombatButtons(sheets[0]).Where(CombatButtonVisible).ToArray();
        if (shown.Length == 0) ImGui.TextWrapped("Choose buttons in Settings → Interface → Actions.");
        else
        {
            var checks = shown.Where(IsAbilityCheck).ToArray();
            var combat = shown.Where(id => !IsAbilityCheck(id)).ToArray();
            if (checks.Length > 0)
            {
                ImGui.TextDisabled("Ability checks");
                DrawCombatGrid(sheets[0], checks);
            }
            if (combat.Length > 0)
            {
                if (checks.Length > 0) ImGui.Separator();
                ImGui.TextDisabled("Attacks and spells");
                DrawCombatGrid(sheets[0], combat);
            }
        }
        if (combatFeedback.Length > 0) Wrapped(combatFeedback);
    }

    private void DrawCombatGrid(CombatSheet sheet, string[] shown)
    {
        var columns = Math.Min(CombatGridColumns, shown.Length);
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var width = Math.Max(1, (ImGui.GetContentRegionAvail().X - (columns - 1) * gap) / columns);
        var size = new Vector2(width, ImGui.GetFrameHeight());
        for (var i = 0; i < shown.Length; i++)
        {
            if (i % columns != 0) ImGui.SameLine();
            var id = shown[i];
            if (id == AttackAction)
            {
                DrawAttackButton(sheet, size);
                continue;
            }
            if (Guid.TryParseExact(id, "N", out var skillId))
            {
                var skill = sheet.Skills?.FirstOrDefault(action => action.Id == skillId);
                if (skill != null) DrawSkillButton(sheet, skill, size);
                continue;
            }
            var button = CombatButtons.First(button => button.Id == id);
            ImGui.BeginDisabled(WriteBlocked || SeasonGameplayUnavailable);
            if (CombatIcon(button.Icon, button.Label + " check", id, size))
                Mutate("POST", CombatPath + "/checks", new CombatCheck(id, CombatDestination(), playSession.Current?.Encounter?.TurnId));
            ImGui.EndDisabled();
        }
    }

    private void DrawSkillButton(CombatSheet sheet, CombatSkill skill, Vector2 size)
    {
        var needsTarget = skill.Target == "selected";
        var sufficientAp = sheet.AbilityPoints >= skill.ApCost;
        var allowed = sufficientAp && sheet.CanAttack && sheet.HitPoints > 0 && !WriteBlocked && !SeasonGameplayUnavailable;
        var target = allowed && needsTarget ? ResolveActionsTarget(ReadActionsTarget()) : null;
        ImGui.BeginDisabled(!allowed || (needsTarget && target == null));
        var hint = !sufficientAp ? "\nNot enough AP." : needsTarget && target == null && allowed ? "\nSelect an active season player." : "";
        if (CombatIcon(SkillIcons.Resolve(skill.Icon), skill.Name + $" · {skill.ApCost} AP" + hint, skill.Id.ToString("N"), size))
            Mutate("POST", CombatPath + "/skill-uses", new SkillUse(skill.Id, sheet.SkillLibraryVersion, target?.Character.Id, CombatDestination()),
                activity: $"Use {skill.Name} on {target?.Character.DisplayName ?? session?.Character.DisplayName ?? "yourself"}");
        ImGui.EndDisabled();
    }

    private void DrawAttackButton(CombatSheet sheet, Vector2 size)
    {
        var reason = !sheet.CanAttack ? "Attack permission is disabled."
            : sheet.HitPoints == 0 ? "You are downed."
            : SeasonGameplayUnavailable ? "Attacks require an active season."
            : WriteBlocked ? "Combat is temporarily unavailable."
            : null;
        Member? member = null;
        if (reason == null)
        {
            var target = ReadActionsTarget();
            member = ResolveActionsTarget(target);
            if (member == null)
                reason = target == null ? "Select another player in game to attack."
                    : actionsTargetRefresh.Error != null ? "Could not verify the selected player."
                    : actionsTargetRefresh.HasLoaded ? "The selected player is not an active season member."
                    : "Checking the selected player…";
        }
        ImGui.BeginDisabled(reason != null);
        var icon = sheet.Weapon == null ? FontAwesomeIcon.FistRaised : FontAwesomeIcon.Khanda;
        var tooltip = reason ?? $"Attack {member!.Character.DisplayName}";
        if (reason == null && sheet.Attack is { } attack)
            tooltip += $"\n{attack.Weapon} · {Signed(attack.Accuracy)} accuracy · {AttackDamageLabel(attack)} damage";
        if (CombatIcon(icon, tooltip, AttackAction, size) && member != null)
            Mutate("POST", CombatPath + "/attacks", new CombatAttack(member.Character.Id, CombatDestination()),
                activity: $"Attack {member.Character.DisplayName}");
        ImGui.EndDisabled();
    }

    private string CombatDestination()
    {
        var channel = DestinationIndex(InterfaceSettings.ActionsGrid.ChatChannel);
        return channel >= 0 && ChatDestination.Available(player, party, channel) ? DestinationId(channel) : "";
    }

    private static bool CombatIcon(FontAwesomeIcon icon, string tooltip, string id, Vector2 size)
    {
        ImGui.PushFont(UiBuilder.IconFont);
        var clicked = ImGui.Button(icon.ToIconString() + "###" + id, size);
        ImGui.PopFont();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(tooltip);
        return clicked;
    }

    private void DrawActionsGridSettings(bool onboarding = false)
    {
        var grid = InterfaceSettings.ActionsGrid;
        ImGui.PushID("ActionsGrid");
        var destination = DestinationIndex(grid.ChatChannel);
        if (ImGui.BeginCombo("Post rolls to", destination < 0 ? "Activity Log only" : ChatCommand.Destinations[destination]))
        {
            if (ImGui.Selectable("Activity Log only", destination < 0)) { grid.ChatChannel = ""; SaveInterfaceSettings(); }
            for (var i = 0; i < ChatCommand.Destinations.Length; i++)
                if (ImGui.Selectable(ChatCommand.Destinations[i], destination == i)) { grid.ChatChannel = DestinationId(i); SaveInterfaceSettings(); }
            ImGui.EndCombo();
        }
        if (onboarding) ImGui.TextDisabled("You can change this later in Settings.");
        if (destination >= 0 && player.IsLoaded && !ChatDestination.Available(player, party, destination))
            ImGui.TextDisabled("This channel is unavailable. Rolls will stay in the Activity Log.");

        var columns = CombatGridColumns;
        if (ImGui.SliderInt("Buttons per row", ref columns, 1, CombatButtons.Length)) grid.Columns = columns;
        if (ImGui.IsItemDeactivatedAfterEdit()) SaveInterfaceSettings();

        var order = OrderedCombatButtons(combatSheet);
        for (var i = 0; i < order.Length; i++)
        {
            var id = order[i];
            var check = IsAbilityCheck(id);
            if (i == 0 || IsAbilityCheck(order[i - 1]) != check)
                DrawSectionHeading(check ? "Ability checks" : "Attacks and spells");
            var label = Guid.TryParseExact(id, "N", out var skillId)
                ? combatSheet?.Skills?.FirstOrDefault(skill => skill.Id == skillId)?.Name ?? id
                : CombatButtons.First(button => button.Id == id).Label;
            ImGui.PushID(id);
            ImGui.BeginDisabled(i == 0 || IsAbilityCheck(order[i - 1]) != check);
            var moveUp = ImGui.ArrowButton("Up", ImGuiDir.Up);
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(i == order.Length - 1 || IsAbilityCheck(order[i + 1]) != check);
            var moveDown = ImGui.ArrowButton("Down", ImGuiDir.Down);
            ImGui.EndDisabled();
            ImGui.SameLine();
            var show = CombatButtonVisible(id);
            if (ImGui.Checkbox(label.Replace("##", "# #"), ref show))
            {
                grid.HiddenButtons = show ? grid.HiddenButtons.Where(hidden => hidden != id).ToArray() : [.. grid.HiddenButtons, id];
                SaveInterfaceSettings();
            }
            ImGui.PopID();
            if (!moveUp && !moveDown) continue;
            var other = i + (moveUp ? -1 : 1);
            (order[i], order[other]) = (order[other], order[i]);
            grid.ButtonOrder = order;
            SaveInterfaceSettings();
            break;
        }

        if (ImGui.Button("Reset button layout"))
        {
            grid.ButtonOrder = [];
            grid.HiddenButtons = [];
            grid.Columns = ActionsGridSettings.DefaultColumns;
            SaveInterfaceSettings();
        }
        ImGui.PopID();
    }
}
