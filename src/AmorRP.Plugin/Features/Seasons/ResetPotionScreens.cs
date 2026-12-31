using System.Globalization;
using AmorRP.Contracts.Combat;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<ResetPotionProduct> resetPotionRefresh = new(TimeSpan.FromSeconds(15));
    private ResetPotionProduct? resetPotion;
    private string resetPrice = "", resetName = "", resetDescription = "";
    private bool resetListed;
    private int resetLimit;

    private string ResetPotionPath => ShopPath + "/reset-potion";

    private void AcceptResetPotion(ResetPotionProduct product)
    {
        if (resetPotion?.Version != product.Version)
        {
            resetName = product.Name ?? "Character Reset Potion";
            resetDescription = product.Description;
            resetListed = product.Listed;
            resetPrice = product.Price.ToString(CultureInfo.InvariantCulture);
            resetLimit = product.PerCharacterLimit;
        }
        resetPotion = product;
    }

    private void RefreshResetPotion(DateTimeOffset now)
    {
        if (resetPotionRefresh.TryCollect(now, dataGeneration, out var listing)) AcceptResetPotion(listing);
        var uri = origin!;
        var token = session!.AccessToken;
        var path = ResetPotionPath;
        resetPotionRefresh.Start(now, dataGeneration, requests.Token,
            ct => client.GetAsync<ResetPotionProduct>(uri, path, token, ct));
        DrawRefreshState(resetPotionRefresh, "Character Reset Potion");
    }

    private void DrawResetPotionSettings()
    {
        if (resetPotion is not { } product) return;
        ImGui.TextUnformatted("Product name");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputText("##ProductName", ref resetName, 361);
        ImGui.TextUnformatted("Description");
        ImGui.InputTextMultiline("##ProductDescription", ref resetDescription, 4801, new(-1, ImGui.GetTextLineHeightWithSpacing() * 4));
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 8);
        ImGui.InputText("Price", ref resetPrice, 21, ImGuiInputTextFlags.CharsDecimal);
        ImGui.TextUnformatted("Seasonal limit per character (0 = unlimited)");
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 8);
        if (ImGui.InputInt("##Purchases per character this season", ref resetLimit)) resetLimit = Math.Clamp(resetLimit, 0, 1000);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Set 0 for unlimited purchases.");
        ImGui.Checkbox("Listed in shop", ref resetListed);
        var validText = resetName.Trim().Length is > 0 and <= 90 && resetDescription.Length <= 1200;
        if (!validText) Wrapped("Enter a name of 1–90 characters and a description of up to 1200 characters.");
        var valid = long.TryParse(resetPrice, NumberStyles.None, CultureInfo.InvariantCulture, out var price) && price > 0;
        ImGui.BeginDisabled(!valid || !validText || (price == product.Price && resetLimit == product.PerCharacterLimit
            && resetName == product.Name && resetDescription == product.Description && resetListed == product.Listed));
        if (ActionButton("Save reset potion settings"))
            Mutate("PUT", ResetPotionPath, new ResetPotionSettings(product.Version, price, resetLimit, resetName, resetDescription, resetListed));
        ImGui.EndDisabled();
        ImGui.Separator();
    }
}
