using System.Numerics;
using AmorRP.Contracts.Seasons;
using Dalamud.Bindings.ImGui;
namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private static void BeginHomeCard(string id, float height)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(.055f, .06f, .075f, .94f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 12));
        ImGui.BeginChild(id, new(0, height), true);
    }
    private static void EndHomeCard() { ImGui.EndChild(); ImGui.PopStyleVar(); ImGui.PopStyleColor(); }
    private void DrawHomeOverview()
    {
        var season = community!;
        TickWorldGuide();
        DrawWorldHeader(season);
        if (worldGuideRefresh.Error != null) DrawRefreshState(worldGuideRefresh, "World guide");

        var description = worldGuide?.Content.Description;
        var synopsis = string.IsNullOrWhiteSpace(description) ? season.Description : description;
        if (worldArtwork.HasImage && BeginFormColumns("WorldGuideIntroduction", 37, 1, 1.15f))
        {
            ImGui.TableNextColumn();
            DrawWorldSynopsis(synopsis);
            ImGui.TableNextColumn();
            DrawWorldArtwork();
            ImGui.EndTable();
        }
        else
        {
            DrawWorldSynopsis(synopsis);
            if (worldArtwork.HasImage) DrawWorldArtwork();
        }
        if (worldArtworkRefresh.Error != null) DrawRefreshState(worldArtworkRefresh, "Season artwork");

        var columns = BeginFormColumns("WorldGuideInformation", 39, 1.1f, 1);
        if (columns) ImGui.TableNextColumn();
        DrawWorldLocations();
        if (columns) ImGui.TableNextColumn();
        DrawWorldStory();
        BeginContentCard("WorldGuideAnnouncements", "Announcements");
        DrawAnnouncementPosts();
        EndContentCard();
        if (columns) ImGui.EndTable();
    }

    private void DrawWorldHeader(Season season)
    {
        BeginContentCard("WorldGuideHeader", null);
        var hasInvite = !string.IsNullOrEmpty(season.DiscordInviteUrl);
        var columns = hasInvite && ImGui.GetContentRegionAvail().X >= JoinDiscordButtonWidth + ImGui.GetFontSize() * 13
            && ImGui.BeginTable("SeasonHeading", 2, ImGuiTableFlags.NoPadOuterX);
        if (columns)
        {
            ImGui.TableSetupColumn("Season name", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Discord invite", ImGuiTableColumnFlags.WidthFixed, JoinDiscordButtonWidth + ImGui.GetStyle().FramePadding.X);
            ImGui.TableNextColumn();
        }
        if (logos.HasImage)
        {
            var size = new Vector2(ImGui.GetFrameHeight() * 1.7f);
            var position = ImGui.GetCursorScreenPos();
            ImGui.Dummy(size);
            logos.DrawInBox(position, size);
            ImGui.SameLine();
        }
        ImGui.AlignTextToFramePadding();
        ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
        Wrapped(season.Name);
        ImGui.PopStyleColor();
        if (columns) ImGui.TableNextColumn();
        if (hasInvite) DrawJoinDiscordButton(season.DiscordInviteUrl);
        if (columns) ImGui.EndTable();
        EndContentCard();
    }

    private void DrawWorldSynopsis(string text)
    {
        BeginContentCard("WorldGuideSynopsis", "The world");
        if (string.IsNullOrWhiteSpace(text)) ImGui.TextDisabled("No world description yet.");
        else Wrapped(text);
        EndContentCard();
    }

    private void DrawWorldArtwork()
    {
        var width = ImGui.GetContentRegionAvail().X;
        var size = new Vector2(width, Math.Min(width * .52f, ImGui.GetFontSize() * 14));
        var position = ImGui.GetCursorScreenPos();
        ImGui.Dummy(size);
        worldArtwork.DrawInBox(position, size, cover: true);
    }
    private void DrawCommunityLogo()
    {
        var size = new Vector2(104, 104); var position = ImGui.GetCursorScreenPos();
        ImGui.BeginDisabled(!Owner || WriteBlocked);
        var clicked = logos.HasImage ? ImGui.InvisibleButton("##CommunityLogo", size) : ImGui.Button(Owner ? "Add logo" : "Season logo", size);
        if (logos.HasImage) logos.DrawInBox(position, size);
        if (Owner && !WriteBlocked && ImGui.IsItemHovered())
        { ImGui.SetMouseCursor(ImGuiMouseCursor.Hand); ImGui.GetWindowDrawList().AddRect(position, position + size, ImGui.GetColorU32(ImGuiCol.ButtonHovered)); }
        ImGui.EndDisabled();
        if (Owner && ImGui.BeginPopupContextItem("CommunityLogoActions"))
        {
            ImGui.BeginDisabled(WriteBlocked || community!.LogoAssetId == null);
            if (ImGui.MenuItem("Remove logo")) Mutate("DELETE", $"api/v2/seasons/{community!.Id}/logo", null, ETag("season-logo", community.Id, community.LogoVersion));
            ImGui.EndDisabled(); ImGui.EndPopup();
        }
        if (clicked) PickCommunityLogo();
    }
    private void PickCommunityLogo()
    {
        var communityId = community!.Id; var actor = session!.Character.Id; var uri = origin;
        var etag = ETag("season-logo", communityId, community.LogoVersion);
        files.OpenFileDialog("Season logo", ".png,.jpg,.jpeg,.webp", (ok, path) =>
        {
            if (!ok || community?.Id != communityId || session?.Character.Id != actor || origin != uri || !Owner || WriteBlocked) return;
            Start(async ct =>
            {
                var maximum = serviceLimits?.MaxCommunityLogoBytes ?? 2097152;
                await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true);
                if (file.Length <= 0 || file.Length > maximum) throw new InvalidOperationException($"Choose a PNG, JPG or WebP smaller than {maximum / 1024} KiB.");
                var bytes = new byte[(int)file.Length]; await file.ReadExactlyAsync(bytes, ct);
                return () => QueueUpload($"api/v2/seasons/{communityId}/logo", etag, bytes);
            }, "Reading season logo…");
        });
    }
}
