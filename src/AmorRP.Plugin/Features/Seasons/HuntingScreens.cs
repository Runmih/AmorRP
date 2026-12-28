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
    private int huntDraftVersion, huntRoute;
    private string huntResult = "";

    private string HuntingPath => $"api/v2/seasons/{community!.Id}/hunting";
    private bool CanGather => Owner || community?.MyCapabilities.Contains(CraftingTypes.GatherPermission) == true;

    private void ResetHunting()
    {
        huntingRefresh.Reset();
        hunting = null;
        huntDraft = null;
        huntRoute = 0;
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
        huntDraft = settings.Policy is { Stages: not null } current ? current : new([NewHuntingStage(1)]);
    }

    private static HuntingStage NewHuntingStage(int stage) => new($"Risk {stage}", stage, 0, [], []);

    private void DrawHunt()
    {
        ReadHunt();
        BeginContentCard("Hunt", "Hunt");
        DrawRefreshState(huntingRefresh, "Hunting");
        if (hunting is { Routes.Length: > 0 } settings)
        {
            var quota = CurrentResource("gathering_points", DateTimeOffset.UtcNow);
            if (quota != null) DrawResourceBar(quota, "Adventuring", FontAwesomeIcon.Leaf);
            var routes = settings.Routes.Select(route => $"{route.Name} · {route.InjuryChance:0.##}% injury chance").ToArray();
            huntRoute = Math.Clamp(huntRoute, 0, routes.Length - 1);
            FieldLabel("Risk");
            ImGui.Combo("##HuntRoute", ref huntRoute, routes, routes.Length);
            var route = settings.Routes[huntRoute];
            Wrapped($"Cost {route.Cost} points");
            ImGui.BeginDisabled((quota?.Remaining ?? 0) < route.Cost);
            if (ActionButton("Start hunt")) Mutate("POST", HuntingPath + "/runs", new HuntStart(settings.Version, route.StageCount));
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

        ReadStatusEffects();
        var stages = draft.Stages.ToList();
        if (stages.Count < HuntingPolicy.MaximumStages && ImGui.Button("Add second stage"))
            stages.Add(NewHuntingStage(2));
        else if (stages.Count > 1 && ImGui.Button("Remove second stage"))
            stages.RemoveAt(1);

        if (ImGui.BeginTabBar("HuntStages"))
        {
            for (var index = 0; index < stages.Count; index++)
            {
                if (!ImGui.BeginTabItem($"Stage {index + 1}")) continue;
                ImGui.PushID(index);
                stages[index] = DrawHuntingStage(stages[index], index + 1);
                ImGui.PopID();
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }
        huntDraft = new(stages.ToArray());
        ImGui.BeginDisabled(stages.Any(stage => PlainText.Error(stage.Name, HuntingPolicy.MaximumNameLength) != null
            || stage.Rewards.Length == 0 || stage.Rewards.Any(reward => reward.DefinitionId == Guid.Empty && reward.CurrencyAmount <= 0)
            || (stage.InjuryChance > 0 && stage.Injuries.Length == 0)
            || stage.Injuries.Any(injury => injury.HpLoss == 0 && injury.Effects.Length == 0)));
        if (ActionButton("Save hunt")) Mutate("PUT", HuntingPath, new HuntingSettingsEdit(huntDraftVersion, huntDraft));
        ImGui.EndDisabled();
    }

    private HuntingStage DrawHuntingStage(HuntingStage stage, int number)
    {
        BeginContentCard("HuntRouteSettings", $"Stage {number}");
        var name = stage.Name;
        var cost = stage.Cost;
        var chance = stage.InjuryChance;
        FieldLabel("Route name");
        ImGui.InputText("##HuntName", ref name, HuntingPolicy.MaximumNameLength * 4 + 1);
        ImGui.InputInt("Total route cost", ref cost);
        ImGui.SliderInt("Injury chance at this stage (%)", ref chance, 0, 100);
        EndContentCard();

        BeginContentCard("HuntRewardPool", "Reward pool");
        var rewards = stage.Rewards.ToList();
        if (rewards.Count < HuntingPolicy.MaximumRewards && ImGui.Button("Add reward"))
            rewards.Add(new(Guid.Empty, 10));
        var total = rewards.Sum(reward => reward.Weight);
        for (var index = 0; index < rewards.Count; index++)
        {
            var reward = rewards[index];
            ImGui.PushID(index);
            var currency = reward.CurrencyAmount > 0 ? 1 : 0;
            ImGui.Combo("Reward type", ref currency, ["Item", "Currency"], 2);
            var item = currency == 0 ? DrawRewardItemPicker("Item", reward.DefinitionId) : Guid.Empty;
            var amount = Math.Max(1, reward.CurrencyAmount);
            if (currency == 1) ImGui.InputInt($"Amount ({community!.Currency.Name})###HuntCurrency", ref amount);
            var weight = reward.Weight;
            ImGui.InputInt("Drop weight", ref weight);
            ImGui.TextDisabled($"{100d * reward.Weight / total:0.#}% when this stage is reached");
            if (ImGui.SmallButton("Remove reward")) rewards.RemoveAt(index--);
            else rewards[index] = new(item, Math.Clamp(weight, 1, HuntingPolicy.MaximumWeight), currency == 1 ? Math.Max(1, amount) : 0);
            ImGui.Separator();
            ImGui.PopID();
        }
        EndContentCard();

        BeginContentCard("HuntInjuryPool", "Injury pool");
        var injuries = stage.Injuries.ToList();
        if (injuries.Count < HuntingPolicy.MaximumInjuries && ImGui.Button("Add injury"))
            injuries.Add(new(1, [], 10));
        for (var index = 0; index < injuries.Count; index++)
        {
            ImGui.PushID(index);
            injuries[index] = DrawHuntingInjury(injuries[index]);
            if (ImGui.SmallButton("Remove injury")) injuries.RemoveAt(index--);
            ImGui.Separator();
            ImGui.PopID();
        }
        EndContentCard();

        return new(name, Math.Clamp(cost, 1, serviceLimits?.MaxWeeklyPotionPoints ?? 100000),
            chance, rewards.ToArray(), injuries.ToArray());
    }

    private HuntingInjury DrawHuntingInjury(HuntingInjury injury)
    {
        var damage = injury.HpLoss;
        var weight = injury.Weight;
        ImGui.InputInt("HP lost", ref damage);
        ImGui.InputInt("Injury weight", ref weight);
        var effects = injury.Effects.ToList();
        for (var index = 0; index < effects.Count; index++)
        {
            ImGui.PushID(index);
            Wrapped(statusEffects.FirstOrDefault(status => status.Id == effects[index].Id)?.Name ?? "Saved effect");
            ImGui.SameLine();
            if (ImGui.SmallButton("Remove effect")) effects.RemoveAt(index--);
            ImGui.PopID();
        }
        if (effects.Count < HuntingPolicy.MaximumInjuryEffects && ImGui.BeginCombo("##HuntingInjuryEffect", "Add an injury effect"))
        {
            foreach (var effect in statusEffects.Where(status => status.Supports(EffectUse.HuntingInjury) && effects.All(existing => existing.Id != status.Id)))
                if (ImGui.Selectable(effect.Name.Replace("##", "# #") + "###injury" + effect.Id)) effects.Add(effect.Reference());
            ImGui.EndCombo();
        }
        return new(Math.Clamp(damage, 0, 999), effects.ToArray(), Math.Clamp(weight, 1, HuntingPolicy.MaximumWeight));
    }

    private void ApplyHuntSuccess(CommandKind kind, string json)
    {
        if (kind == CommandKind.SaveHuntingSettings)
        {
            var saved = ReadCommand<HuntingSettings>(json);
            if (saved.Routes != null)
            {
                hunting = saved;
                LoadHuntingDraft(saved);
            }
        }
        else
        {
            var result = ReadCommand<HuntOutcome>(json);
            var rewards = result.Rewards?.Select(reward => reward.CurrencyAmount > 0
                ? $"{reward.CurrencyAmount:N0} {reward.Name}" : reward.Name).ToArray() ?? [];
            huntResult = rewards.Length > 0 ? $"Found {string.Join(", ", rewards)}."
                : result.Reward is { } reward ? $"Found {reward.Name}." : "Hunt resolved.";
            if (result.InjuredAtStage is { } stage) huntResult += $" Injured at stage {stage}.";
            if (result.HpLost > 0) huntResult += $" Lost {result.HpLost} HP.";
            if (result.Effects.Length > 0) huntResult += " " + string.Join(", ", result.Effects) + ".";
            combatRefresh.Invalidate();
            actionResult = huntResult;
        }
        huntingRefresh.Invalidate();
    }
}
