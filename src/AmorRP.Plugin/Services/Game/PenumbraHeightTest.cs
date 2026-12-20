using System.Globalization;
using System.Text.RegularExpressions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

using Collection = (bool Valid, bool Individual, (System.Guid Id, string Name) Effective);
using ModSettings = (bool Enabled, int Priority, System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>> Options, bool Inherited);
using TemporarySettings = (bool Inherit, bool Enabled, int Priority, System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<string>> Options);
using ExistingTemporarySettings = (bool Inherit, bool Enabled, int Priority, System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>> Options);

namespace AmorRP.Plugin.Services.Game;

internal sealed partial class PenumbraHeightTest(IDalamudPluginInterface plugin, IObjectTable objects)
{
    private const string HeightGroup = "Override Height";
    private const int Yourself = 0;
    private const int LastRaceCollection = 70;
    private const int DefaultCollection = 0xE0;
    private const int InterfaceCollection = 0xE1;
    // A positive Penumbra key keeps this temporary setting owned by this test.
    private readonly int previewKey = Random.Shared.Next(1, int.MaxValue);
    private Guid previewCollection;
    private ulong previewCharacter;
    public bool Active => previewCollection != Guid.Empty;

    public sealed record Preset(string Option, decimal Centimeters)
    {
        public string Label => $"{Centimeters:0.####} cm";
    }

    public sealed record HeightMod(string Directory, string Name, Preset[] Presets);

    public HeightMod[] ReadMods()
    {
        if (!plugin.GetIpcSubscriber<bool>("Penumbra.GetEnabledState").InvokeFunc())
            throw new InvalidOperationException("Enable mods in Penumbra to test height presets.");

        var installed = plugin.GetIpcSubscriber<Dictionary<string, string>>("Penumbra.GetModList").InvokeFunc();
        var available = plugin.GetIpcSubscriber<string, string, IReadOnlyDictionary<string, (string[] Options, int Type)>?>(
            "Penumbra.GetAvailableModSettings.V5");
        var mods = new List<HeightMod>();
        foreach (var (directory, name) in installed)
        {
            var groups = available.InvokeFunc(directory, "");
            if (groups == null || !groups.TryGetValue(HeightGroup, out var height) || height.Type != 0) continue;

            var presets = height.Options.Select(ParsePreset).OfType<Preset>().OrderBy(item => item.Centimeters).ToArray();
            if (presets.Length >= 2) mods.Add(new HeightMod(directory, name, presets));
        }

        return mods.OrderBy(mod => mod.Name, StringComparer.OrdinalIgnoreCase).ThenBy(mod => mod.Directory, StringComparer.Ordinal).ToArray();
    }

    public string? ReadCurrentPreset(HeightMod mod)
    {
        if (objects.LocalPlayer is not { } player) return null;
        var collection = CollectionFor(player);
        if (!collection.Valid || collection.Effective.Id == Guid.Empty) return null;

        var settings = ReadSettings(collection.Effective.Id, mod);
        return settings is { Enabled: true } value && value.Options.TryGetValue(HeightGroup, out var options)
            ? options.FirstOrDefault()
            : null;
    }

