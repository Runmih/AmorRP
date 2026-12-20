using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<HuntingSettings> huntingRefresh = new(TimeSpan.FromSeconds(15));
    private HuntingSettings? hunting;
    private HuntingPolicy? huntDraft;
    private int huntDraftVersion;
    private string huntResult = "";

    private string HuntingPath => $"api/v2/seasons/{community!.Id}/hunting";
    private bool CanGather => Owner || community?.MyCapabilities.Contains(CraftingTypes.GatherPermission) == true;

    private void ResetHunting()
    {
        huntingRefresh.Reset();
        hunting = null;
        huntDraft = null;
        huntResult = "";
    }

    private void ReadHunt()
    {
        var now = DateTimeOffset.UtcNow;
        if (huntingRefresh.TryCollect(now, dataGeneration, out var settings))
        {
            hunting = settings;
            if (huntDraft == null) LoadHuntingDraft(settings);
        }
        if (origin is not { } uri || session is not { } actor || SessionRenewalInProgress) return;
        var path = HuntingPath;
        huntingRefresh.Start(now, dataGeneration, requests.Token,
            ct => client.GetAsync<HuntingSettings>(uri, path, actor.AccessToken, ct));
    }

    private void LoadHuntingDraft(HuntingSettings settings)
    {
        huntDraftVersion = settings.Version;
        huntDraft = settings.Policy ?? new HuntingPolicy(25, 1, 0, [], []);
    }

    private void DrawHunt()
    {
        ReadHunt();
        BeginContentCard("Hunt", "Hunt");
        DrawRefreshState(huntingRefresh, "Hunting");
        if (hunting is { EffectiveRisk: { } risk, Cost: { } cost } settings)
        {
            var quota = CurrentResource("gathering_points", DateTimeOffset.UtcNow);
            if (quota != null) DrawResourceBar(quota, "Gathering & Hunting", FontAwesomeIcon.Leaf);
            Wrapped($"Failure chance {risk}% · Cost {cost} points");
            ImGui.BeginDisabled((quota?.Remaining ?? 0) < cost);
            if (ActionButton("Start hunt")) Mutate("POST", HuntingPath + "/runs", new HuntStart(settings.Version));
            ImGui.EndDisabled();
            if (huntResult.Length > 0) Wrapped(huntResult);
        }
        else if (hunting != null) Wrapped("The season has no hunt configured.");
        EndContentCard();
    }

    private void DrawHuntingManagement()
    {
        ReadHunt();
        DrawRefreshState(huntingRefresh, "Hunting settings");
        if (hunting is not { } settings || huntDraft is not { } draft) return;
        if (huntDraftVersion != settings.Version)
        {
            Wrapped("Hunt settings changed.");
            if (ImGui.Button("Reload hunt settings")) LoadHuntingDraft(settings);
            return;
        }

        var cost = draft.Cost;
        var risk = draft.Risk;
        var damage = draft.FailureDamage;
        ImGui.InputInt("Cost in Gathering & Hunting points", ref cost);
        ImGui.SliderInt("Base failure chance (%)", ref risk, 0, 100);
        ImGui.InputInt("HP lost on failure", ref damage);
        DrawSectionHeading("Injury effects");
        ReadStatusEffects();
        var injuries = draft.FailureEffects.ToList();
        for (var index = 0; index < injuries.Count; index++)
        {
            ImGui.PushID(index);
            Wrapped(statusEffects.FirstOrDefault(status => status.Id == injuries[index].Id)?.Name ?? "Saved injury");
            ImGui.SameLine();
            if (ImGui.SmallButton("Remove injury")) injuries.RemoveAt(index--);
            ImGui.PopID();
        }
        if (injuries.Count < 5 && ImGui.BeginCombo("##HuntingInjury", "Add an injury effect"))
        {
            foreach (var effect in statusEffects.Where(status => status.DurationSeconds > 0
                         && injuries.All(existing => existing.Id != status.Id)))
                if (ImGui.Selectable(effect.Name + "###injury" + effect.Id)) injuries.Add(effect.Reference());
            ImGui.EndCombo();
        }

        DrawSectionHeading("Rewards");
        var rewards = draft.Rewards.ToList();
        if (rewards.Count < 50 && ImGui.Button("Add reward")) rewards.Add(new(Guid.Empty, 1, 10));
        var total = rewards.Sum(reward => (long)reward.Weight);
        for (var index = 0; index < rewards.Count; index++)
        {
            var reward = rewards[index];
            ImGui.PushID(index);
            var item = DrawRewardItemPicker("Hunt reward", reward.DefinitionId);
            var quantity = reward.Quantity;
            var weight = reward.Weight;
            ImGui.InputInt("Quantity", ref quantity);
            ImGui.InputInt("Drop weight", ref weight);
            ImGui.TextDisabled($"{(total > 0 ? 100d * reward.Weight / total : 0):0.#}% of successful hunts");
            if (ImGui.SmallButton("Remove reward")) rewards.RemoveAt(index--);
            else rewards[index] = new(item, Math.Clamp(quantity, 1, serviceLimits?.MaxCreationQuantity ?? 100), Math.Clamp(weight, 1, 10000));
            ImGui.Separator();
            ImGui.PopID();
        }
        huntDraft = new(Math.Clamp(risk, 0, 100), Math.Clamp(cost, 1, serviceLimits?.MaxWeeklyPotionPoints ?? 100000),
            Math.Clamp(damage, 0, 999), injuries.ToArray(), rewards.ToArray());
        ImGui.BeginDisabled(huntDraft.Rewards.Length == 0 || huntDraft.Rewards.Any(reward => reward.DefinitionId == Guid.Empty));
        if (ActionButton("Save hunt")) Mutate("PUT", HuntingPath, new HuntingSettingsEdit(huntDraftVersion, huntDraft));
        ImGui.EndDisabled();
    }

    private void ApplyHuntSuccess(CommandKind kind, string json)
    {
        if (kind == CommandKind.SaveHuntingSettings)
        {
            hunting = ReadCommand<HuntingSettings>(json);
            LoadHuntingDraft(hunting);
        }
        else
        {
            var result = ReadCommand<HuntOutcome>(json);
            huntResult = result.Success ? $"Hunt succeeded. Found {result.Reward!.Name}."
                : $"Hunt failed{(result.HpLost > 0 ? $" · {result.HpLost} HP lost" : "")}.";
            if (result.Effects.Length > 0) huntResult += " " + string.Join(", ", result.Effects) + ".";
            combatRefresh.Invalidate();
            actionResult = huntResult;
        }
        huntingRefresh.Invalidate();
    }
}
