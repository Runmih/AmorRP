using AmorRP.Core.Combat;
using AmorRP.Contracts.Combat;
using Dalamud.Interface;
using AmorRP.Contracts.Inventory;
using AmorRP.Plugin.Features.Effects;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<StatusEffect[]> statusEffectRefresh = new(TimeSpan.FromSeconds(20));
    private readonly EffectLibrary effectLibrary = new();
    private IReadOnlyList<StatusEffect> statusEffects => effectLibrary.Saved;
    private string statusTestResult = "";

    private string StatusEffectsPath => $"api/v2/seasons/{community!.Id}/status-effects";

    private void ResetStatusEffects()
    {
        statusEffectRefresh.Reset();
        effectLibrary.Reset();
        statusTestResult = "";
    }

    private void ReadStatusEffects()
    {
        var now = DateTimeOffset.UtcNow;
        if (statusEffectRefresh.TryCollect(now, dataGeneration, out var result)) effectLibrary.Refresh(result);
        if (community == null || session is not { } actor || origin is not { } uri) return;
        var path = StatusEffectsPath;
        statusEffectRefresh.Start(now, dataGeneration, requests.Token,
            ct => client.GetAsync<StatusEffect[]>(uri, path, actor.AccessToken, ct));
    }

    private void AcceptStatusEffect(StatusEffect saved)
    {
        effectLibrary.Accept(saved);
        statusEffectRefresh.Invalidate();
    }

    private void DrawStatusEffects()
    {
        ReadStatusEffects();
        DrawRefreshState(statusEffectRefresh, "Status effects");
        if (statusTestResult.Length > 0) Wrapped(statusTestResult);
        const string deathLink = "Downed, Weakness & Dead Moodles";
        if (Owner && ImGui.Button(deathLink))
        {
            deathMoodleIndex = 1;
            managementPage = DeathManagementPage;
        }
        {
            ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly || !statusEffectRefresh.HasLoaded);
            if (statusEffects.FirstOrDefault(e => e.Id == effectLibrary.Current?.Id) is { } effect)
            {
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
            }
            if (effectLibrary.Current != null)
            {
                var editor = CreateEffectEditor();
                if (editor.Draw() is { } edited)
                    Mutate("PUT", StatusEffectsPath + "/" + edited.Id, edited);
            }
            ImGui.EndDisabled();
        }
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
        if (effect.Stacks is { } stacks && effect.Proximity == null && !whileCarried)
        {
            var timing = stacks.UseTurns ? " or 1 turn" : "";
            var label = effect.Damage is { } damage ? $"{damage.Count}d{damage.Sides} + {effect.Amount} damage"
                : StatusSummary(effect with { Stacks = null }).Split(" · ")[0];
            return $"{label} · {stacks.Initial} stacks · {effect.DurationSeconds}s{timing} each · {stacks.Reapply} · power up to {stacks.PowerLimit}";
        }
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

    private EffectEditor CreateEffectEditor() => new(effectLibrary,
                    communityGroups.Select(group => (group.Id, group.Name)),
                    (classState?.Policy.Classes ?? []).Select(entry => (entry.Id, entry.Name)),
                    CreatorEffect, (label, ids) => CreatorSlot(label, "classes", ids), FocusTreeEntryName,
                    (ref MoodleEffect? value, int duration) => DrawMoodleEditor("Show a Moodle", ref value, durationOverride: duration));

    private StatusEffect? StatusRevision(StatusEffectReference? selected, StatusEffect? pinned) =>
        selected == null ? null : statusEffects.FirstOrDefault(effect => effect.Id == selected.Id && effect.Revision == selected.Revision)
            ?? (pinned?.Id == selected.Id && pinned.Revision == selected.Revision ? pinned : null);

    private StatusEffectReference? DrawStatusSelector(StatusEffectReference? selected, EffectUse use, StatusEffect? pinned = null,
        bool proximityOnly = false)
    {
        ReadStatusEffects();
        var published = statusEffects.FirstOrDefault(effect => effect.Id == selected?.Id);
        var label = selected == null ? "None" : published != null ? StatusLabel(published) : pinned?.Name ?? "Saved status effect";
        if (selected != null && published?.Revision != selected.Revision) label += $" (revision {selected.Revision})";
        if (selected != null)
        {
            Wrapped(label);
            if (ImGui.SmallButton("Remove effect")) selected = null;
        }
        if (CreatorEffect(proximityOnly ? "+ Add proximity effect" : "+ Add effect", e =>
            e.Supports(use)
            && (!proximityOnly || e.Proximity != null || e.Supports(EffectUse.Proximity))) is { } added) selected = added.Reference();
        if (selected != null && StatusRevision(selected, pinned) is { } preview)
        {
            if (preview.Supports(EffectUse.Proximity) && (preview.Proximity == null || selected.Delivery != null))
            {
                var nearby = proximityOnly || selected.Delivery != null;
                if (!proximityOnly) ImGui.Checkbox("Deliver by proximity", ref nearby);
                var rule = nearby ? CreateEffectEditor().DrawProximityRule(preview.Id,
                    selected.Delivery ?? new("pack", Guid.Empty, null, 5, 3, OnUse: true)) : null;
                selected = selected with { Delivery = rule };
                preview = preview with { Proximity = rule };
            }
            ImGui.TextDisabled(StatusSummary(preview, use == EffectUse.Carried));
        }
        return selected;
    }
}
