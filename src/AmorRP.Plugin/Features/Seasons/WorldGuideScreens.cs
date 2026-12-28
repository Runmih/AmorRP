using AmorRP.Plugin.Services.Ui;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Media;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<SeasonWorldGuide> worldGuideRefresh = new(TimeSpan.FromSeconds(15));
    private readonly BackgroundRefresh<ImageRead> worldArtworkRefresh = new(TimeSpan.FromSeconds(15));
    private readonly SeasonImageCache worldArtwork = new(textures, "season artwork");
    private SeasonWorldGuide? worldGuide;
    private SeasonWorldEdit? worldDraft;
    private string worldArtworkKey = "";
    private Guid? editWorldLocation, editWorldChapter;

    private string WorldGuidePath => $"api/v2/seasons/{community!.Id}/world";

    private void TickWorldGuide()
    {
        if (community is not { } season || session is not { } actor || origin is not { } uri || !serviceCompatible) return;
        var now = DateTimeOffset.UtcNow;
        if (worldGuideRefresh.TryCollect(now, dataGeneration, out var guide)) SetWorldGuide(guide);
        var path = WorldGuidePath;
        var token = actor.AccessToken;
        worldGuideRefresh.Start(now, dataGeneration, requests.Token, ct => client.GetAsync<SeasonWorldGuide>(uri, path, token, ct));

        var asset = worldGuide?.ImageAssetId;
        var key = $"{uri}|{actor.Character.Id}|{season.Id}|{asset}";
        if (key != worldArtworkKey)
        {
            worldArtworkKey = key;
            worldArtworkRefresh.Reset();
            worldArtwork.Clear();
        }
        if (worldArtworkRefresh.TryCollect(now, dataGeneration, out var read) && read.Key == key)
            worldArtwork.Update(key, read.Bytes, read.Custom);
        if (asset.HasValue && !worldArtwork.Matches(key))
            worldArtworkRefresh.Start(now, dataGeneration, requests.Token, async ct => new ImageRead(key,
                await client.GetImageAsync(uri, path + "/image", token, SeasonWorldGuide.MaximumImageBytes, ct), true));
        worldArtwork.Draw();
    }

    private void SetWorldGuide(SeasonWorldGuide guide, SeasonWorldEdit? submitted = null)
    {
        var previous = worldGuide;
        if (previous != null)
        {
            if (previous.Content.Version > guide.Content.Version) guide = guide with { Content = previous.Content };
            if (previous.ImageVersion > guide.ImageVersion)
                guide = guide with { ImageAssetId = previous.ImageAssetId, ImageVersion = previous.ImageVersion };
        }
        if (worldDraft == null || SameWorldContent(worldDraft, previous?.Content) || SameWorldContent(worldDraft, submitted))
            worldDraft = guide.Content;
        worldGuide = guide;
    }

    private static bool SameWorldContent(SeasonWorldEdit? first, SeasonWorldEdit? second) =>
        first == second || first != null && second != null && first.Version == second.Version && first.Description == second.Description
        && first.Locations.SequenceEqual(second.Locations) && first.Chapters.SequenceEqual(second.Chapters);

    private void AcceptWorldGuide(CommandRequest request, CommandResponse response)
    {
        var submitted = request.Operation.Kind == CommandKind.EditSeasonWorld
            ? JsonSerializer.Deserialize<SeasonWorldEdit>(request.Json!, FoundationClient.Json) : null;
        SetWorldGuide(ReadCommand<SeasonWorldGuide>(response.Json), submitted);
        if (request.Operation.Kind is CommandKind.SetSeasonWorldImage or CommandKind.RemoveSeasonWorldImage)
        {
            worldArtwork.Clear();
            worldArtworkKey = "";
        }
        worldGuideRefresh.Invalidate();
    }

    private void ResetWorldGuide()
    {
        worldGuideRefresh.Reset();
        worldArtworkRefresh.Reset();
        worldArtwork.Clear();
        worldArtworkKey = "";
        worldGuide = null;
        worldDraft = null;
        reader = null;
        postFilter = locationFilter = storyFilter = "";
        editWorldLocation = editWorldChapter = null;
    }

    private readonly record struct GuideEntry(Guid Id, string Title, string Subtitle, string? Body, string Tag, bool Unread = false);
    private sealed record GuideReader(string Heading, GuideEntry[] Entries, int Index);
    private GuideReader? reader;
    private bool showReader;
    private uint readerWindow;
    private string postFilter = "", locationFilter = "", storyFilter = "";

    private GuideEntry[] AnnouncementEntries() => announcements.Select(post =>
        new GuideEntry(post.Id, post.Title, post.PublishedAt.LocalDateTime.ToString("d"), null, post.PublishedAt.LocalDateTime.ToString("dd.MM"), post.Unread)).ToArray();

    private void DrawArchives()
    {
        var line = ImGui.GetTextLineHeightWithSpacing();
        var height = Math.Clamp(ImGui.GetContentRegionAvail().Y - 2, line * 10, line * 19);
        if (!BeginFormColumns("WorldGuideInformation", 44, 1, 1, 1)) return;
        ImGui.TableNextColumn();
        DrawArchive("Announcements", AnnouncementEntries(), ref postFilter, height,
            announcementsLoaded ? "No announcements yet." : "Loading announcements…");
        ImGui.TableNextColumn();
        DrawArchive("Locations", (worldGuide?.Content.Locations ?? []).Select(place =>
            new GuideEntry(place.Id, place.Name, place.Address, place.Description, "•")).ToArray(),
            ref locationFilter, height, "No locations yet.");
        ImGui.TableNextColumn();
        var chapters = worldGuide?.Content.Chapters ?? [];
        DrawArchive("Season story", chapters.Reverse()
            .OrderByDescending(chapter => chapter.PublishedAt).Select((chapter, index) =>
                new GuideEntry(chapter.Id, chapter.Title, chapter.PublishedAt?.LocalDateTime.ToString("d") ?? "", chapter.Body, $"Ch. {chapters.Length - index}")).ToArray(),
            ref storyFilter, height, "No chapters published yet.");
        ImGui.EndTable();
    }

    private void DrawArchive(string heading, GuideEntry[] entries, ref string filter, float height, string empty)
    {
        if (UiPanels.BeginSurface(heading, new(0, height), UiPanels.NoScroll))
        {
            var query = filter.Trim();
            var results = query.Length == 0 ? entries : entries.Where(entry =>
                entry.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || entry.Tag.Contains(query, StringComparison.OrdinalIgnoreCase)
                || entry.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase)
                || entry.Body?.Contains(query, StringComparison.OrdinalIgnoreCase) == true).ToArray();
            var count = query.Length == 0 ? $"{entries.Length}" : $"{results.Length} / {entries.Length}";
            var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
            ImGui.TextColored(InventoryGold, heading);
            ImGui.SameLine(right - ImGui.CalcTextSize(count).X);
            ImGui.TextDisabled(count);
            ImGui.Separator();
            ImGui.SetNextItemWidth(-1);
            var changed = ImGui.InputTextWithHint("##Search", "Search " + heading.ToLowerInvariant(), ref filter, 128);
            if (ImGui.BeginChild("Entries", Vector2.Zero))
            {
                if (changed) ImGui.SetScrollY(0);
                if (heading == "Announcements" && announcementError.Length > 0) Wrapped(announcementError);
                if (entries.Length == 0) ImGui.TextDisabled(empty);
                else if (results.Length == 0) ImGui.TextDisabled("No matches.");
                DrawGuideRows(heading, results);
            }
            ImGui.EndChild();
        }
        UiPanels.EndSurface();
    }

    private void DrawGuideRows(string heading, GuideEntry[] entries)
    {
        var line = ImGui.GetTextLineHeightWithSpacing();
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            ImGui.PushID(entry.Id.ToString());
            var position = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X - ImGui.GetFontSize();
            if (ImGui.Selectable("##Entry", false, ImGuiSelectableFlags.None, new(0, line * 1.4f)))
                ReadEntry(new(heading, entries, i));
            if (ImGui.IsItemVisible())
            {
                if (entry.Unread) AmorRP.Plugin.Features.Shell.NotificationBadge.Draw(announcement: true);
                var draw = ImGui.GetWindowDrawList();
                var tag = entry.Tag;
                var gold = ImGui.GetColorU32(InventoryGold);
                position.Y += line * .2f;
                var offset = ImGui.CalcTextSize(tag).X + ImGui.GetStyle().ItemSpacing.X;
                draw.AddText(position, gold, tag);
                draw.AddText(position + new Vector2(offset, 0), ImGui.GetColorU32(ImGuiCol.Text),
                    FitGuideLine(entry.Title, width - offset));
                if (!entry.Unread) draw.AddText(position + new Vector2(width, 0), gold, "›");
                if (ImGui.IsItemHovered())
                    UiTooltip.Show(heading == "Locations" && entry.Body?.Length > 0 ? entry.Body : entry.Title);
            }
            ImGui.PopID();
            ImGui.Separator();
        }
    }

    private static string FitGuideLine(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width) return text;
        var boundaries = StringInfo.ParseCombiningCharacters(text);
        var count = boundaries.Length;
        while (count > 1 && ImGui.CalcTextSize(text[..boundaries[count - 1]] + "…").X > width) count--;
        return count == 0 ? "" : text[..boundaries[count - 1]] + "…";
    }

    private void ReadEntry(GuideReader selection)
    {
        var entry = selection.Entries[selection.Index];
        if (entry.Body == null) OpenAnnouncement(entry.Id, selection);
        else ShowEntry(selection);
    }

    private void ShowEntry(GuideReader selection)
    {
        showReader = reader == null;
        reader = selection;
    }

    private void DrawGuideReader()
    {
        if (reader is not { } current) return;
        var popup = current.Heading + "###GuideReader";
        if (showReader)
        {
            readerWindow = ImGui.GetID(popup);
            ImGui.OpenPopup(popup);
            showReader = false;
        }
        if (readerWindow != ImGui.GetID(popup)) return;
        var size = Vector2.Min(new(660, 460), ImGui.GetWindowSize() * .9f);
        ImGui.SetNextWindowSize(size);
        if (!ImGui.BeginPopupModal(popup, ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse))
        {
            reader = null;
            return;
        }
        var entry = current.Entries[current.Index];
        ImGui.BeginChild("Body" + entry.Id, new(0, -ImGui.GetFrameHeightWithSpacing()), true);
        ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
        Wrapped(entry.Title);
        ImGui.PopStyleColor();
        if (entry.Subtitle.Length > 0) Wrapped(entry.Subtitle);
        ImGui.Separator();
        Wrapped(entry.Body ?? "");
        ImGui.EndChild();
        ImGui.BeginDisabled(Busy || current.Index == 0);
        if (ImGui.Button("Previous")) ReadEntry(current with { Index = current.Index - 1 });
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.TextDisabled($"{current.Index + 1} / {current.Entries.Length}");
        ImGui.SameLine();
        ImGui.BeginDisabled(Busy || current.Index + 1 == current.Entries.Length);
        if (ImGui.Button("Next")) ReadEntry(current with { Index = current.Index + 1 });
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(Busy);
        if (ImGui.Button("Close")) { ImGui.CloseCurrentPopup(); reader = null; }
        ImGui.EndDisabled();
        ImGui.EndPopup();
    }

    private static string WorldEntryLabel(string name, Guid id) =>
        (string.IsNullOrWhiteSpace(name) ? "Untitled" : name.Replace("##", "# #")) + "###WorldEntry" + id;
}
