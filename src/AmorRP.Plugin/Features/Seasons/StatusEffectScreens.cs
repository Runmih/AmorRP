using AmorRP.Core.Combat;
using AmorRP.Contracts.Combat;
using Dalamud.Interface;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<StatusEffect[]> statusEffectRefresh = new(TimeSpan.FromSeconds(20));
    private StatusEffect[] statusEffects = [];
    private StatusEffect? statusDraft;
    private string statusTestResult = "";
    private static readonly string[] StatusModifierIds = ["display", "ac", "attack", "check", "stat", "dispel", "upgrade", "recover", "hunting-risk", StatusEffect.ArmorHp, StatusEffect.KillTrigger, StatusEffect.Stun, StatusEffect.Resurrection, "damage", "dot"];
    private static readonly string[] StatusModifierLabels = ["Moodle only", "Armor class", "Attack rolls", "Ability checks", "Ability score", "Dispel", "Permanent upgrade", "Recovery", "Hunting Risk", "Armor HP", "On kill", "Stun", "Resurrection", "Damage", "Damage over turns"];

    private string StatusEffectsPath => $"api/v2/seasons/{community!.Id}/status-effects";

    private void ResetStatusEffects()
    {
        statusEffectRefresh.Reset();
        statusEffects = [];
        statusDraft = null;
        statusTestResult = "";
    }

    private void ReadStatusEffects()
    {
        var now = DateTimeOffset.UtcNow;
        if (statusEffectRefresh.TryCollect(now, dataGeneration, out var result)) statusEffects = result;
        if (community == null || session is not { } actor || origin is not { } uri) return;
        var path = StatusEffectsPath;
        statusEffectRefresh.Start(now, dataGeneration, requests.Token,
            ct => client.GetAsync<StatusEffect[]>(uri, path, actor.AccessToken, ct));
    }

    private void AcceptStatusEffect(StatusEffect saved)
    {
        statusEffects = [.. statusEffects.Where(effect => effect.Id != saved.Id), saved];
        statusDraft = saved;
        statusEffectRefresh.Invalidate();
    }

    private void DrawStatusEffects()
    {
        ReadStatusEffects();
        DrawRefreshState(statusEffectRefresh, "Status effects");
        if (statusTestResult.Length > 0) Wrapped(statusTestResult);
        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly || !statusEffectRefresh.HasLoaded);
        if (ImGui.Button("New status effect"))
            statusDraft = new(Guid.NewGuid(), 0, "", 300, "ac", 2, null, null);
        ImGui.EndDisabled();
        const string deathLink = "Downed, Weakness & Dead Moodles";
        AmorRP.Plugin.Services.Ui.UiPanels.ContinueLine(ImGui.CalcTextSize(deathLink).X + ImGui.GetStyle().FramePadding.X * 2);
        if (ImGui.Button(deathLink))
        {
            deathMoodleIndex = 1;
            managementPage = DeathManagementPage;
        }
        if (BeginModeratorEditor("StatusEffectEditor"))
        {
            var folders = BeginEditorFolderTree("effects", "Effects");
            if (ImGui.BeginTable("EffectRows", 2, ListRows))
            {
                ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
                ListActionsColumn(2);
                DrawEditorFolderRows(folders, statusEffects.OrderBy(effect => effect.Name, StringComparer.OrdinalIgnoreCase), effect => effect.Id, (effect, branch) =>
                {
                    ImGui.PushID(effect.Id.ToString());
                    if (SelectEditorTreeEntry(folders, branch, effect.Id, StatusLabel(effect) + "###Status_" + effect.Id, statusDraft?.Id == effect.Id))
                        statusDraft = effect;

                    ImGui.TableNextColumn();
                    var path = StatusEffectsPath + "/" + effect.Id;
                    var etag = ETag("status-effect", effect.Id, effect.Revision);
                    ImGui.BeginDisabled(DraftPreview);
                    if (RowAction(FontAwesomeIcon.Flask, "Apply to self", tooltip: effect.Proximity == null
                            ? "Test the saved effect on yourself" : "Preview one stack on yourself for 30 seconds"))
                    {
                        statusTestResult = "";
                        Mutate("POST", path + "/self-test", null, etag, activity: $"Test status effect {effect.Name} on yourself");
                    }
                    ImGui.EndDisabled();
                    ImGui.SameLine();
                    if (RowAction(FontAwesomeIcon.Trash, "Delete status effect", destructive: true))
                        Mutate("DELETE", path, null, etag, activity: $"Delete status effect {effect.Name}");
                    ImGui.PopID();
                });
                ImGui.EndTable();
            }
            EndEditorFolderTree(folders);
            NextModeratorEditorColumn();
            ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly || !statusEffectRefresh.HasLoaded);

            if (statusDraft is { } draft)
            {
                var latest = statusEffects.FirstOrDefault(effect => effect.Id == draft.Id);
                var name = draft.Name;
                var duration = draft.DurationSeconds;
                var modifier = Math.Max(0, Array.IndexOf(StatusModifierIds, draft.Modifier));
                var amount = draft.Amount == 0 ? 1 : draft.Amount;
                var ability = Math.Max(0, Array.IndexOf(SkillAbilities, draft.Ability));
                var moodle = draft.Moodle;
                BeginContentCard("EffectCard", draft.Revision == 0 ? "New status effect" : "Edit status effect");
                FieldLabel("Name");
                ImGui.SetNextItemWidth(-1);
                FocusTreeEntryName(draft.Id);
                ImGui.InputText("##StatusName", ref name, 321);
                FieldLabel("Effect type");
                ImGui.SetNextItemWidth(-1);
                ImGui.Combo("##StatusType", ref modifier, StatusModifierLabels, StatusModifierLabels.Length);

                var type = StatusModifierIds[modifier];
                var isDispel = type == "dispel";
                var instant = type is "damage" or "dot" or "upgrade" or "recover" or StatusEffect.Resurrection;
                var isArmor = type == StatusEffect.ArmorHp;
                var isKill = type == StatusEffect.KillTrigger;
                var usesAbility = type is "check" or "stat";
                var dispel = isDispel ? DrawDispelFields(draft) : null;
                string? resource = null;
                var restoreFull = type == "recover" && draft.RestoreFull;
                var allowOverflow = type == "recover" && draft.AllowOverflow;
                StatusProximity? proximity = null;
                StatusEffectReference[]? onKill = null;
                var valid = true;
                EffectDamage? damage = null;
                if (type is "damage" or "dot")
                {
                    var count = draft.Damage?.Count ?? 1;
                    var sides = draft.Damage?.Sides ?? 6;
                    var turns = draft.Damage?.Turns ?? 3;
                    ImGui.InputInt("Dice count (0 for flat damage)", ref count);
                    if (count > 0) ImGui.InputInt("Sides", ref sides);
                    ImGui.InputInt("Flat damage", ref amount);
                    amount = Math.Clamp(amount, 0, 10000);
                    if (type == "dot")
                    {
                        ImGui.InputInt("Turns", ref turns);
                        Wrapped("Session only. Damage is rolled at the start of the target's turn.");
                        valid &= DrawMoodleEditor("Show a Moodle", ref moodle, durationOverride: 60);
                    }
                    damage = new(Math.Clamp(count, 0, 20), Math.Clamp(sides, 1, 200), type == "dot" ? Math.Clamp(turns, 1, 50) : 0);
                    valid &= damage.Count > 0 || amount > 0;
                }
                else if (type == StatusEffect.Resurrection)
                    Wrapped("Revives a dead character with full HP and AP and clears weakness. Choose a targeted spell or consumable.");
                else if (instant)
                {
                    resource = DrawInstantEffect(type, draft.Resource, ref amount, ref restoreFull, ref allowOverflow);
                }
                else if (!isDispel)
                {
                    DrawSectionHeading("Mechanics");
                    if (type is "ac" or "attack" or "check" or "stat" or "hunting-risk")
                    {
                        var nearby = draft.Proximity != null;
                        ImGui.Checkbox("Proximity effect", ref nearby);
                        if (nearby) proximity = DrawProximityRule(draft.Id, draft.Proximity ?? new("pack", Guid.Empty, null, 5, 3, OnUse: true));
                    }
                    if (usesAbility) ImGui.Combo(type == "check" ? "Ability check" : "Ability score", ref ability, SkillAbilities, SkillAbilities.Length);
                    if (isKill) onKill = DrawKillEffects(draft.Id, draft.OnKill ?? []);
                    else if (type == StatusEffect.Stun)
                    {
                        ImGui.InputInt("Turns to skip in combat", ref amount);
                        amount = Math.Clamp(amount, 1, 10);
                        Wrapped("Outside initiative, the duration below blocks attacks and abilities.");
                    }
                    else if (modifier != 0) ImGui.InputInt(isArmor ? "Armor HP" : type == "hunting-risk" ? "Risk change (%)" : "Bonus or penalty", ref amount);
                    if (proximity == null)
                    {
                        ImGui.InputInt("Duration (seconds)", ref duration);
                        duration = Math.Clamp(duration, 15, 86400);
                        valid = isKill ? onKill is { Length: > 0 } : modifier == 0 || amount != 0;
                    }
                    else
                    {
                        if (duration == 0) duration = StatusProximity.DefaultDuration;
                        ImGui.InputInt("Duration when used (seconds)", ref duration);
                        duration = Math.Clamp(duration, 15, 86400);
                        valid = amount != 0 && (proximity.GroupId ?? proximity.ClassId) != Guid.Empty;
                    }
                    DrawSectionHeading("Moodle");
                    valid &= DrawMoodleEditor("Show a Moodle", ref moodle, durationOverride: duration)
                        && (modifier != 0 || moodle != null);
                }
                else valid = dispel?.Kind != "specific" || dispel.EffectId.HasValue;

                var savedAmount = type switch
                {
                    "display" or "dispel" or StatusEffect.KillTrigger => 0,
                    StatusEffect.Resurrection => 0,
                    "damage" or "dot" => amount,
                    "recover" or "upgrade" => restoreFull ? 0 : amount,
                    StatusEffect.ArmorHp => Math.Clamp(amount, 1, ArmorProtection.MaximumLayer),
                    "hunting-risk" => Math.Clamp(amount, -100, 100),
                    _ => Math.Clamp(amount, -10, 10)
                };

                statusDraft = draft with
                {
                    Name = name, DurationSeconds = isDispel || instant ? 0 : duration, Modifier = type,
                    Amount = savedAmount, Damage = damage,
                    Ability = usesAbility ? SkillAbilities[ability] : null, Moodle = isDispel || instant && type != "dot" ? null : moodle, Dispel = dispel,
                    Resource = resource, RestoreFull = restoreFull, AllowOverflow = allowOverflow, Proximity = proximity, OnKill = onKill
                };

                var stale = latest != null && latest.Revision != draft.Revision;
                if (stale && ImGui.Button("Reload saved effect")) statusDraft = latest;
                ImGui.BeginDisabled(stale || PlainText.Error(name, 80) != null || !valid || statusDraft == latest);
                if (statusDraft != null && ActionButton("Save status effect"))
                    Mutate("PUT", StatusEffectsPath + "/" + draft.Id, statusDraft);
                ImGui.EndDisabled();
                EndContentCard();
            }
            ImGui.EndDisabled();
            EndModeratorEditor();
        }
    }

    private StatusEffectReference[] DrawKillEffects(Guid effectId, StatusEffectReference[] children)
    {
        Wrapped("Apply these effects to the bearer when they bring a target to 0 HP.");
        foreach (var child in children)
        {
            var saved = Array.Find(statusEffects, effect => effect.Id == child.Id);
            var label = saved?.Name ?? "Saved effect";
            if (saved?.Revision != child.Revision) label += $" (revision {child.Revision})";
            if (ImGui.SmallButton("Remove###KillEffect_" + child.Id)) return children.Where(entry => entry != child).ToArray();
            ImGui.SameLine();
            ImGui.TextUnformatted(label);
        }
        if (children.Length >= StatusEffect.MaximumKillEffects) return children;
        if (!ImGui.BeginCombo("##AddKillEffect", "+ Add an effect")) return children;
        foreach (var choice in statusEffects.Where(effect => effect.Id != effectId && effect.CanTriggerOnKill()
                     && children.All(entry => entry.Id != effect.Id)).OrderBy(effect => effect.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (ImGui.Selectable(StatusLabel(choice) + "###KillChoice_" + choice.Id))
            {
                children = [.. children, choice.Reference()];
                break;
            }
        }
        ImGui.EndCombo();
        return children;
    }

    private StatusProximity DrawProximityRule(Guid effectId, StatusProximity rule)
    {
        Wrapped("Use a skill or item in a session, or grant an always-active spell for nearby players.");
        var mode = rule.Mode == "aura" ? 1 : 0;
        FieldLabel("Behavior");
        ImGui.Combo("##ProximityBehavior", ref mode, ["Pack", "Aura"], 2);
        Wrapped(mode == 0 ? "Each nearby eligible ally adds one stack." : "This effect applies to players near the aura bearer.");
        var source = rule.ClassId.HasValue ? 1 : 0;
        FieldLabel("Source type");
        if (ImGui.Combo("##ProximitySourceType", ref source, ["Group", "Class"], 2))
            rule = rule with { GroupId = source == 0 ? Guid.Empty : null, ClassId = source == 1 ? Guid.Empty : null };
        var options = source == 0 ? communityGroups.Select(group => (group.Id, group.Name))
            : (classState?.Policy.Classes ?? []).Select(entry => (entry.Id, entry.Name));
        var selected = rule.GroupId ?? rule.ClassId;
        FieldLabel(source == 0 ? "Group" : "Class");
        if (ImGui.BeginCombo("##ProximitySource", options.FirstOrDefault(option => option.Id == selected).Name ?? "Choose a source"))
        {
            foreach (var option in options.OrderBy(option => option.Name, StringComparer.OrdinalIgnoreCase))
                if (ImGui.Selectable(option.Name.Replace("##", "# #") + "###Proximity_" + option.Id, option.Id == selected))
                    selected = option.Id;
            ImGui.EndCombo();
        }
        var radius = rule.Radius;
        ImGui.SliderInt("Radius (yalms)", ref radius, 1, StatusProximity.MaximumRadius);
        var stacks = rule.MaximumStacks;
        if (mode == 0) ImGui.SliderInt("Maximum stacks", ref stacks, 1, StatusProximity.StackLimit);
        var self = mode == 1 ? DrawAuraBearerEffect(effectId, rule.SelfEffect) : null;
        return new(mode == 0 ? "pack" : "aura", source == 0 ? selected : null, source == 1 ? selected : null,
            radius, mode == 0 ? stacks : 1, OnUse: true, SelfEffect: self);
    }

    private StatusEffectReference? DrawAuraBearerEffect(Guid aura, StatusEffectReference? selected)
    {
        var saved = statusEffects.FirstOrDefault(effect => effect.Id == selected?.Id);
        var label = selected == null ? "None" : saved != null ? StatusLabel(saved) : "Saved effect";
        if (selected != null && saved?.Revision != selected.Revision) label += $" (revision {selected.Revision})";
        FieldLabel("Effect on aura bearer");
        if (ImGui.BeginCombo("##AuraBearerEffect", label))
        {
            if (ImGui.Selectable("None", selected == null)) selected = null;
            foreach (var effect in statusEffects.Where(effect => effect.Id != aura && effect.CanApplyAsAuraSelf))
                if (ImGui.Selectable(StatusLabel(effect) + "###AuraBearer" + effect.Id, effect.Reference() == selected))
                    selected = effect.Reference();
            ImGui.EndCombo();
        }
        return selected;
    }

    private static readonly string[] RecoverableResources = [.. ProgressionRules.RecoveryResources];
    private static readonly string[] UpgradeResources = [ProgressionRules.ArmorClass, ProgressionRules.Health, ProgressionRules.AbilityPoints, ProgressionRules.Movement,
        .. ProgressionRules.CraftingQuotas, .. CombatRules.Abilities, ProgressionRules.PointBuy];

    private static string DrawInstantEffect(string type, string? resource, ref int amount, ref bool restoreFull, ref bool allowOverflow)
    {
        var upgrade = type == "upgrade";
        var resources = upgrade ? UpgradeResources : RecoverableResources;
        var index = Math.Max(0, Array.IndexOf(resources, resource));
        ImGui.Combo("Resource", ref index, resources.Select(ProgressionRules.ResourceName).ToArray(), resources.Length);
        if (!upgrade) ImGui.Checkbox("Restore to full", ref restoreFull);
        if (!restoreFull)
        {
            ImGui.InputInt(upgrade ? "Permanent increase" : "Amount restored", ref amount);
            if (!upgrade)
            {
                ImGui.Checkbox("Allow overflow", ref allowOverflow);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Allow the fixed amount to raise the resource above its normal maximum.");
            }
        }
        else allowOverflow = false;
        amount = Math.Clamp(amount, 1, ProgressionRules.MaximumUpgradeAmount);
        if (upgrade) ImGui.TextDisabled("Consumable only · Repeatable");
        return resources[index];
    }

    private StatusDispel DrawDispelFields(StatusEffect draft)
    {
        DrawSectionHeading("Remove active effects");
        var kind = draft.Dispel?.Kind switch { "buffs" => 1, "specific" => 2, _ => 0 };
        ImGui.Combo("Remove", ref kind, ["All debuffs", "All buffs", "A specific effect"], 3);
        if (kind != 2) return new(kind == 1 ? "buffs" : "debuffs");

        var target = draft.Dispel?.EffectId;
        var selected = statusEffects.FirstOrDefault(effect => effect.Id == target)?.Name;
        if (ImGui.BeginCombo("Effect to remove", selected ?? (target.HasValue ? "Saved effect" : "Choose an effect")))
        {
            foreach (var effect in statusEffects.Where(effect => (effect.DurationSeconds > 0 || effect.Modifier == "dot") && effect.Id != draft.Id))
                if (ImGui.Selectable(StatusLabel(effect) + "###Dispel_" + effect.Id, effect.Id == target)) target = effect.Id;
            ImGui.EndCombo();
        }
        return new("specific", target);
    }

    private static string StatusLabel(StatusEffect effect) => effect.Name.Replace("##", "# #");

    private static string StatusSummary(StatusEffect effect, bool whileCarried = false)
    {
        if (effect.Dispel is { } dispel)
            return dispel.Kind switch
            {
                "buffs" => "Instant · Removes all active buffs",
                "debuffs" => "Instant · Removes all active debuffs",
                _ => "Instant · Removes a specific effect"
            };
        if (effect.Damage is { } roll) return $"{roll.Count}d{roll.Sides} + {effect.Amount} damage" + (roll.Turns > 0 ? $" for {roll.Turns} turns" : "");
        if (effect.Modifier == StatusEffect.Stun) return $"Stun · {effect.Amount} turn(s) / {effect.DurationSeconds}s outside combat";
        if (effect.Modifier == StatusEffect.Resurrection) return "Resurrection · Full HP and AP";
        if (effect.Modifier == "upgrade") return $"Permanent · +{effect.Amount} {ProgressionRules.ResourceName(effect.Resource)}";
        if (effect.Modifier == "recover") return effect.RestoreFull
            ? $"Instant · Restores full {ProgressionRules.ResourceName(effect.Resource)}"
            : effect.AllowOverflow
                ? $"Instant · Adds {effect.Amount} {ProgressionRules.ResourceName(effect.Resource)} · Can overflow"
                : $"Instant · Restores up to {effect.Amount} {ProgressionRules.ResourceName(effect.Resource)}";
        var modifier = effect.Modifier switch
        {
            "ac" => $"{Signed(effect.Amount)} AC",
            "attack" => $"{Signed(effect.Amount)} to attack rolls",
            "check" => $"{Signed(effect.Amount)} to {effect.Ability} checks",
            "stat" => $"{Signed(effect.Amount)} {effect.Ability} score",
            StatusEffect.ArmorHp => $"{effect.Amount} Armor HP",
            StatusEffect.KillTrigger => $"On kill · {effect.OnKill?.Length ?? 0} effects",
            "hunting-risk" => $"{Signed(effect.Amount)} percentage points to Hunting Risk",
            _ => "Moodle only"
        };
        if (effect.Proximity is { } nearby)
            return $"{modifier} · {(nearby.Mode == "pack" ? $"Pack · up to {nearby.MaximumStacks} stacks" : "Aura")} · {nearby.Radius} yalms"
                + (whileCarried ? " · While carried" : " · Requires a source");
        return (whileCarried ? $"{modifier} · While carried" : $"{modifier} · {TimeSpan.FromSeconds(effect.DurationSeconds):g}")
            + (effect.Moodle is { } visual ? $" · {visual.Name} Moodle" : "");
    }

    private StatusEffect? StatusRevision(StatusEffectReference? selected, StatusEffect? pinned) =>
        statusEffects.FirstOrDefault(effect => effect.Reference() == selected) ?? (pinned?.Reference() == selected ? pinned : null);

    private StatusEffectReference? DrawStatusSelector(StatusEffectReference? selected, StatusEffect? pinned = null,
        bool allowUpgrade = true, bool whileCarried = false, bool proximityOnly = false)
    {
        ReadStatusEffects();
        var published = statusEffects.FirstOrDefault(effect => effect.Id == selected?.Id);
        var label = selected == null ? "None" : published != null ? StatusLabel(published) : pinned?.Name ?? "Saved status effect";
        if (selected != null && published?.Revision != selected.Revision) label += $" (revision {selected.Revision})";
        if (ImGui.BeginCombo(proximityOnly ? "Proximity effect" : "Status effect", label))
        {
            if (ImGui.Selectable("None", selected == null)) selected = null;
            foreach (var effect in statusEffects.Where(effect =>
                         (allowUpgrade || effect.Modifier != "upgrade") && (!whileCarried || effect.CanApplyWhileCarried)
                         && (!proximityOnly || effect.Proximity != null)))
                if (ImGui.Selectable(StatusLabel(effect) + "###PickStatus_" + effect.Id, effect.Reference() == selected))
                    selected = effect.Reference();
            ImGui.EndCombo();
        }
        if (StatusRevision(selected, pinned) is { } preview) ImGui.TextDisabled(StatusSummary(preview, whileCarried));
        return selected;
    }
}
