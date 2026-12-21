using System.Globalization;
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
    private Guid? selectedWorldLocation, editWorldLocation, editWorldChapter;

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
        selectedWorldLocation = editWorldLocation = editWorldChapter = null;
    }

    private void DrawWorldLocations()
    {
        BeginContentCard("WorldGuideLocations", "Locations");
        var locations = worldGuide?.Content.Locations ?? [];
        if (locations.Length == 0)
        {
            if (worldGuideRefresh.Error == null && worldGuide == null) DrawRefreshState(worldGuideRefresh, "Locations");
            else if (worldGuide != null) ImGui.TextDisabled("No locations yet.");
        }
        else
        {
            var selected = Array.Find(locations, location => location.Id == selectedWorldLocation) ?? locations[0];
            foreach (var location in locations)
            {
                if (ImGui.Selectable(WorldEntryLabel(location.Name, location.Id), selected.Id == location.Id))
                {
                    selectedWorldLocation = location.Id;
                    selected = location;
                }
                if (location.Description.Length > 0 && ImGui.IsItemHovered())
                {
                    ImGui.BeginTooltip();
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetFontSize() * 28);
                    ImGui.TextUnformatted(location.Description);
                    ImGui.PopTextWrapPos();
                    ImGui.EndTooltip();
                }
            }
            ImGui.Separator();
            ImGui.TextColored(InventoryGold, selected.Name);
            if (selected.Description.Length > 0) Wrapped(selected.Description);
            if (selected.Address.Length > 0)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
                Wrapped(selected.Address);
                ImGui.PopStyleColor();
            }
        }
        EndContentCard();
    }

    private void DrawWorldStory()
    {
        BeginContentCard("WorldGuideStory", "Season story");
        var chapters = (worldGuide?.Content.Chapters ?? []).Reverse().OrderByDescending(chapter => chapter.PublishedAt).ToArray();
        if (chapters.Length == 0) ImGui.TextDisabled("No chapters published yet.");
        else
        {
            DrawChapter(chapters[0]);
            if (chapters.Length > 1 && ImGui.TreeNode("Earlier chapters"))
            {
                foreach (var chapter in chapters.Skip(1))
                {
                    ImGui.Separator();
                    DrawChapter(chapter);
                }
                ImGui.TreePop();
            }
        }
        EndContentCard();
    }

    private static void DrawChapter(SeasonChapter chapter)
    {
        if (chapter.PublishedAt is { } published)
            ImGui.TextDisabled(published.LocalDateTime.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture));
        ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
        Wrapped(chapter.Title);
        ImGui.PopStyleColor();
        Wrapped(chapter.Body);
    }

    private static string WorldEntryLabel(string name, Guid id) =>
        (string.IsNullOrWhiteSpace(name) ? "Untitled" : name.Replace("##", "# #")) + "###WorldEntry" + id;
}
