using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Services.Ui;

internal struct PanelSlide
{
    private float position;
    public bool Open { get; set; }

    public float Advance(float seconds)
    {
        var step = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, .05f) / seconds;
        position = Math.Clamp(position + (Open ? step : -step), 0, 1);
        return position * position * (3 - 2 * position);
    }
}
