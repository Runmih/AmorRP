using AmorRP.Plugin.Services.Ui;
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
        if (worldGuideRefresh.Error != null) DrawRefreshState(worldGuideRefresh, "World guide");
        var description = worldGuide?.Content.Description;
        DrawIntroduction(string.IsNullOrWhiteSpace(description) ? season.Description : description);
        if (worldArtworkRefresh.Error != null) DrawRefreshState(worldArtworkRefresh, "Season artwork");
        DrawArchives();
    }

    internal void DrawWorldHeader(float height)
    {
        if (height > ImGui.GetFrameHeight())
        {
            ImGui.SameLine();
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (height - ImGui.GetTextLineHeight()) / 2);
            ImGui.TextColored(InventoryGold, "HOME");
        }
        if (community is not { } season || (requestedCommunityPage ?? activeCommunityPage) != CommunityBrowserPage.Overview) return;
        var invite = !string.IsNullOrEmpty(season.DiscordInviteUrl);
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var size = new Vector2(ImGui.GetFrameHeight());
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        var available = right - (ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X) - gap;
        var button = invite ? JoinDiscordButtonWidth : 0;
        var name = ImGui.CalcTextSize(season.Name).X + (invite ? gap : 0);
        var showName = name + button <= available;
        var logo = logos.HasImage && name + button + size.X + gap <= available;
        if (!showName && (!invite || button > available)) return;
        ImGui.SameLine(right - button - (showName ? name : 0) - (logo ? size.X + gap : 0));
        var y = height > size.Y ? (height - size.Y) / 2 : ImGui.GetCursorPosY();
        if (logo)
        {
            ImGui.SetCursorPosY(y);
            logos.DrawInBox(ImGui.GetCursorScreenPos(), size);
            ImGui.Dummy(size);
            ImGui.SameLine();
        }
        if (showName)
        {
            ImGui.SetCursorPosY(y + ImGui.GetStyle().FramePadding.Y);
            ImGui.TextColored(InventoryGold, season.Name);
            if (invite) ImGui.SameLine();
        }
        if (invite)
        {
            ImGui.SetCursorPosY(y);
            DrawJoinDiscordButton(season.DiscordInviteUrl);
        }
    }

    private void DrawIntroduction(string text)
    {
        var font = ImGui.GetFontSize();
        var width = Math.Max(1, ImGui.GetContentRegionAvail().X - font * 1.3f);
        var stacked = width < font * 44;
        var gap = ImGui.GetStyle().ItemSpacing;
        var imageWidth = stacked ? width : (width - gap.X) * .55f;
        var imageHeight = worldArtwork.HasImage ? Math.Min(imageWidth / worldArtwork.AspectRatio, font * 22) : 0;
        var beside = !stacked && worldArtwork.HasImage;
        var height = beside ? Math.Max(imageHeight, font * 10) : font * 9;
        var total = height + (stacked && worldArtwork.HasImage ? imageHeight + gap.Y : 0);
        if (UiPanels.BeginSurface("WorldGuideIntroduction", new(0, total + font * 1.3f + 2), UiPanels.NoScroll))
        {
            if (worldArtwork.HasImage)
            {
                DrawWorldArtwork(new(imageWidth, beside ? height : imageHeight));
                if (beside) ImGui.SameLine();
            }
            if (ImGui.BeginChild("Synopsis", new(0, height)))
            {
                var lines = text.Trim().Split('\n', 2);
                var body = lines.Length > 1 ? lines[1].Trim() : "";
                var wrap = Math.Max(1, ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ScrollbarSize);
                var measured = ImGui.CalcTextSize(lines[0], false, wrap / 1.2f).Y * 1.2f
                    + (body.Length == 0 ? 0 : ImGui.CalcTextSize(body, false, wrap).Y + gap.Y);
                ImGui.SetCursorPosY(Math.Max(0, (height - measured) / 2));
                if (lines[0].Length == 0) ImGui.TextDisabled("No world description yet.");
                else
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
                    ImGui.SetWindowFontScale(1.2f);
                    Wrapped(lines[0]);
                    ImGui.SetWindowFontScale(1);
                    ImGui.PopStyleColor();
                    var last = body.LastIndexOf("\n\n", StringComparison.Ordinal);
                    if (last > 0 && body.Length - last < 80)
                    {
                        Wrapped(body[..last]);
                        ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
                        Wrapped(body[(last + 2)..]);
                        ImGui.PopStyleColor();
                    }
                    else if (body.Length > 0) Wrapped(body);
                }
            }
            ImGui.EndChild();
        }
        UiPanels.EndSurface();
    }

    private void DrawWorldArtwork()
    {
        var width = ImGui.GetContentRegionAvail().X;
        DrawWorldArtwork(new(width, Math.Min(width / worldArtwork.AspectRatio, ImGui.GetFontSize() * 14)));
    }

    private void DrawWorldArtwork(Vector2 size)
    {
        var position = ImGui.GetCursorScreenPos();
        ImGui.Dummy(size);
        worldArtwork.DrawInBox(position, size);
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
