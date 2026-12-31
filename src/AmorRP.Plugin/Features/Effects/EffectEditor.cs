using AmorRP.Core.Combat;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Effects;

internal delegate bool MoodleInput(ref MoodleEffect? value, int duration);

// The Content Creator supplies its existing effect and class slots so drag and drop
// and click selection use the same library as terrain and skills.
internal readonly ref struct EffectEditor(
    EffectLibrary library,
    IEnumerable<(Guid Id, string Name)> groups,
    IEnumerable<(Guid Id, string Name)> classes,
    Func<string, Func<StatusEffect, bool>, StatusEffect?> pickEffect,
    Func<string, IEnumerable<Guid>, Guid?> pickClass,
    Action<Guid?> focusName,
    MoodleInput moodleInput)
{
    private IReadOnlyList<StatusEffect> statusEffects => library.Saved;
    private static readonly string[] SkillAbilities = CombatRules.Abilities.ToArray();
    private static readonly string[] StatusModifierIds = EffectCompatibility.Choices.Select(x => x.Modifier).ToArray();
    private static readonly string[] StatusModifierLabels = EffectCompatibility.Choices.Select(x => x.Label).ToArray();

    public StatusEffect? Draw()
    {
        if (library.Current is not { } draft) return null;
        if (!EffectCompatibility.IsKnown(draft.Modifier))
        {
            UiPanels.Wrapped("This effect type is unknown. Update Amor RP before editing it.");
            return null;
        }
        var latest = statusEffects.FirstOrDefault(effect => effect.Id == draft.Id);
        var name = draft.Name;
        var duration = draft.DurationSeconds;
        var modifier = Array.IndexOf(StatusModifierIds, draft.Modifier);
        var amount = draft.Amount == 0 && draft.Modifier is not ("damage" or "dot") ? 1 : draft.Amount;
        var ability = Math.Max(0, Array.IndexOf(SkillAbilities, draft.Ability));
        var moodle = draft.Moodle;
        var card = UiPanels.BeginCard("EffectCard", draft.Revision == 0 ? "New status effect" : "Edit status effect");
        UiPanels.FieldLabel("Name");
        ImGui.SetNextItemWidth(-1);
        focusName(draft.Id);
        ImGui.InputText("##StatusName", ref name, 321);
        UiPanels.FieldLabel("Effect type");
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
        EffectStacks? stacks = null;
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
                var defaults = draft.Modifier == "dot" ? draft.Stacks : new EffectStacks(3, 3, 1, true, "refresh");
                stacks = DrawStacks(defaults, ref duration, true, turns);
                if (stacks == null)
                {
                    ImGui.InputInt("Turns", ref turns);
                    UiPanels.Wrapped("Session only. Damage is rolled at the start of the target's turn.");
                }
                else turns = stacks.Initial;
                valid &= moodleInput(ref moodle, stacks == null ? 60 : duration);
            }
            damage = new(Math.Clamp(count, 0, 20), Math.Clamp(sides, 1, 200), type == "dot" ? Math.Clamp(turns, 1, 50) : 0);
            valid &= damage.Count > 0 || amount > 0;
        }
        else if (type == StatusEffect.Resurrection)
            UiPanels.Wrapped("Revives a dead character with full HP and AP and clears weakness. Choose a targeted spell or consumable.");
        else if (instant)
        {
            resource = DrawInstantEffect(type, draft.Resource, ref amount, ref restoreFull, ref allowOverflow);
        }
        else if (!isDispel)
        {
            UiPanels.Heading("Mechanics");
            if ((draft with { Modifier = type }).Supports(EffectUse.Proximity))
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
                UiPanels.Wrapped("Outside initiative, the duration below blocks attacks and abilities.");
            }
            else if (type != "display") ImGui.InputInt(isArmor ? "Armor HP" : type == "hunting-risk" ? "Risk change (%)" : "Bonus or penalty", ref amount);
            if (proximity == null)
            {
                if (EffectCompatibility.SupportsStacks(type)) stacks = DrawStacks(draft.Stacks, ref duration, false, 1);
                if (stacks == null) ImGui.InputInt("Duration (seconds)", ref duration);
                duration = Math.Clamp(duration, 15, 86400);
                valid = isKill ? onKill is { Length: > 0 } : type == "display" || amount != 0;
            }
            else
            {
                if (duration == 0) duration = StatusProximity.DefaultDuration;
                ImGui.InputInt("Duration when used (seconds)", ref duration);
                duration = Math.Clamp(duration, 15, 86400);
                valid = amount != 0 && (proximity.GroupId ?? proximity.ClassId) != Guid.Empty;
            }
            UiPanels.Heading("Moodle");
            valid &= moodleInput(ref moodle, duration)
                && (type != "display" || moodle != null);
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

        var edited = draft with
        {
            Name = name, Stacks = stacks, DurationSeconds = isDispel || instant && stacks == null ? 0 : duration, Modifier = type,
            Amount = savedAmount, Damage = damage,
            Ability = usesAbility ? SkillAbilities[ability] : null, Moodle = isDispel || instant && type != "dot" ? null : moodle, Dispel = dispel,
            Resource = resource, RestoreFull = restoreFull, AllowOverflow = allowOverflow, Proximity = proximity, OnKill = onKill
        };

        var stale = latest != null && latest.Revision != draft.Revision;
        if (stale && ImGui.Button("Reload saved effect")) edited = latest!;
        library.Edit(edited, latest);
        ImGui.BeginDisabled(stale || PlainText.Error(name, 80) != null || !valid || edited == latest);
        var save = ImGui.Button("Save status effect");
        ImGui.EndDisabled();
        UiPanels.EndCard(card);
        return save ? edited : null;
    }

    private StatusEffectReference[] DrawKillEffects(Guid effectId, StatusEffectReference[] children)
    {
        UiPanels.Wrapped("Apply these effects to the bearer when they bring a target to 0 HP.");
        foreach (var child in children)
        {
            var saved = statusEffects.FirstOrDefault(effect => effect.Id == child.Id);
            var label = saved?.Name ?? "Saved effect";
            if (saved?.Revision != child.Revision) label += $" (revision {child.Revision})";
            if (ImGui.SmallButton("Remove###KillEffect_" + child.Id)) return children.Where(entry => entry != child).ToArray();
            ImGui.SameLine();
            ImGui.TextUnformatted(label);
        }
        if (children.Length >= StatusEffect.MaximumKillEffects) return children;
        if (pickEffect("+ Add effect", e => e.Id != effectId && e.Supports(EffectUse.OnKill) &&
            children.All(entry => entry.Id != e.Id)) is { } added) children = [.. children, added.Reference()];
        return children;
    }

    private static EffectStacks? DrawStacks(EffectStacks? saved, ref int duration, bool damage, int count)
    {
        var enabled = saved != null;
        ImGui.Checkbox("Use duration stacks", ref enabled);
        if (!enabled) return null;
        if (duration == 0) duration = 60;
        ImGui.InputInt("Seconds per stack", ref duration);
        duration = Math.Clamp(duration, 15, 86400);
        var turns = saved?.UseTurns ?? true;
        ImGui.Checkbox("Use turns in combat", ref turns);
        var initial = saved?.Initial ?? Math.Clamp(count, 1, 50);
        ImGui.SliderInt("Starting stacks", ref initial, 1, 50);
        string[] modes = ["refresh", "extend", "replace", "ignore"];
        var mode = Math.Max(0, Array.IndexOf(modes, saved?.Reapply));
        ImGui.Combo("Reapply", ref mode, modes, modes.Length);
        var maximum = Math.Max(initial, saved?.Maximum ?? initial);
        if (mode == 1) ImGui.SliderInt("Maximum duration stacks", ref maximum, initial, 50);
        var power = saved?.PowerLimit ?? 1;
        if (mode < 2) ImGui.SliderInt("Maximum power", ref power, 1, 10);
        UiPanels.Wrapped(damage ? "Each stack consumed deals damage. Power multiplies each roll."
            : "Reapplying can raise power. Conditional sources last only while their condition holds.");
        return new(initial, mode == 1 ? maximum : initial, mode < 2 ? power : 1, turns, modes[mode]);
    }

    public StatusProximity DrawProximityRule(Guid effectId, StatusProximity rule)
    {
        UiPanels.Wrapped("Use a skill or item in a session, or grant an always-active spell for nearby players.");
        var mode = rule.Mode == "aura" ? 1 : 0;
        UiPanels.FieldLabel("Behavior");
        ImGui.Combo("##ProximityBehavior", ref mode, ["Pack", "Aura"], 2);
        UiPanels.Wrapped(mode == 0 ? "Each nearby eligible ally adds one stack." : "This effect applies to players near the aura bearer.");
        var source = rule.ClassId.HasValue ? 1 : 0;
        UiPanels.FieldLabel("Source type");
        if (ImGui.Combo("##ProximitySourceType", ref source, ["Group", "Class"], 2))
            rule = rule with { GroupId = source == 0 ? Guid.Empty : null, ClassId = source == 1 ? Guid.Empty : null };
        var options = source == 0 ? groups
            : classes;
        var selected = rule.GroupId ?? rule.ClassId;
        UiPanels.FieldLabel(source == 0 ? "Group" : "Class");
        if (source == 1)
        {
            UiPanels.Wrapped(options.FirstOrDefault(o => o.Id == selected).Name ?? "Choose a class");
            selected = pickClass("+ Choose class", options.Select(o => o.Id)) ?? selected;
        }
        else if (ImGui.BeginCombo("##ProximitySource", options.FirstOrDefault(option => option.Id == selected).Name ?? "Choose a source"))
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
        var label = selected == null ? "None" : saved != null ? saved.Name.Replace("##", "# #") : "Saved effect";
        if (selected != null && saved?.Revision != selected.Revision) label += $" (revision {selected.Revision})";
        UiPanels.FieldLabel("Effect on aura bearer");
        UiPanels.Wrapped(label);
        if (selected != null && ImGui.SmallButton("Remove bearer effect")) selected = null;
        if (pickEffect("+ Choose bearer effect", e => e.Id != aura && e.Supports(EffectUse.AuraBearer)) is { } choice)
            selected = choice.Reference();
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
        UiPanels.Heading("Remove active effects");
        var kind = draft.Dispel?.Kind switch { "buffs" => 1, "specific" => 2, _ => 0 };
        ImGui.Combo("Remove", ref kind, ["All debuffs", "All buffs", "A specific effect"], 3);
        if (kind != 2) return new(kind == 1 ? "buffs" : "debuffs");

        var target = draft.Dispel?.EffectId;
        var selected = statusEffects.FirstOrDefault(effect => effect.Id == target)?.Name;
        UiPanels.Wrapped(selected ?? (target.HasValue ? "Saved effect" : "Choose an effect"));
        if (pickEffect("+ Choose effect to remove", e => e.Supports(EffectUse.DispelTarget) && e.Id != draft.Id) is { } effect)
            target = effect.Id;
        return new("specific", target);
    }
}
