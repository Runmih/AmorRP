using System.Numerics;
using AmorRP.Plugin.Services.Ui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly Stack<UiPanels.CardFrame> contentCards = new();

    private static void DrawSectionHeading(string title) => UiPanels.Heading(title);

    private static bool BeginFormColumns(string id, float minimumWidthInFonts, params ReadOnlySpan<float> weights) =>
        UiPanels.BeginColumns(id, minimumWidthInFonts, weights);

    private static void BeginCharacterPanel(string id, float height) => UiPanels.BeginSurface(id, new(0, height));

    private static void EndCharacterPanel() => UiPanels.EndSurface();

    private void BeginContentCard(string id, string? title) => contentCards.Push(UiPanels.BeginCard(id, title));

    private void EndContentCard(Vector4? outline = null) => UiPanels.EndCard(contentCards.Pop(), outline);
}
