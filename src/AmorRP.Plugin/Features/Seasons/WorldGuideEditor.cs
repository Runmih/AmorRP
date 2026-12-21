using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private void DrawWorldGuideEditor()
    {
        TickWorldGuide();
        DrawRefreshState(worldGuideRefresh, "World guide");
        if (worldGuide is not { } guide || worldDraft is not { } draft) return;
        var stale = guide.Content.Version != draft.Version;
        if (stale)
        {
            Wrapped("The World guide changed elsewhere.");
            if (ImGui.Button("Reload World guide")) worldDraft = draft = guide.Content;
        }
        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly || stale);
        if (ImGui.BeginTabBar("WorldGuideEditTabs"))
        {
            if (ImGui.BeginTabItem("The world"))
            {
                BeginContentCard("WorldGuideTextEditor", "World description");
                var description = draft.Description;
                WrappedInput("##WorldGuideDescription", ref description, 32768, new(-1, ImGui.GetTextLineHeightWithSpacing() * 8),
                    maximumCharacters: SeasonWorldEdit.MaximumDescription);
                draft = draft with { Description = description };
                if (description.Length == 0) ImGui.TextDisabled("The season profile description appears here until you add a world description.");
                EndContentCard();
                DrawWorldArtworkEditor(guide);
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Locations"))
            {
                draft = DrawWorldLocationEditor(draft);
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Season story"))
            {
                draft = DrawWorldChapterEditor(draft);
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }
        worldDraft = draft;
        var error = WorldDraftError(draft);
        if (error != null) Wrapped(error);
        ImGui.BeginDisabled(error != null || SameWorldContent(draft, guide.Content));
        var newChapter = draft.Chapters.Any(chapter => chapter.PublishedAt == null);
        if (ActionButton(newChapter ? "Save and publish##WorldGuide" : "Save World guide##WorldGuide"))
            Mutate("PUT", WorldGuidePath, draft, activity: "Save World guide");
        ImGui.EndDisabled();
        ImGui.EndDisabled();
    }

    private SeasonWorldEdit DrawWorldLocationEditor(SeasonWorldEdit guide)
    {
        BeginContentCard("WorldGuideLocationEditor", "Locations");
        var locations = guide.Locations;
        ImGui.BeginDisabled(locations.Length >= SeasonWorldEdit.MaximumLocations);
        if (ImGui.Button("+ New location"))
        {
            var location = new SeasonLocation(Guid.NewGuid(), "", "", "");
            locations = [.. locations, location];
            editWorldLocation = location.Id;
        }
        ImGui.EndDisabled();
        var index = DrawWorldEntryPicker("##WorldLocation", locations, location => location.Id, location => location.Name, ref editWorldLocation);
        if (index >= 0)
        {
            var location = locations[index];
            ImGui.PushID(location.Id.ToString("N"));
            var name = location.Name;
            var description = location.Description;
            var address = location.Address;
            FieldLabel("Name");
            LimitedInput("##WorldLocationName", ref name, SeasonWorldEdit.MaximumTitle);
            FieldLabel("Description");
            WrappedInput("##WorldLocationDescription", ref description, 8192, new(-1, ImGui.GetTextLineHeightWithSpacing() * 5),
                maximumCharacters: SeasonWorldEdit.MaximumLocationDescription);
            FieldLabel("Address or directions");
            LimitedInput("##WorldLocationAddress", ref address, SeasonWorldEdit.MaximumAddress);
            if (ImGui.SmallButton("Remove location")) locations = locations.Where(row => row.Id != location.Id).ToArray();
            else if (location.Name != name || location.Description != description || location.Address != address)
            {
                locations = locations.ToArray();
                locations[index] = location with { Name = name, Description = description, Address = address };
            }
            ImGui.PopID();
        }
        EndContentCard();
        return guide with { Locations = locations };
    }

    private SeasonWorldEdit DrawWorldChapterEditor(SeasonWorldEdit guide)
    {
        BeginContentCard("WorldGuideChapterEditor", "Season story");
        var chapters = guide.Chapters;
        ImGui.BeginDisabled(chapters.Length >= SeasonWorldEdit.MaximumChapters);
        if (ImGui.Button("+ New chapter"))
        {
            var chapter = new SeasonChapter(Guid.NewGuid(), "", "");
            chapters = [.. chapters, chapter];
            editWorldChapter = chapter.Id;
        }
        ImGui.EndDisabled();
        var index = DrawWorldEntryPicker("##WorldChapter", chapters, chapter => chapter.Id, chapter => chapter.Title, ref editWorldChapter);
        if (index >= 0)
        {
            var chapter = chapters[index];
            ImGui.PushID(chapter.Id.ToString("N"));
            var title = chapter.Title;
            var body = chapter.Body;
            FieldLabel("Title");
            LimitedInput("##WorldChapterTitle", ref title, SeasonWorldEdit.MaximumTitle);
            FieldLabel("What happened");
            WrappedInput("##WorldChapterBody", ref body, 32768, new(-1, ImGui.GetTextLineHeightWithSpacing() * 8),
                maximumCharacters: SeasonWorldEdit.MaximumChapterBody);
            if (ImGui.SmallButton("Remove chapter")) chapters = chapters.Where(row => row.Id != chapter.Id).ToArray();
            else if (chapter.Title != title || chapter.Body != body)
            {
                chapters = chapters.ToArray();
                chapters[index] = chapter with { Title = title, Body = body };
            }
            ImGui.PopID();
        }
        EndContentCard();
        return guide with { Chapters = chapters };
    }

    private static int DrawWorldEntryPicker<T>(string label, T[] entries, Func<T, Guid> id, Func<T, string> name, ref Guid? selected)
    {
        if (entries.Length == 0) return -1;
        var key = selected;
        var index = Math.Max(0, Array.FindIndex(entries, entry => id(entry) == key));
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo(label, string.IsNullOrWhiteSpace(name(entries[index])) ? "Untitled" : name(entries[index])))
        {
            for (var i = 0; i < entries.Length; i++)
                if (ImGui.Selectable(WorldEntryLabel(name(entries[i]), id(entries[i])), i == index)) index = i;
            ImGui.EndCombo();
        }
        selected = id(entries[index]);
        return index;
    }

    private void DrawWorldArtworkEditor(SeasonWorldGuide guide)
    {
        BeginContentCard("WorldGuideArtworkEditor", "Season artwork");
        if (worldArtwork.HasImage) DrawWorldArtwork();
        else if (guide.ImageAssetId != null) DrawRefreshState(worldArtworkRefresh, "Season artwork");
        var seasonId = community!.Id;
        var actorId = session!.Character.Id;
        var uri = origin;
        var endpoint = WorldGuidePath + "/image";
        var etag = ETag("world-image", seasonId, guide.ImageVersion);
        if (ActionButton(guide.ImageAssetId == null ? "Add artwork…" : "Replace artwork…"))
            files.OpenFileDialog("Season artwork", ".png,.jpg,.jpeg,.webp", (accepted, path) =>
            {
                if (!accepted || seasonId != community?.Id || actorId != session?.Character.Id || origin != uri
                    || !CanGeneralModerate || SeasonReadOnly || WriteBlocked) return;
                Start(async ct =>
                {
                    await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true);
                    if (file.Length is <= 0 or > SeasonWorldGuide.MaximumImageBytes)
                        throw new InvalidOperationException("Choose a PNG, JPG or WebP up to 2 MiB.");
                    var bytes = new byte[(int)file.Length];
                    await file.ReadExactlyAsync(bytes, ct);
                    return () => QueueUpload(endpoint, etag, bytes);
                }, "Reading season artwork…");
            });
        if (guide.ImageAssetId != null)
        {
            ImGui.SameLine();
            if (ActionButton("Remove artwork")) Mutate("DELETE", endpoint, null, etag, activity: "Remove season artwork");
        }
        EndContentCard();
    }

    private static string? WorldDraftError(SeasonWorldEdit draft)
    {
        if (PlainText.Error(draft.Description, SeasonWorldEdit.MaximumDescription, multiline: true, required: false) is { } error) return error;
        foreach (var location in draft.Locations)
            if (PlainText.Error(location.Name, SeasonWorldEdit.MaximumTitle) != null
                || PlainText.Error(location.Description, SeasonWorldEdit.MaximumLocationDescription, multiline: true, required: false) != null
                || PlainText.Error(location.Address, SeasonWorldEdit.MaximumAddress, required: false) != null)
                return "Give each location a name and check its description and address.";
        foreach (var chapter in draft.Chapters)
            if (PlainText.Error(chapter.Title, SeasonWorldEdit.MaximumTitle) != null
                || PlainText.Error(chapter.Body, SeasonWorldEdit.MaximumChapterBody, multiline: true) != null)
                return "Give each chapter a title and story text.";
        return null;
    }
}
