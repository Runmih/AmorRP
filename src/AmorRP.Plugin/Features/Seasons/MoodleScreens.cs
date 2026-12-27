using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    public MoodleAdapter? Moodles { private get; set; }
    private readonly BackgroundRefresh<MoodleGrants> moodleRefresh = new(TimeSpan.FromSeconds(5));
    private readonly BackgroundRefresh<OwnershipEffectPolicy> ownershipEffectRefresh = new(TimeSpan.FromSeconds(30));
    private OwnershipEffectPolicy? ownershipEffectPolicy;
    private string? lastMoodleGrantError;
    private bool? hadActiveMoodleGrants;
    private MoodleEffect? ownershipEffectDraft;

    private void TickMoodles()
    {
        var now = DateTimeOffset.UtcNow;
        if (Moodles == null || origin is not { } uri || session is not { } actor ||
            actor.AccessExpiresAt <= now || !serviceCompatible) return;
        if (Moodles.IsReady($"{uri}|{actor.Character.Id}", now, LogMoodleActivity))
        {
            if (moodleRefresh.TryCollect(now, dataGeneration, out var grants))
            {
                lastMoodleGrantError = null;
                var hadEffects = hadActiveMoodleGrants;
                if (grants.Active.Length == 0 && hadEffects != false)
                    LogMoodleActivity("Amor RP returned no active Moodle effects.", "The server returned 0 active effects for this character.");
                hadActiveMoodleGrants = grants.Active.Length > 0;
                if (hadActiveMoodleGrants == true || hadEffects == true || grants.Remove.Length > 0)
                    Moodles.Reconcile(actor.Character.DisplayName, actor.Character.HomeWorldName, actor.Character.HomeWorldId, grants, now, LogMoodleActivity);
            }
            else if (moodleRefresh.Error is { } error)
            {
                var reason = error is FoundationApiException api ? $"{api.Status} · {api.Code}" : error.GetType().Name;
                if (lastMoodleGrantError != reason)
                    LogMoodleActivity("Amor RP could not load active Moodle effects.", UserFeedback.Details(error), true);
                lastMoodleGrantError = reason;
            }
            moodleRefresh.Start(now, dataGeneration, requests.Token,
                ct => client.GetAsync<MoodleGrants>(uri, "api/v2/me/moodle-effects", actor.AccessToken, ct));
        }
        else if (moodleRefresh.IsLoading || moodleRefresh.HasLoaded) moodleRefresh.Reset();

        if (!Owner || community is not { } season) return;
        if (ownershipEffectRefresh.TryCollect(now, dataGeneration, out var policy))
        {
            if (ownershipEffectPolicy?.Version != policy.Version) ownershipEffectDraft = policy.Effect;
            ownershipEffectPolicy = policy;
        }
        ownershipEffectRefresh.Start(now, dataGeneration, requests.Token,
            ct => client.GetAsync<OwnershipEffectPolicy>(uri, $"api/v2/seasons/{season.Id}/ownership-effect", actor.AccessToken, ct));
    }

    private void LogMoodleActivity(string text, string details, bool isError = false) =>
        feedback.AddHistory("Moodles", text, DateTimeOffset.UtcNow, details, isError);

    private void ResetMoodles()
    {
        moodleRefresh.Reset();
        ResetStatusEffects();
        ResetEditorFolders();
        hadActiveMoodleGrants = null;
        lastMoodleGrantError = null;
        ownershipEffectRefresh.Reset();
        ownershipEffectPolicy = null;
        ownershipEffectDraft = null;
    }

    private void DrawOwnershipEffect()
    {
        DrawRefreshState(ownershipEffectRefresh, "Enslavement Moodle");
        if (community is not { } season || ownershipEffectPolicy is not { } policy) return;
        ImGui.BeginDisabled(SeasonReadOnly || WriteBlocked);
        var valid = DrawMoodleEditor("Enslavement", ref ownershipEffectDraft, ownership: true);
        ImGui.BeginDisabled(!valid || ownershipEffectDraft == policy.Effect);
        if (ActionButton("Save Enslavement Moodle"))
            Mutate("PUT", $"api/v2/seasons/{season.Id}/ownership-effect", new OwnershipEffectPolicy(policy.Version, ownershipEffectDraft));
        ImGui.EndDisabled();
        ImGui.EndDisabled();
    }

    private bool DrawMoodleEditor(string label, ref MoodleEffect? draft, bool ownership = false, string persistentDescription = "Displayed while the permit is active.", int? durationOverride = null)
    {
        ImGui.PushID(label);
        if (ownership)
        {
            DrawSectionHeading(label);
            draft ??= new(label, "", 200001, 90, true);
        }
        else
        {
            var enabled = draft != null;
            if (ImGui.Checkbox(label, ref enabled)) draft = enabled ? new("", "", 200001, durationOverride ?? 60, false) : null;
        }

        if (draft is not { } effect)
        {
            ImGui.PopID();
            return true;
        }

        var name = effect.Name;
        var description = effect.Description;
        var icon = effect.IconId;
        var duration = durationOverride ?? effect.DurationSeconds;
        var debuff = effect.Debuff;
        ImGui.InputText("Effect name", ref name, 321);
        ImGui.InputTextMultiline("Effect description", ref description, 1201, new(-1, ImGui.GetTextLineHeightWithSpacing() * 3));
        ImGui.InputInt("Status icon ID", ref icon);
        if (ownership) ImGui.TextDisabled(persistentDescription);
        else if (durationOverride == null) ImGui.InputInt("Duration (seconds)", ref duration);
        if (!ownership) ImGui.Checkbox("Debuff", ref debuff);
        draft = new(name, description, icon, duration, debuff);

        var valid = DrawMoodlePreview(draft);
        ImGui.PopID();
        return valid;
    }

    private bool ValidMoodle(MoodleEffect effect, out ISharedImmediateTexture? texture)
    {
        var (name, description, icon, duration, _) = effect;
        texture = null;
        return PlainText.Error(name, 80) == null && PlainText.Error(description, 300, multiline: true, required: false) == null &&
            !name.Contains('[') && !description.Contains('[') && duration is >= 15 and <= 86400 &&
            icon is >= 200000 and <= 299999 && textures.TryGetFromGameIcon(new GameIconLookup((uint)icon), out texture);
    }

    private bool DrawMoodlePreview(MoodleEffect effect)
    {
        var (name, description, _, _, _) = effect;
        var valid = ValidMoodle(effect, out var texture);
        if (texture != null && texture.TryGetWrap(out var wrap, out _))
        {
            ImGui.Image(wrap.Handle, new(24, 32));
            ImGui.SameLine();
        }
        Wrapped(string.IsNullOrWhiteSpace(name) ? "Effect preview" : name);
        if (description.Length > 0) Wrapped(description);
        if (!valid) Wrapped("Use plain text, a current status icon and a duration from 15 to 86,400 seconds.");
        return valid;
    }
}
