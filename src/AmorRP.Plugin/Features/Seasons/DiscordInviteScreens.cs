using System.ComponentModel;
using System.Diagnostics;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private string discordInviteDraft = "", savedDiscordInvite = "";

    private string ActiveDiscordInvite =>
        communities.FirstOrDefault(season => season.SeasonState == "active")?.DiscordInviteUrl ?? "";

    public bool HasDiscordInvite => ActiveDiscordInvite.Length > 0;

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
