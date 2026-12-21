using System.Numerics;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Utility;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly ISharedImmediateTexture discordIcon =
        textures.GetFromManifestResource(typeof(Plugin).Assembly, "AmorRP.Plugin.Assets.Branding.discord.png");
    private string discordInviteDraft = "", savedDiscordInvite = "";
    private readonly LinkCopyFeedback discordLinkCopy = new();
    private const string DiscordInviteCopied = "Discord invite copied. Paste it into your browser.";
    private static string DiscordInviteLabel => Util.IsWine() ? "Copy Discord invite" : "Join Discord";

    private string ActiveDiscordInvite =>
        communities.FirstOrDefault(season => season.SeasonState == "active")?.DiscordInviteUrl ?? "";

    public bool HasDiscordInvite => ActiveDiscordInvite.Length > 0;
    public IDalamudTextureWrap? DiscordIcon() => discordIcon.TryGetWrap(out var icon, out _) ? icon : null;
    internal string DiscordInviteTooltip() => discordLinkCopy.IsVisible ? DiscordInviteCopied : DiscordInviteLabel;
    internal Vector4 DiscordInviteTint(Vector4 normal) => discordLinkCopy.Highlight(normal);

    public void OpenDiscordInvite() => OpenDiscordInvite(ActiveDiscordInvite);

    private void OpenDiscordInvite(string url)
    {
        if (!DiscordInvite.TryNormalize(url, out var invite) || invite.Length == 0) return;
        if (!Util.IsWine() && BrowserLinks.TryOpen(invite)) return;
        if (discordLinkCopy.Copy(invite)) return;
        feedback.AddHistory("Discord", "Could not copy the Discord invite to your clipboard.",
            DateTimeOffset.UtcNow, "", isError: true);
    }

    private float JoinDiscordButtonWidth
    {
        get
        {
            var style = ImGui.GetStyle();
            return style.FramePadding.X * 2 + ImGui.CalcTextSize(DiscordInviteLabel).X
                + (DiscordIcon() == null ? 0 : ImGui.GetTextLineHeight() + style.ItemInnerSpacing.X);
        }
    }

    private void DrawJoinDiscordButton(string invite)
    {
        var label = DiscordInviteLabel;
        var color = DiscordInviteTint(PluginTheme.SelectedButton);
        if (DiscordIcon() is { } icon)
        {
            var style = ImGui.GetStyle();
            var side = ImGui.GetTextLineHeight();
            var height = ImGui.GetFrameHeight();
            var width = JoinDiscordButtonWidth;
            ImGui.PushStyleVar(ImGuiStyleVar.ButtonTextAlign, new Vector2(1, .5f));
            var clicked = UiPanels.TintedButton(label + "###Join Discord", new Vector2(width, height), color);
            ImGui.PopStyleVar();
            var top = ImGui.GetItemRectMin() + new Vector2(style.FramePadding.X, (height - side) / 2);
            ImGui.GetWindowDrawList().AddImage(icon.Handle, top, top + new Vector2(side), Vector2.Zero, Vector2.One,
                ImGui.GetColorU32(ImGuiCol.Text));
            if (clicked) OpenDiscordInvite(invite);
        }
        else if (UiPanels.TintedButton(label + "###Join Discord", Vector2.Zero, color)) OpenDiscordInvite(invite);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(DiscordInviteTooltip());
    }

    private void DrawDiscordInviteEditor()
    {
        if (community is not { } season) return;
        DrawSectionHeading("Discord invite");
        if (discordInviteDraft == savedDiscordInvite)
            discordInviteDraft = savedDiscordInvite = season.DiscordInviteUrl;
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##DiscordInvite", "https://discord.gg/...", ref discordInviteDraft, 257);
        var valid = DiscordInvite.TryNormalize(discordInviteDraft, out var normalized);
        if (!valid) ImGui.TextDisabled("Enter a Discord invite URL.");
        var stale = savedDiscordInvite != season.DiscordInviteUrl;
        if (stale && ImGui.SmallButton("Reload Discord invite"))
            discordInviteDraft = savedDiscordInvite = season.DiscordInviteUrl;
        ImGui.BeginDisabled(!valid || stale || normalized == season.DiscordInviteUrl || SeasonReadOnly);
        if (ActionButton("Save Discord invite"))
            Mutate("PATCH", $"api/v2/seasons/{season.Id}", new SeasonEdit(season.Name, season.Description, normalized),
                ETag("season", season.Id, season.Version), activity: "Save Discord invite");
        ImGui.EndDisabled();
    }
}
