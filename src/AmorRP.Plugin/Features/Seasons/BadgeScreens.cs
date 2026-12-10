using System.Numerics;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Media;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<BadgeSettings> badgeSettingsRefresh = new(TimeSpan.FromSeconds(20));
    private readonly BackgroundRefresh<BadgeDesign[]> badgeDesignRefresh = new(TimeSpan.FromSeconds(20));
    private readonly BackgroundRefresh<BadgeCollection> badgeCollectionRefresh = new(TimeSpan.FromSeconds(20));
    private readonly Dictionary<Guid, BadgeImage> badgeImages = [];
    private BadgeDesign[] badgeDesigns = [];
    private BadgeCollection badges = new([], null);
    private BadgeSettings? badgeSettings;
    private Guid? badgeCollectionCharacter;
    private Guid? badgeToGive;
    private int badgeLimit;
    private string badgeTitle = "", badgeText = "", badgeFile = "";
    private byte[]? badgeImage;
    private string BadgePath => $"api/v2/seasons/{community!.Id}/badges";

    private sealed record BadgeImage(SeasonImageCache Texture, BackgroundRefresh<byte[]> Download) : IDisposable
    {
        public long LastUsed { get; set; }
        public void Dispose() { Download.Dispose(); Texture.Dispose(); }
    }
    private long badgeImageUse;

    private void ResetBadges()
    {
        badgeSettingsRefresh.Reset(); badgeDesignRefresh.Reset(); badgeCollectionRefresh.Reset();
        badgeDesigns = []; badges = new([], null); badgeSettings = null;
        badgeCollectionCharacter = badgeToGive = null;
        badgeTitle = badgeText = badgeFile = ""; badgeImage = null;
        foreach (var image in badgeImages.Values) image.Dispose();
        badgeImages.Clear();
    }

    private void ReadBadgeSettings()
    {
        var now = DateTimeOffset.UtcNow;
        if (badgeSettingsRefresh.TryCollect(now, dataGeneration, out var setting))
        {
            if (badgeSettings?.Version != setting.Version) badgeLimit = setting.Limit;
            badgeSettings = setting;
        }
        if (session is not { } actor || origin is not { } uri || community == null || !serviceCompatible) return;
        var path = BadgePath + "/settings";
        badgeSettingsRefresh.Start(now, dataGeneration, requests.Token, ct => client.GetAsync<BadgeSettings>(uri, path, actor.AccessToken, ct));
    }

    private void ReadBadgeDesigns()
    {
        var now = DateTimeOffset.UtcNow;
        if (badgeDesignRefresh.TryCollect(now, dataGeneration, out var designs)) badgeDesigns = designs;
        if (session is not { } actor || origin is not { } uri || community == null || !serviceCompatible) return;
        var path = BadgePath + "/designs";
        badgeDesignRefresh.Start(now, dataGeneration, requests.Token, ct => client.GetAsync<BadgeDesign[]>(uri, path, actor.AccessToken, ct));
    }

    private void DrawBadgeWorkspace()
    {
        if (session == null || !ImGui.BeginTabBar("CharacterBadges")) return;
        if (ImGui.BeginTabItem("Collection"))
        {
            DrawBadgeCollection(session.Character.Id);
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("My designs"))
        {
            ReadBadgeSettings(); ReadBadgeDesigns();
            DrawRefreshState(badgeDesignRefresh, "Badge designs");
            DrawRefreshState(badgeSettingsRefresh, "Badge settings");
            if (badgeSettings is { } setting && badgeDesignRefresh.HasLoaded)
                ImGui.TextDisabled($"{badgeDesigns.Length} / {setting.Limit} lifetime designs");
            if (!SeasonReadOnly && badgeSettings is { } available && badgeDesignRefresh.HasLoaded
                && badgeDesigns.Length < available.Limit && ImGui.CollapsingHeader("Create badge design", ImGuiTreeNodeFlags.DefaultOpen))
                DrawBadgeCreator();
            if (badgeDesigns.Length > 0)
            {
                DrawSectionHeading("Your designs");
                ImGui.TextDisabled("Choose a character under Home → Members to give them a badge.");
                DrawBadgeCards(badgeDesigns);
            }
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private void DrawBadgeCreator()
    {
        ImGui.InputTextWithHint("##BadgeTitle", "Title", ref badgeTitle, BadgeCreate.MaximumTitle * 4 + 1);
        ImGui.InputTextMultiline("##BadgeText", ref badgeText, BadgeCreate.MaximumText * 4 + 1, new(-1, ImGui.GetTextLineHeightWithSpacing() * 3));
        if (ImGui.Button(badgeFile.Length == 0 ? "Choose badge image" : "Change badge image")) PickBadgeImage();
        if (badgeFile.Length > 0) { ImGui.SameLine(); Wrapped(badgeFile); }
        ImGui.BeginDisabled(badgeImage == null || badgeTitle.Length > BadgeCreate.MaximumTitle || badgeText.Length > BadgeCreate.MaximumText
            || PlainText.Error(badgeTitle, BadgeCreate.MaximumTitle) != null || PlainText.Error(badgeText, BadgeCreate.MaximumText, multiline: true, required: false) != null);
        if (ActionButton("Create design"))
            Mutate("POST", BadgePath + "/designs", new BadgeCreate(badgeTitle, badgeText, badgeImage!), activity: "Create badge design");
        ImGui.EndDisabled();
    }

    private void PickBadgeImage()
    {
        var generation = dataGeneration;
        files.OpenFileDialog("Badge image", ".png,.jpg,.jpeg,.webp", (ok, path) =>
        {
            if (!ok || generation != dataGeneration) return;
            Start(async ct =>
            {
                await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true);
                if (file.Length is <= 0 or > BadgeCreate.MaximumImageBytes)
                    throw new InvalidOperationException("Choose a PNG, JPG or WebP file up to 256 KiB.");
                var bytes = new byte[(int)file.Length];
                await file.ReadExactlyAsync(bytes, ct);
                return () =>
                {
                    if (generation != dataGeneration) return;
                    badgeImage = bytes;
                    badgeFile = Path.GetFileName(path);
                };
            }, "Reading badge image…");
        });
    }

    private void DrawMemberBadges(Guid target)
    {
        if (!ImGui.CollapsingHeader("Badges")) return;
        if (!SeasonReadOnly)
        {
            ReadBadgeDesigns();
            var selected = badgeDesigns.FirstOrDefault(design => design.Id == badgeToGive);
            if (badgeDesigns.Length > 0 && ImGui.BeginCombo("##BadgeDesignToGive", selected?.Title ?? "Choose a badge design"))
            {
                foreach (var design in badgeDesigns)
                    if (ImGui.Selectable(design.Title.Replace("##", "# #") + "###GiveBadge" + design.Id, selected?.Id == design.Id))
                        badgeToGive = design.Id;
                ImGui.EndCombo();
            }
            if (badgeToGive is { } id && badgeDesigns.Any(design => design.Id == id) && ActionButton("Give badge"))
                Mutate("POST", BadgePath + "/awards", new BadgeGive(id, target), activity: "Give badge");
        }
        DrawBadgeCollection(target);
    }

    private void DrawBadgeCollection(Guid target)
    {
        if (session is not { } actor || origin is not { } uri || community == null || !serviceCompatible) return;
        if (badgeCollectionCharacter != target)
        {
            badgeCollectionCharacter = target;
            badges = new([], null);
            badgeCollectionRefresh.Reset();
        }
        var now = DateTimeOffset.UtcNow;
        if (badgeCollectionRefresh.TryCollect(now, dataGeneration, out var collection))
        {
            var extras = badges.Items.Skip(24).ToArray();
            badges = extras.Length == 0 ? collection
                : new BadgeCollection(collection.Items.Concat(extras).DistinctBy(row => row.Id).ToArray(), badges.Next);
        }
        var path = BadgePath + $"/collections/{target}";
        badgeCollectionRefresh.Start(now, dataGeneration, requests.Token, ct => client.GetAsync<BadgeCollection>(uri, path, actor.AccessToken, ct));
        DrawRefreshState(badgeCollectionRefresh, "Badge collection");
        if (badgeCollectionRefresh.HasLoaded && badges.Items.Length == 0) ImGui.TextDisabled("No badges this season.");
        DrawBadgeCards(badges.Items);
        if (badges.Next is { } next && ActionButton("More badges", mutation: false))
        {
            var generation = dataGeneration;
            Start(async ct =>
            {
                var page = await client.GetAsync<BadgeCollection>(uri, path + "?after=" + next, actor.AccessToken, ct);
                return () =>
                {
                    if (generation == dataGeneration && badgeCollectionCharacter == target)
                        badges = new(badges.Items.Concat(page.Items).DistinctBy(row => row.Id).ToArray(), page.Next);
                };
            }, "Loading badges…");
        }
    }

    private void DrawBadgeCards(BadgeDesign[] items)
    {
        if (items.Length == 0) return;
        var font = ImGui.GetFontSize();
        var spacing = ImGui.GetStyle().ItemSpacing;
        var available = ImGui.GetContentRegionAvail().X;
        var columns = Math.Clamp((int)((available + spacing.X) / (font * 13 + spacing.X)), 1, Math.Min(4, items.Length));
        var width = Math.Max(1, Math.Min(font * 18, (available - (columns - 1) * spacing.X) / columns));
        var padding = Math.Max(2, Math.Min(font * .75f, width / 6));
        var textWidth = Math.Max(1, width - padding * 2 - 2);
        var imageSize = Math.Min(font * 7, textWidth);
        for (var offset = 0; offset < items.Length; offset += columns)
        {
            var row = items.AsSpan(offset, Math.Min(columns, items.Length - offset));
            var height = 0f;
            foreach (var badge in row)
            {
                var title = ImGui.CalcTextSize(badge.Title, false, textWidth).Y;
                var creator = ImGui.CalcTextSize("By " + badge.Creator, false, textWidth).Y;
                var detail = badge.Text.Length == 0 ? 0 : ImGui.CalcTextSize(badge.Text, false, textWidth).Y + spacing.Y;
                height = Math.Max(height, padding * 2 + imageSize + title + creator + detail + spacing.Y * 4 + 4);
            }
            for (var index = 0; index < row.Length; index++)
            {
                if (index > 0) ImGui.SameLine();
                DrawBadgeCard(row[index], new(width, height), imageSize, padding);
            }
        }
    }

    private void DrawBadgeCard(BadgeDesign badge, Vector2 size, float art, float padding)
    {
        ImGui.PushID(badge.Id.ToString());
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(padding));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, ImGui.GetFontSize() * .45f);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(.108f, .092f, .073f, 1));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(.47f, .37f, .23f, .78f));
        if (ImGui.BeginChild("BadgeCard", size, true, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            var side = new Vector2(art);
            var left = ImGui.GetCursorPosX();
            ImGui.SetCursorPosX(left + Math.Max(0, (ImGui.GetContentRegionAvail().X - art) / 2));
            var position = ImGui.GetCursorScreenPos();
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(position, position + side, ImGui.GetColorU32(ImGuiCol.WindowBg), 5);
            ImGui.Dummy(side);
            var image = ReadBadgeImage(badge.Id);
            if (image?.HasImage == true)
            {
                var inset = Math.Min(art * .08f, 8);
                image.DrawInBox(position + new Vector2(inset), side - new Vector2(inset * 2));
            }
            else
            {
                var glyph = FontAwesomeIcon.Award.ToIconString();
                draw.AddText(UiBuilder.IconFont, art * .48f, position + side * .25f, ImGui.GetColorU32(InventoryGold), glyph);
            }
            draw.AddRect(position, position + side, ImGui.GetColorU32(ImGuiCol.Border), 5);
            ImGui.SetCursorPosX(left);
            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
            Wrapped(badge.Title);
            ImGui.PopStyleColor();
            if (badge.Text.Length > 0) Wrapped(badge.Text);
            ImGui.Separator();
            ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
            Wrapped("By " + badge.Creator);
            ImGui.PopStyleColor();
        }
        ImGui.EndChild();
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(2);
        ImGui.PopID();
    }

    private SeasonImageCache? ReadBadgeImage(Guid id)
    {
        if (origin is not { } uri || session is not { } actor || community == null) return null;
        if (!badgeImages.TryGetValue(id, out var image))
        {
            if (badgeImages.Values.Count(entry => entry.Download.IsLoading) >= 3) return null;
            if (badgeImages.Count >= 120)
            {
                var oldest = badgeImages.MinBy(entry => entry.Value.LastUsed);
                oldest.Value.Dispose();
                badgeImages.Remove(oldest.Key);
            }
            image = new(new(textures, "badge"), new(TimeSpan.FromMinutes(1)));
            badgeImages.Add(id, image);
        }
        image.LastUsed = ++badgeImageUse;
        var now = DateTimeOffset.UtcNow;
        if (image.Download.TryCollect(now, dataGeneration, out var png)) image.Texture.Update(id.ToString(), png, true);
        if (!image.Download.HasLoaded && badgeImages.Values.Count(entry => entry.Download.IsLoading) < 3)
        {
            var path = BadgePath + $"/designs/{id}/image";
            image.Download.Start(now, dataGeneration, requests.Token, ct => client.GetImageAsync(uri, path, actor.AccessToken, BadgeCreate.MaximumArtworkBytes, ct));
        }
        image.Texture.Draw();
        return image.Texture;
    }

    private void DrawBadgeSettings()
    {
        ReadBadgeSettings();
        DrawRefreshState(badgeSettingsRefresh, "Global badge settings");
        if (badgeSettings is not { CanEdit: true } setting) return;
        ImGui.InputInt("Lifetime designs per character", ref badgeLimit);
        ImGui.BeginDisabled(badgeLimit == setting.Limit || badgeLimit is < 0 or > 100);
        if (ActionButton("Save global design limit"))
            Mutate("PUT", BadgePath + "/settings", new BadgeLimitEdit(badgeLimit, setting.Version), activity: "Set global badge design limit");
        ImGui.EndDisabled();
    }
}
