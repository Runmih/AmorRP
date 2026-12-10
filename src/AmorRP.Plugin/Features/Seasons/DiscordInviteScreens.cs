using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly ISharedImmediateTexture discordIcon =
        textures.GetFromManifestResource(typeof(Plugin).Assembly, "AmorRP.Plugin.Assets.Branding.discord.png");
    private string discordInviteDraft = "", savedDiscordInvite = "";

    private string ActiveDiscordInvite =>
        communities.FirstOrDefault(season => season.SeasonState == "active")?.DiscordInviteUrl ?? "";

    public bool HasDiscordInvite => ActiveDiscordInvite.Length > 0;
    public IDalamudTextureWrap? DiscordIcon() => discordIcon.TryGetWrap(out var icon, out _) ? icon : null;

    public void OpenDiscordInvite()
    {
        if (!DiscordInvite.TryNormalize(ActiveDiscordInvite, out var invite) || invite.Length == 0) return;
        try { Process.Start(new ProcessStartInfo(invite) { UseShellExecute = true }); }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            feedback.AddHistory("Discord", "Could not open the Discord invite in your browser.",
                DateTimeOffset.UtcNow, error.Message, isError: true);
        }
    }

    private void DrawJoinDiscordButton()
    {
        if (!HasDiscordInvite) return;
        const string label = "Join Discord";
        ImGui.PushStyleColor(ImGuiCol.Button, PluginTheme.SelectedButton);
        if (DiscordIcon() is { } icon)
        {
            var style = ImGui.GetStyle();
            var side = ImGui.GetTextLineHeight();
            var height = ImGui.GetFrameHeight();
            var width = side + style.ItemInnerSpacing.X + style.FramePadding.X * 2 + ImGui.CalcTextSize(label).X;
            ImGui.PushStyleVar(ImGuiStyleVar.ButtonTextAlign, new Vector2(1, .5f));
            var clicked = ImGui.Button(label, new Vector2(width, height));
            ImGui.PopStyleVar();
            var top = ImGui.GetItemRectMin() + new Vector2(style.FramePadding.X, (height - side) / 2);
            ImGui.GetWindowDrawList().AddImage(icon.Handle, top, top + new Vector2(side), Vector2.Zero, Vector2.One,
                ImGui.GetColorU32(ImGuiCol.Text));
            if (clicked) OpenDiscordInvite();
        }
        else if (ImGui.Button(label)) OpenDiscordInvite();
        ImGui.PopStyleColor();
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
