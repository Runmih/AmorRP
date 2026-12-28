using AmorRP.Plugin.Services.Ui;
using System.Numerics;
using AmorRP.Plugin.Features.Shell;
using System.Text.Json;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Combat;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<CombatSheet> combatRefresh = new(TimeSpan.FromSeconds(3));
    private readonly BackgroundRefresh<CombatPolicy> combatPolicyRefresh = new(TimeSpan.FromSeconds(30));
    private CombatSheet? combatSheet;
    private CombatPolicy? combatPolicy, combatDraft;
    private readonly int[] allocation = new int[6];
    private string combatFeedback = "";
    private int staffHp = CombatRules.StartingHitPoints;
    public Action<bool>? SetHealthHudVisible { get; set; }
    public Action<bool>? SetActionsHudVisible { get; set; }

    private string CombatPath => $"api/v2/seasons/{community!.Id}/combat";

    private void ResetCombat()
    {
        combatRefresh.Reset();
        combatPolicyRefresh.Reset();
        ResetSkillLibrary();
        resetPotionRefresh.Reset();
        combatSheet = null;
        combatPolicy = combatDraft = null;
        resetPotion = null;
        Array.Clear(allocation);
        ResetActionsTarget();
        combatFeedback = "";
    }

    private void TickCombat()
    {
        var now = DateTimeOffset.UtcNow;
        if (combatRefresh.TryCollect(now, dataGeneration, out var sheet))
        {
            if (combatSheet != null && !sheet.Scores.SequenceEqual(combatSheet.Scores)) Array.Clear(allocation);
            combatSheet = sheet;
        }
        if (origin is not { } uri || session is not { } actor || community == null || actor.AccessExpiresAt <= now || !serviceCompatible)
            return;
        var path = CombatPath;
        combatRefresh.Start(now, dataGeneration, requests.Token,
            ct => client.GetAsync<CombatSheet>(uri, path, actor.AccessToken, ct));
    }

    private void DrawCharacterStats()
    {
        if (Moodles?.ApplicationVerified == false)
        {
            if (UiPanels.HeadingButton("Stats", "Moodles setup", "An effect could not be verified"))
                ImGui.OpenPopup("Moodles help");
            if (ImGui.BeginPopup("Moodles help"))
            {
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetFontSize() * 24);
                ImGui.TextUnformatted("An effect could not be verified. In Moodles → Settings, check Allow other plugins apply Moodles and the allowed sources. Allow applying moodles from everyone also permits requests from other players.");
                ImGui.PopTextWrapPos();
                ImGui.EndPopup();
            }
        }
        else DrawSectionHeading("Stats");
        if (combatSheet is not { } sheet)
        {
            DrawRefreshState(combatRefresh, "Combat character");
            return;
        }
        DrawCombatStats(sheet);
    }

    private void DrawCharacterEquipment()
    {
        if (combatSheet is not { } sheet) return;

        if (sheet.ResetPotions > 0)
        {
            ImGui.TextUnformatted($"Character Reset Potions: {sheet.ResetPotions}");
            var canReset = sheet.Scores.Select((score, i) => score - (sheet.PermanentScores?[i] ?? 0)).Any(score => score > CombatRules.BaseScore) || classState?.Selected.Length > 0;
            ImGui.BeginDisabled(!canReset);
            if (ActionButton("Use Character Reset Potion")) Mutate("POST", CombatPath + "/reset", null);
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Refund allocated stats and clear selected classes.");
        }
    }

    private void DrawCombatStats(CombatSheet sheet)
    {
        var purchased = sheet.Scores.Select((score, index) => score - (sheet.PermanentScores?[index] ?? 0)).ToArray();
        var draftCost = purchased.Select((score, index) => CombatRules.AllocationCost(score, allocation[index])).Sum();
        var active = (sheet.ActiveEffects ?? []).Where(effect => effect.ExpiresAt > DateTimeOffset.UtcNow).ToArray();
        ImGui.TextUnformatted($"Unspent points: {Math.Max(0, sheet.AvailablePoints - draftCost)}");
        if (sheet.BonusPoints > 0) ImGui.TextDisabled($"Permanent points earned from potions: {sheet.BonusPoints}");
        var canAllocate = sheet.AvailablePoints > 0 && !SeasonGameplayUnavailable;
        if (ImGui.BeginTable("CombatStats", canAllocate ? 5 : 4, ListRows))
        {
            ImGui.TableSetupColumn("Ability", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Score", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Tier", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Active effects", ImGuiTableColumnFlags.WidthStretch);
            if (canAllocate) ImGui.TableSetupColumn("Allocate", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableHeadersRow();
            for (var i = 0; i < CombatRules.Abilities.Count; i++)
            {
                ImGui.PushID(i);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(CombatRules.Abilities[i]);
                ImGui.TableNextColumn();
                var baseScore = sheet.Scores[i] + allocation[i];
                var statEffects = active.Where(effect => effect.Kind == "stat" && effect.Ability == CombatRules.Abilities[i]).ToArray();
                var statChange = ProgressionRules.StatusTotal(statEffects.Select(effect => effect.Amount));
                var previewScore = ProgressionRules.EffectiveScore(baseScore, statChange);
                ImGui.TextColored(InventoryGold, $"{previewScore} ({Signed(CombatRules.AbilityModifier(previewScore))})");
                ImGui.TableNextColumn();
                DrawAbilityTier(previewScore);
                ImGui.TableNextColumn();
                var checkEffects = active.Where(effect => effect.Kind == "check" && effect.Ability == CombatRules.Abilities[i]).ToArray();
                if (statEffects.Length == 0 && checkEffects.Length == 0) ImGui.TextDisabled("—");
                if (statEffects.Length > 0)
                {
                    ImGui.TextUnformatted(Signed(statChange) + " score");
                    if (ImGui.IsItemHovered()) DrawCombatEffectTooltip(statEffects, "Ability score", $"Base score {baseScore}");
                }
                if (checkEffects.Length > 0)
                {
                    if (statEffects.Length > 0) ImGui.SameLine();
                    ImGui.TextUnformatted(Signed(ProgressionRules.StatusTotal(checkEffects.Select(effect => effect.Amount))) + " check");
                    if (ImGui.IsItemHovered()) DrawCombatEffectTooltip(checkEffects, "Ability check");
                }
                if (canAllocate)
                {
                    ImGui.TableNextColumn();
                    ImGui.BeginDisabled(WriteBlocked || SeasonGameplayUnavailable || allocation[i] == 0);
                    if (ImGui.SmallButton("-")) allocation[i]--;
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip("Undo one pending increase. Saved scores reset with a Character Reset Potion.");
                    ImGui.EndDisabled();
                    ImGui.SameLine();
                    var nextCost = CombatRules.AllocationCost(purchased[i] + allocation[i], 1);
                    var atCap = purchased[i] + allocation[i] >= CombatRules.PointBuyMaximum || baseScore >= CombatRules.MaximumScore;
                    ImGui.BeginDisabled(WriteBlocked || SeasonGameplayUnavailable || draftCost + nextCost > sheet.AvailablePoints
                        || atCap);
                    if (ImGui.SmallButton("+")) allocation[i]++;
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip(atCap
                            ? "Point buy caps at 15, with a maximum total ability score of 20." : $"Cost: {nextCost} point(s).");
                    ImGui.EndDisabled();
                }
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        if (!canAllocate) return;
        ImGui.BeginDisabled(draftCost == 0 || draftCost > sheet.AvailablePoints);
        if (ActionButton("Apply stat points")) Mutate("POST", CombatPath + "/stats", new CombatAllocation(sheet.Version, allocation.ToArray()));
        ImGui.EndDisabled();
    }

    private static void DrawCombatEffectTooltip(ActiveCombatEffect[] active, string label, string? detail = null)
    {
        using (UiTooltip.Begin())
        {
            if (detail != null) ImGui.TextUnformatted(detail);
            var now = DateTimeOffset.UtcNow;
            ImGui.TextUnformatted($"{label} total {Signed(ProgressionRules.StatusTotal(active.Select(effect => effect.Amount)))}");
            foreach (var effect in active)
            {
                var duration = effect.WhileCarried ? "While carried" : effect.Proximity ? "Nearby"
                    : TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling((effect.ExpiresAt - now).TotalSeconds))).ToString("g");
                ImGui.TextUnformatted($"{effect.Name}  {Signed(effect.Amount)}  ·  {duration}");
            }
        }
    }

    private static string StatusRollText(CombatRoll roll) =>
        roll.StatusModifier == 0 ? "" : $" {Signed(roll.StatusModifier)} status";

    private static string Signed(int n) => n >= 0 ? $"+{n}" : n.ToString();

    private static string AttackDamageLabel(CombatAttackProfile attack)
    {
        if (attack.DamageDiceCount == 0) return CombatRules.Damage(0, attack.DamageBonus).ToString();
        var dice = $"{attack.DamageDiceCount}d{attack.DamageDiceSides}";
        return attack.DamageBonus == 0 ? dice : $"{dice} {Signed(attack.DamageBonus)}";
    }

    private static string GearLabel(CombatGear gear) => gear.Form switch
    {
        "armor" => $"Base AC {gear.Value}" + (gear.DexterityCap switch { null => " + DEX", -1 => " · No DEX", var cap => $" + DEX (max {cap})" }),
        "shield" => $"+{gear.Value} AC",
        CraftingTypes.TempArmor => $"{gear.Value} Armor HP per piece",
        _ => $"{gear.WeaponType ?? CombatRules.OtherWeaponType} · {gear.Ability} · {gear.DiceCount}d{gear.DiceSides} · Range {gear.Range}" + (gear.TwoHanded ? " · Two-handed" : "")
    };

    public CombatSheet[] HealthHudRows() => combatSheet is { } sheet && community?.SeasonState == "active" ? [sheet] : [];
    private static float HealthHudScale(float size) => LauncherDock.ClampPercent(size, 60, 160, 100) / 100;
    private static float HealthHudBarHeight(float scale) => ImGui.GetFontSize() * scale + 2 * ImGui.GetStyle().FramePadding.Y;

    internal static Vector2 MeasureHealthHud(CombatSheet[] sheets, HudLayout layout)
    {
        var scale = HealthHudScale(layout.Width);
        var bars = sheets.FirstOrDefault()?.Protection is { Maximum: > 0 } ? 3 : 2;
        var height = sheets.Length > 0 ? HealthHudBarHeight(scale) * bars + ImGui.GetStyle().ItemSpacing.Y * (bars - 1) : ImGui.GetTextLineHeight();
        if (layout.ShowHeader && sheets.Length > 0) height += ImGui.GetTextLineHeightWithSpacing();
        return new(210 * ImGuiHelpers.GlobalScale * scale, height);
    }

    public void DrawHealthHud(CombatSheet[] sheets)
    {
        var hud = InterfaceSettings.HealthHud;
        if (hud.ShowHeader) ImGui.TextUnformatted("HP and AP");
        if (sheets.Length == 0) return;
        var sheet = sheets[0];
        var scale = HealthHudScale(hud.Width);
        DrawCombatMeter(sheet.HitPoints, sheet.MaxHitPoints, sheet.Death?.DeadUntil != null ? "Dead" : sheet.HitPoints == 0 ? "Downed" : $"{sheet.HitPoints} / {sheet.MaxHitPoints} HP",
            HealthColor, HealthHudBarHeight(scale), scale);
        DrawAbilityPointsBar(sheet.AbilityPoints, sheet.MaxAbilityPoints, HealthHudBarHeight(scale), scale);
        DrawArmorBar(sheet.Protection, HealthHudBarHeight(scale), scale);
    }

    private static readonly Vector4 HealthColor = new(.64f, .20f, .22f, 1);
    private static readonly Vector4 AbilityPointsColor = new(.20f, .43f, .70f, 1);
    private static readonly Vector4 ArmorPointsColor = new(.59f, .43f, .22f, 1);

    private static void DrawHealthBar(CombatSheet sheet) =>
        DrawHealthBar(sheet.HitPoints, sheet.MaxHitPoints, sheet.Death?.DeadUntil != null ? "Dead" : sheet.HitPoints == 0 ? "Downed" : null);

    private static void DrawHealthBar(int hitPoints, int maxHitPoints, string? label = null) =>
        DrawCombatMeter(hitPoints, maxHitPoints, label ?? $"{hitPoints} / {maxHitPoints} HP", HealthColor, ImGui.GetTextLineHeight());

    private static void DrawAbilityPointsBar(int points, int maximum, float? height = null, float scale = 1) =>
        DrawCombatMeter(points, maximum, $"{points} / {maximum} AP", AbilityPointsColor, height ?? ImGui.GetTextLineHeight(), scale);

    private static void DrawArmorBar(ArmorProtection? armor, float? height = null, float scale = 1)
    {
        if (armor is not { Maximum: > 0 }) return;
        DrawCombatMeter(armor.Points, armor.Maximum, $"{armor.Points} / {armor.Maximum} Armor HP", ArmorPointsColor,
            height ?? ImGui.GetTextLineHeight(), scale);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Temp Armor {armor.ItemPoints} / {armor.ItemMaximum}\nSpell armor {armor.SpellPoints} / {armor.SpellMaximum}");
    }

    private static void DrawCombatMeter(int value, int maximum, string label, Vector4 color, float height, float scale = 1)
    {
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, color);
        ImGui.ProgressBar((float)value / Math.Max(1, maximum), new(-1, height), "");
        ImGui.PopStyleColor();
        var center = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
        ImGui.GetWindowDrawList().AddText(ImGui.GetFont(), ImGui.GetFontSize() * scale,
            center - ImGui.CalcTextSize(label) * scale / 2, ImGui.GetColorU32(ImGuiCol.Text), label);
    }

    private string CombatPolicyPath => CombatPath + "/policy";

    private void ReadCombatPolicy()
    {
        var now = DateTimeOffset.UtcNow;
        if (combatPolicyRefresh.TryCollect(now, dataGeneration, out var updated) && combatPolicy?.Version != updated.Version)
            combatPolicy = combatDraft = updated;
        var path = CombatPolicyPath;
        var token = session!.AccessToken;
        var uri = origin!;
        combatPolicyRefresh.Start(now, dataGeneration, requests.Token, ct => client.GetAsync<CombatPolicy>(uri, path, token, ct));
    }

    private void DrawStatPointSettings()
    {
        ReadCombatPolicy();
        DrawSectionHeading("Stat points");
        DrawRefreshState(combatPolicyRefresh, "Stat points");
        if (combatPolicy is not { } saved || combatDraft is not { } draft) return;
        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
        var points = draft.StatPoints;
        if (ImGui.InputInt("Point-buy budget", ref points)) points = Math.Clamp(points, 0, 60);
        var movement = draft.BaseMovement ?? CombatPolicy.DefaultBaseMovement;
        if (ImGui.InputInt("Base movement", ref movement)) movement = Math.Clamp(movement, 0, CombatPolicy.MaximumBaseMovement);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("The default movement for everyone in this season. Class modifiers add to it.");
        combatDraft = draft with { StatPoints = points, BaseMovement = movement };
        ImGui.BeginDisabled(points == saved.StatPoints && movement == (saved.BaseMovement ?? CombatPolicy.DefaultBaseMovement));
        if (ActionButton("Save character settings")) Mutate("PUT", CombatPolicyPath, saved with { StatPoints = points, BaseMovement = movement });
        ImGui.EndDisabled();
        ImGui.EndDisabled();
    }

    private void AcceptCombatPolicySave(CombatPolicy updated, CombatPolicy submitted)
    {
        var draft = combatDraft ?? submitted;
        combatPolicy = updated;
        combatDraft = updated with
        {
            StatPoints = draft.StatPoints == submitted.StatPoints ? updated.StatPoints : draft.StatPoints,
            BaseMovement = draft.BaseMovement == submitted.BaseMovement ? updated.BaseMovement : draft.BaseMovement,
            Death = draft.Death == submitted.Death ? updated.Death : draft.Death,
            DownedEffect = draft.DownedEffect == submitted.DownedEffect ? updated.DownedEffect : draft.DownedEffect
        };
        combatPolicyRefresh.Invalidate();
    }

    private void DrawCombatHealthAdmin(Member target) =>
        DrawHealthEditor(target.Character.Id, ref staffHp, CombatRules.HighestHitPoints + ProgressionRules.MaximumPermanentBonus);

    private void DrawHealthEditor(Guid character, ref int hp, int maximum)
    {
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 9);
        ImGui.InputInt("Set HP", ref hp);
        hp = Math.Clamp(hp, 0, maximum);
        var path = CombatPath + "/health/" + character;
        if (ActionButton("Apply HP")) Mutate("PUT", path, new CombatHealthEdit(hp));
        ImGui.SameLine();
        if (ActionButton("Restore full HP"))
            Mutate("PUT", path, new CombatHealthEdit(0, RestoreFull: true));
    }

    private void ApplyCombatSuccess(CommandRequest request, CommandResponse response, bool recovering)
    {
        switch (request.Operation.Kind)
        {
            case CommandKind.DeathSave:
                var death = ReadCommand<DeathResult>(response.Json);
                combatSheet = death.Sheet;
                combatFeedback = actionResult = $"Death save {death.Die} vs DC {death.Dc} · {death.Outcome}";
                playSessionRefresh.Invalidate();
                break;
            case CommandKind.RollStatCheck:
                var roll = ReadCommand<CombatRoll>(response.Json);
                var check = JsonSerializer.Deserialize<CombatCheck>(request.Json!, FoundationClient.Json)!;
                WriteCombatResult($"{session!.Character.DisplayName}: {roll.Ability} check {roll.Die} {Signed(roll.Modifier)}{StatusRollText(roll)} = {roll.Total}.",
                    check.Destination, recovering || response.Replayed);
                break;
            case CommandKind.AttackCharacter:
                var hit = ReadCommand<CombatHit>(response.Json);
                var attack = JsonSerializer.Deserialize<CombatAttack>(request.Json!, FoundationClient.Json)!;
                if (attack.SessionId.HasValue) playSessionRefresh.Invalidate();
                var result = hit.Hit ? $"{(hit.Critical ? "Critical hit" : "Hit")} for {hit.Damage} damage{(hit.Downed ? ", Downed" : "")}" : "Miss";
                if (hit.StayedStanding) result += ", target stays standing at 1 HP";
                if (hit.Hit && hit.DamageDiceCount > 0)
                    result += $" ({hit.DamageDiceCount}d{hit.DamageDiceSides}: {hit.RolledDamage} {Signed(hit.Roll.Modifier)})";
                if (hit.Armor is { } protection)
                    result += $". Armor absorbed {protection.Absorbed}" + (protection.Shattered ? " and a reinforcement shattered" : "");
                if (hit.OnKill != null) { result += ". " + hit.OnKill; combatRefresh.Invalidate(); moodleRefresh.Invalidate(); }
                var attackText = hit.DamageDiceSides == 0 ? "strikes unarmed at" : "attacks";
                WriteCombatResult($"{hit.Attacker} {attackText} {hit.Target}: {hit.Roll.Ability} {hit.Roll.Die} {Signed(hit.Roll.Modifier)} +{hit.Roll.Proficiency}{StatusRollText(hit.Roll)} = {hit.Roll.Total} vs AC {hit.ArmorClass}. {result}.",
                    attack.Destination, recovering || response.Replayed);
                break;
            case CommandKind.SaveStatusEffect:
                AcceptStatusEffect(ReadCommand<StatusEffect>(response.Json));
                break;
            case CommandKind.DeleteStatusEffect:
                var deleted = ReadCommand<StatusEffect>(response.Json);
                statusEffects = statusEffects.Where(effect => effect.Id != deleted.Id).ToArray();
                if (statusDraft?.Id == deleted.Id) statusDraft = null;
                statusEffectRefresh.Invalidate();
                break;
            case CommandKind.TestStatusEffect:
                var tested = ReadCommand<StatusEffect>(response.Json);
                combatRefresh.Invalidate();
                if (tested.Modifier is "upgrade" or "recover") inventoryRefresh.Invalidate();
                statusTestResult = tested.Proximity != null ? $"Previewing one stack of {tested.Name} for 30 seconds."
                    : tested.Dispel != null || tested.Modifier is "upgrade" or "recover" ? $"Applied {tested.Name} to yourself." : $"Applied {tested.Name} to yourself. " + (tested.Moodle == null
                    ? "This effect has no Moodle configured." : "Check the Moodle icon or the Activity Log for the display result.");
                actionResult = statusTestResult;
                break;
            case CommandKind.SaveTerrain:
                terrainDraft = ReadCommand<AmorRP.Contracts.Roleplay.TerrainLibrary>(response.Json);
                savedTileCount = terrainDraft.Tiles.Length;
                if (editorFolders.TryGetValue("terrain", out var terrainFolders)) terrainFolders.Refresh.Invalidate();
                terrainRefresh.Invalidate();
                break;
            case CommandKind.SaveEnemies:
                enemyLibrary = ReadCommand<AmorRP.Contracts.Roleplay.EnemyLibrary>(response.Json);
                enemyRefresh.Invalidate();
                spawnRefresh.Invalidate();
                enemyDraft = enemyLibrary.Entries.FirstOrDefault(e => e.Id == enemyDraft?.Id);
                enemyDraftVersion = enemyLibrary.Version;
                break;
            case CommandKind.SaveSkillLibrary:
                AcceptSkillLibrary(ReadCommand<SkillLibrary>(response.Json));
                break;
            case CommandKind.UseSkill:
            {
                combatRefresh.Invalidate();
                var skill = ReadCommand<SkillResult>(response.Json);
                if (skill.StatusFailure is { } failure)
                    feedback.AddHistory("Combat", $"{skill.Skill} on {skill.Target} · {failure}", DateTimeOffset.UtcNow, isError: true);
                else if (skill.AppliedStatus is { } appliedName)
                    feedback.AddHistory("Combat", $"{skill.Skill} on {skill.Target} · {appliedName} applied on the server.",
                        DateTimeOffset.UtcNow, skill.StatusHasMoodle == true
                            ? "Moodles display is checked on the target's client." : "This effect has no Moodle configured.");
                var use = JsonSerializer.Deserialize<SkillUse>(request.Json!, FoundationClient.Json)!;
                if (use.SessionId.HasValue) playSessionRefresh.Invalidate();
                var outcome = skill.Effect == "status" ? (skill.AppliedStatus is { } applied ? applied + " applied" : "no effect")
                    : skill.Applied ? $"{skill.Amount} {skill.Effect}" : "no effect";
                var rollDetails = skill.Roll is { } skillRoll ? $" ({skillRoll.Ability} {skillRoll.Total} vs {skill.Difficulty})" : "";
                var standing = skill.StayedStanding ? $" {skill.Target} used Stay Standing." : "";
                if (skill.EffectSummary != null) outcome = skill.EffectSummary;
                else if (skill.Effect != "status" && skill.AppliedStatus is { } status) outcome += $", {status} applied";
                moodleRefresh.Invalidate();
                WriteCombatResult($"{skill.Actor} uses {skill.Skill} on {skill.Target}: {outcome}{rollDetails}.{standing}",
                    use.Destination, recovering || response.Replayed,
                    $"{skill.Actor} uses {skill.Skill} on {skill.Target}{rollDetails}.");
                break;
            }
            case CommandKind.AdjustCombatHealth:
                playSessionRefresh.Invalidate();
                break;
            case CommandKind.EditCombatPolicy:
                AcceptCombatPolicySave(ReadCommand<CombatPolicy>(response.Json),
                    JsonSerializer.Deserialize<CombatPolicy>(request.Json!, FoundationClient.Json)!);
                break;
            case CommandKind.BuyResetPotion:
            case CommandKind.EditResetPotion:
                AcceptResetPotion(ReadCommand<ResetPotionProduct>(response.Json));
                break;
            case CommandKind.UseResetPotion:
                classRefresh.Invalidate();
                resetPotionRefresh.Invalidate();
                goto case CommandKind.AllocateCombatStats;
            case CommandKind.AllocateCombatStats:
                Array.Clear(allocation);
                goto case CommandKind.EquipCombatGear;
            case CommandKind.EquipCombatGear:
                combatSheet = ReadCommand<CombatSheet>(response.Json);
                break;
        }
        combatRefresh.Invalidate();
        moodleRefresh.Invalidate();
    }

    private void WriteCombatResult(string text, string channel, bool replay, string? shorterText = null)
    {
        combatFeedback = text;
        var selected = DestinationIndex(channel);
        if (!replay && selected >= 0)
        {
            var chatText = shorterText != null && LiteralChatText.Error(text, ChatLimit) != null ? shorterText : text;
            var posted = ChatDestination.Available(player, party, selected) && GameChatSender.Send(chatText, selected, ChatLimit);
            if (!posted) combatFeedback += " Chat channel unavailable.";
        }
        actionResult = combatFeedback;
    }
}
