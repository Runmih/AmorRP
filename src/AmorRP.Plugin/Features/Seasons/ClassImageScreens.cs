using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Media;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly Dictionary<Guid, (SeasonImageCache Cache, BackgroundRefresh<ImageRead> Read)> classImages = [];

    private void ClearClassImages(ClassPolicy? keep = null)
    {
        foreach (var asset in classImages.Keys.ToArray())
        {
            if (keep?.Classes.Any(c => c.ArtworkId == asset) == true) continue;
            var image = classImages[asset];
            image.Read.Dispose();
            image.Cache.Dispose();
            classImages.Remove(asset);
        }
    }

    private bool DrawUploadedClassImage(Guid id, Guid asset, float size)
    {
        if (origin is not { } uri || session is not { } actor || community is not { } season) return false;
        if (!classImages.TryGetValue(asset, out var image))
            classImages[asset] = image = (new(textures, "class artwork"), new(TimeSpan.FromSeconds(15)));
        var key = asset.ToString("N");
        var now = DateTimeOffset.UtcNow;
        if (image.Read.TryCollect(now, dataGeneration, out var read))
            image.Cache.Update(key, read.Bytes, true);
        if (!image.Cache.Matches(key))
        {
            var path = $"api/v2/seasons/{season.Id}/classes/{id}/image?asset={asset}";
            image.Read.Start(now, dataGeneration, requests.Token, async ct => new ImageRead(key,
                await client.GetImageAsync(uri, path, actor.AccessToken, 512 * 1024, ct), true));
        }
        image.Cache.Draw();
        if (!image.Cache.HasImage) return false;
        image.Cache.DrawInBox(ImGui.GetCursorScreenPos(), new(size, size));
        ImGui.Dummy(new(size, size));
        return true;
    }

    private void DrawClassUpload(SeasonClass entry, int version, bool saved)
    {
        var season = community!.Id;
        var actor = session!.Character.Id;
        var server = origin;
        var endpoint = $"api/v2/seasons/{season}/classes/{entry.Id}/image";
        var etag = ETag("class-image", entry.Id, version);
        ImGui.BeginGroup();
        ImGui.BeginDisabled(!saved);
        if (ActionButton(entry.ArtworkId == null ? "Upload image…" : "Replace image…"))
            files.OpenFileDialog("Class image", ".png,.jpg,.jpeg,.webp", (ok, path) =>
            {
                if (!ok || season != community?.Id || actor != session?.Character.Id || server != origin ||
                    version != classState?.PolicyVersion || SeasonReadOnly || WriteBlocked) return;
                Start(async ct =>
                {
                    await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true);
                    if (file.Length is <= 0 or > 8 * 1024 * 1024)
                        throw new InvalidOperationException("Choose a PNG, JPG or WebP up to 8 MiB.");
                    var bytes = new byte[(int)file.Length];
                    await file.ReadExactlyAsync(bytes, ct);
                    return () => QueueUpload(endpoint, etag, bytes);
                }, "Reading class image…");
            });
        if (entry.ArtworkId.HasValue)
        {
            UiPanels.ContinueLine(ImGui.GetFontSize() * 8);
            if (ActionButton("Remove image")) Mutate("DELETE", endpoint, null, etag, activity: "Remove class image");
        }
        ImGui.EndDisabled();
        if (!saved) Wrapped("Save class settings before changing the image.");
        else Wrapped("PNG, JPG or WebP up to 8 MiB and 4096 × 4096. Saved as WebP up to 1080 × 1080.");
        ImGui.EndGroup();
    }
}