    public void Apply(HeightMod mod, Preset preset)
    {
        if (!plugin.GetIpcSubscriber<bool>("Penumbra.GetEnabledState").InvokeFunc())
            throw new InvalidOperationException("Enable mods in Penumbra to test height presets.");
        if (objects.LocalPlayer is not { } player)
            throw new InvalidOperationException("Log in to test a height preset on your character.");

        var collection = OwnCollection(player);
        if (Active && (collection != previewCollection || player.GameObjectId != previewCharacter))
            throw new InvalidOperationException("Your Penumbra collection changed. Reset the preview before continuing.");

        var (queryCode, existing, _) = plugin.GetIpcSubscriber<Guid, string, string, int, (int, ExistingTemporarySettings?, string)>(
            "Penumbra.QueryTemporaryModSettings.V5").InvokeFunc(collection, mod.Directory, "", Active ? previewKey : 0);
        if (queryCode == 19 || (!Active && existing.HasValue))
            throw new InvalidOperationException("This mod already has temporary settings in Penumbra.");
        RequireSuccess(queryCode, "read temporary settings");

        var settings = ReadSettings(collection, mod);
        var options = settings?.Options.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)pair.Value, StringComparer.Ordinal)
            ?? new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        options[HeightGroup] = [preset.Option];
        var result = plugin.GetIpcSubscriber<Guid, string, string, TemporarySettings, string, int, int>(
            "Penumbra.SetTemporaryModSettings.V5").InvokeFunc(collection, mod.Directory, "", (false, true, settings?.Priority ?? 0, options),
            "Amor RP Height test", previewKey);
        RequireSuccess(result, "apply the height preset");

        previewCollection = collection;
        previewCharacter = player.GameObjectId;
        Redraw(player);
    }

    public void Restore()
    {
        if (!Active) return;
        var result = plugin.GetIpcSubscriber<Guid, int, int>("Penumbra.RemoveAllTemporaryModSettings.V5")
            .InvokeFunc(previewCollection, previewKey);
        // A deleted collection no longer has a temporary setting to clear.
        if (result != 2) RequireSuccess(result, "restore your previous settings");
        previewCollection = Guid.Empty;
        if (objects.LocalPlayer is { } player && player.GameObjectId == previewCharacter)
            Redraw(player);
    }

    private Guid OwnCollection(IPlayerCharacter player)
    {
        var (valid, individual, effective) = CollectionFor(player);
        var getCollection = plugin.GetIpcSubscriber<byte, (Guid Id, string Name)?>("Penumbra.GetCollection");
        if (!valid || effective.Id == Guid.Empty || (!individual && getCollection.InvokeFunc(Yourself)?.Id != effective.Id))
            throw new InvalidOperationException("Assign a Penumbra collection just to your character or Yourself before testing.");

        for (byte type = 1; type <= LastRaceCollection; type++)
            if (getCollection.InvokeFunc(type)?.Id == effective.Id)
                throw new InvalidOperationException("This collection is assigned to a group in Penumbra. Use a collection just for your character.");
        if (getCollection.InvokeFunc(DefaultCollection)?.Id == effective.Id || getCollection.InvokeFunc(InterfaceCollection)?.Id == effective.Id
            || objects.OfType<IPlayerCharacter>().Any(actor => actor.GameObjectId != player.GameObjectId && CollectionFor(actor).Effective.Id == effective.Id))
            throw new InvalidOperationException("This Penumbra collection is shared. Use a collection just for your character.");

        return effective.Id;
    }

    private Collection CollectionFor(IPlayerCharacter player) =>
        plugin.GetIpcSubscriber<int, Collection>("Penumbra.GetCollectionForObject.V5").InvokeFunc(player.ObjectIndex);

    private ModSettings? ReadSettings(Guid collection, HeightMod mod)
    {
        var (code, settings) = plugin.GetIpcSubscriber<Guid, string, string, bool, (int, ModSettings?)>(
            "Penumbra.GetCurrentModSettings.V5").InvokeFunc(collection, mod.Directory, "", false);
        RequireSuccess(code, "read the mod settings");
        return settings;
    }

    private void Redraw(IPlayerCharacter player) =>
        plugin.GetIpcSubscriber<int, int, object>("Penumbra.RedrawObject.V5").InvokeAction(player.ObjectIndex, 0);

    private static void RequireSuccess(int code, string action)
    {
        if (code is not (0 or 1)) throw new InvalidOperationException($"Penumbra could not {action} (code {code}).");
    }

    private static Preset? ParsePreset(string option)
    {
        var match = HeightLabel().Match(option);
        if (!match.Success || !decimal.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            || value <= 0)
            return null;

        return new Preset(option, match.Groups[2].Value == "m" ? value * 100 : value);
    }

    [GeneratedRegex(@"(?:^|\()(\d+(?:\.\d+)?)\s*(cm|m)\)?$", RegexOptions.CultureInvariant)]
    private static partial Regex HeightLabel();
}
