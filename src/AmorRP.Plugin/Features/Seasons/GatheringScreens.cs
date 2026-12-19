using AmorRP.Contracts.Inventory;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<GatheringSettings> gatheringRefresh = new(TimeSpan.FromSeconds(20));
    private GatheringSettings? gathering;
    private int gatherQuantity = 1, alchemySupplyCost = 1, alchemySupplyBonus = 1, cookingSupplyCost = 1, cookingSupplyBonus = 1;
    private GatheringSettingsEdit? savedGatheringDraft;
    private bool configureSupplies;
    private GatheringSettingsEdit GatheringDraft => new(savedGatheringDraft!.ExpectedVersion,
        alchemySupplyCost, alchemySupplyBonus, cookingSupplyCost, cookingSupplyBonus);
    private bool GatheringEdited => savedGatheringDraft != null && (configureSupplies || savedGatheringDraft != GatheringDraft);
    private string gatheringFeedback = "";
    private bool CanGather => Owner || community?.MyCapabilities.Contains(CraftingTypes.GatherPermission) == true;
    private string GatheringPath => $"api/v2/seasons/{community!.Id}/gathering";

    private void ClearGathering()
    {
        gatheringRefresh.Reset();
        gathering = null;
        savedGatheringDraft = null;
        configureSupplies = false;
        gatherQuantity = 1;
        gatheringFeedback = "";
        ResetHunting();
    }

    private void ReadGathering()
    {
        var now = DateTimeOffset.UtcNow;
        if (gatheringRefresh.TryCollect(now, dataGeneration, out var result))
        {
            gathering = result;
            if (!GatheringEdited) LoadGatheringDraft(result);
        }
        if (origin is { } uri && session is { } actor && !SessionRenewalInProgress)
        {
            var path = GatheringPath;
            gatheringRefresh.Start(now, dataGeneration, requests.Token,
                ct => client.GetAsync<GatheringSettings>(uri, path, actor.AccessToken, ct));
        }
    }

    private void DrawGathering()
    {
        ReadGathering();
        DrawRefreshState(gatheringRefresh, "Gathering");
        if (gatheringFeedback.Length > 0) Wrapped(gatheringFeedback);
        if (gathering == null) return;
        if (gathering.Packages.Length == 0)
        {
            Wrapped("The season owner can configure supply packages in Season Management → Gathering & Hunting.");
            return;
        }
        var allowance = CurrentResource("gathering_points", DateTimeOffset.UtcNow);
        if (allowance == null) return;
        ImGui.InputInt("Quantity", ref gatherQuantity);
        foreach (var pack in gathering.Packages)
        {
            ImGui.PushID(pack.TypeId);
            var total = (long)gatherQuantity * pack.Cost;
            Wrapped($"{pack.Name} · {pack.Cost} gathering points each · grants {pack.BonusPoints} crafting points");
            var valid = gatherQuantity > 0 && gatherQuantity <= (serviceLimits?.MaxCreationQuantity ?? 100) && total <= allowance.Remaining;
            ImGui.BeginDisabled(!valid);
            if (ActionButton("Gather " + pack.Name))
                Mutate("POST", GatheringPath + "/packages", new GatherSupplies(pack.TypeId, pack.Revision, gatherQuantity));
            ImGui.EndDisabled();
            ImGui.PopID();
        }
    }

    private void LoadGatheringDraft(GatheringSettings settings)
    {
        var alchemy = settings.Packages.FirstOrDefault(pack => pack.TypeId == CraftingTypes.AlchemySupplies);
        var cooking = settings.Packages.FirstOrDefault(pack => pack.TypeId == CraftingTypes.CookingSupplies);
        alchemySupplyCost = alchemy?.Cost ?? 1;
        alchemySupplyBonus = alchemy?.BonusPoints ?? 1;
        cookingSupplyCost = cooking?.Cost ?? 1;
        cookingSupplyBonus = cooking?.BonusPoints ?? 1;
        savedGatheringDraft = new(settings.Version, alchemySupplyCost, alchemySupplyBonus, cookingSupplyCost, cookingSupplyBonus);
        configureSupplies = false;
    }

    private bool ValidGatheringDraft(int max) => new[] { alchemySupplyCost, alchemySupplyBonus, cookingSupplyCost, cookingSupplyBonus }.All(x => x > 0 && x <= max);

    private void DrawGatheringSettings()
    {
        ReadGathering();
        DrawRefreshState(gatheringRefresh, "Gathering");
        if (gathering == null || savedGatheringDraft == null) return;
        var stale = gathering.Version != savedGatheringDraft.ExpectedVersion;
        if (stale && ImGui.Button("Reload saved supply settings")) LoadGatheringDraft(gathering);
        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly || stale);
        if (gathering.Packages.Length == 0)
            ImGui.Checkbox("Configure supply packages", ref configureSupplies);
        ImGui.InputInt("Alchemy Supplies cost", ref alchemySupplyCost);
        ImGui.InputInt("Alchemy Supplies bonus", ref alchemySupplyBonus);
        ImGui.InputInt("Cooking Supplies cost", ref cookingSupplyCost);
        ImGui.InputInt("Cooking Supplies bonus", ref cookingSupplyBonus);
        var max = serviceLimits?.MaxWeeklyPotionPoints ?? 1000000;
        ImGui.BeginDisabled(!GatheringEdited || !ValidGatheringDraft(max));
        if (ActionButton("Save supply packages")) Mutate("PUT", GatheringPath, GatheringDraft);
        ImGui.EndDisabled();
        ImGui.EndDisabled();
    }

    private void DrawSupplyUseButton(HoldingDetails detail)
    {
        ImGui.PushID(detail.Holding.Id.ToString());
        ImGui.BeginDisabled(!(CanCraftPotions || CanCraftCooking || CanBlacksmith) || detail.Holding.Available == 0);
        if (ActionButton("Use")) ImGui.OpenPopup("UseSupplyPackage");
        ImGui.EndDisabled();
        if (UiPanels.BeginDismissiblePopup("UseSupplyPackage", 24, 15))
        {
            DrawSectionHeading("Choose a crafting resource");
            if (CanCraftPotions && ActionButton("Alchemy")) ApplySupplyChoice(detail.Holding, "potion");
            if (CanCraftCooking && ActionButton("Cooking")) ApplySupplyChoice(detail.Holding, "meal");
            if (CanBlacksmith && ActionButton("Blacksmithing")) ApplySupplyChoice(detail.Holding, "weapon");
            ImGui.EndPopup();
        }
        ImGui.PopID();
    }

    private static string? SupplyTarget(string quota) => quota switch
    {
        "potion_points" => "potion",
        "cooking_points" => "meal",
        AmorRP.Core.Combat.CombatRules.BlacksmithingQuota => "weapon",
        _ => null
    };

    private void ApplySupplyChoice(Holding holding, string craftingType)
    {
        UseSupply(holding, craftingType);
        ImGui.CloseCurrentPopup();
    }

    private void UseSupply(Holding holding, string craftingType)
    {
        if (WriteBlocked || SeasonReadOnly || holding.Available < 1 || !CraftingTypes.IsSupply(holding.TypeId)) return;
        Mutate("POST", $"api/v2/seasons/{community!.Id}/inventory/{holding.Id}/use-supplies",
            new UseSupplies(holding.Version, craftingType));
    }

    private void ApplyGatheringSuccess(CommandRequest request, string json)
    {
        if (request.Operation.Kind is CommandKind.SaveHuntingSettings or CommandKind.StartHunt)
        {
            ApplyHuntSuccess(request.Operation.Kind, json);
            return;
        }
        if (request.Operation.Kind == CommandKind.SaveGatheringSettings)
        {
            gathering = ReadCommand<GatheringSettings>(json);
            LoadGatheringDraft(gathering);
            gatheringFeedback = "Gathering settings saved.";
        }
        else
        {
            var result = ReadCommand<ProductionResult>(json);
            if (quotas != null)
                quotas = quotas with { Items = quotas.Items.Where(x => x.Kind != result.Quota.Kind).Append(result.Quota).ToArray() };
            var use = request.Operation.Kind == CommandKind.UseSupplies;
            gatheringFeedback = use ? "" : $"Received {result.Holding.Name}.";
            if (details?.Holding.Id == result.Holding.Id) details = details with { Holding = result.Holding };
            if (use) ApplyCharacterInventoryChange(result.Holding);
            actionResult = use ? $"Supply pack used. {result.Quota.Remaining:N0} crafting points available." : gatheringFeedback;
        }
        gatheringRefresh.Invalidate();
    }
}
