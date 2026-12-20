using AmorRP.Plugin.Services.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Ipc.Exceptions;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    internal PenumbraHeightTest? HeightTest { private get; set; }
    private PenumbraHeightTest.HeightMod[] heightTestMods = [];
    private PenumbraHeightTest.HeightMod? heightTestMod;
    private int heightTestPreset = -1;
    private int heightTestStep = 1;
    private bool heightTestDrawn;
    private bool heightTestVisible;
    private string? heightTestError;

    private void DrawHeightTest()
    {
        if (HeightTest is not { } test) return;
        heightTestDrawn = true;
        ImGui.Spacing();
        BeginContentCard("HeightTestCard", "Height test");
        if (!heightTestVisible && !test.Active) RunHeightTest(LoadHeightTestMods);
        if (ImGui.Button("Refresh mod list")) RunHeightTest(LoadHeightTestMods);

        if (ImGui.BeginCombo("Height mod", heightTestMod?.Name ?? "Select a mod"))
        {
            foreach (var mod in heightTestMods)
                if (ImGui.Selectable($"{mod.Name}##{mod.Directory}", mod == heightTestMod))
                    RunHeightTest(() =>
                    {
                        test.Restore();
                        heightTestMod = mod;
                        ReadHeightTestPreset();
                    });
            ImGui.EndCombo();
        }
        if (heightTestMod is { } selected)
        {
            var presets = selected.Presets;
            var label = heightTestPreset >= 0 ? presets[heightTestPreset].Label : "Choose a starting preset";
            if (ImGui.BeginCombo("Height preset", label))
            {
                for (var index = 0; index < presets.Length; index++)
                    if (ImGui.Selectable($"{presets[index].Label}##{index}", index == heightTestPreset))
                        ApplyHeightTestPreset(selected, index);
                ImGui.EndCombo();
            }

            ImGui.SetNextItemWidth(8 * ImGui.GetFontSize());
            if (ImGui.InputInt("Presets per click", ref heightTestStep))
                heightTestStep = Math.Clamp(heightTestStep, 1, presets.Length - 1);

            ImGui.BeginDisabled(heightTestPreset <= 0);
            if (ImGui.Button("Smaller")) ApplyHeightTestPreset(selected, Math.Max(0, heightTestPreset - heightTestStep));
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(heightTestPreset < 0 || heightTestPreset >= presets.Length - 1);
            if (ImGui.Button("Bigger")) ApplyHeightTestPreset(selected, Math.Min(presets.Length - 1, heightTestPreset + heightTestStep));
            ImGui.EndDisabled();
        }

        if (test.Active)
        {
            ImGui.SameLine();
            if (ImGui.Button("Reset height")) RunHeightTest(() =>
            {
                test.Restore();
                ReadHeightTestPreset();
            });
            ImGui.TextDisabled("Preview ends when you leave Testing.");
        }
        if (heightTestError != null) Wrapped(heightTestError);
        else if (heightTestMods.Length == 0) Wrapped("No installed mods with an Override Height preset group.");
        EndContentCard();
    }

    private void LoadHeightTestMods()
    {
        if (HeightTest is not { } test) return;
        test.Restore();
        var directory = heightTestMod?.Directory;
        heightTestMod = null;
        heightTestPreset = -1;
        heightTestMods = [];
        heightTestMods = test.ReadMods();
        heightTestMod = heightTestMods.FirstOrDefault(mod => mod.Directory == directory);
        ReadHeightTestPreset();
    }

    private void ReadHeightTestPreset()
    {
        heightTestPreset = -1;
        if (heightTestMod is not { } mod) return;
        heightTestStep = Math.Clamp(heightTestStep, 1, mod.Presets.Length - 1);
        var option = HeightTest?.ReadCurrentPreset(mod);
        heightTestPreset = Array.FindIndex(mod.Presets, preset => preset.Option == option);
    }

    private void ApplyHeightTestPreset(PenumbraHeightTest.HeightMod mod, int index) => RunHeightTest(() =>
    {
        HeightTest?.Apply(mod, mod.Presets[index]);
        heightTestPreset = index;
    });

    internal void FinishHeightTestFrame()
    {
        if (!heightTestDrawn && heightTestVisible) EndHeightTest();
        heightTestVisible = heightTestDrawn;
        heightTestDrawn = false;
    }

    internal void EndHeightTest()
    {
        if (HeightTest is { Active: true } test) RunHeightTest(test.Restore);
    }

    private void RunHeightTest(Action action)
    {
        heightTestError = null;
        try { action(); }
        catch (IpcNotReadyError)
        {
            heightTestError = "Penumbra's height test API is unavailable. Check that Penumbra is loaded and up to date.";
        }
        catch (Exception ex)
        {
            heightTestError = ex.Message;
        }
    }
}
