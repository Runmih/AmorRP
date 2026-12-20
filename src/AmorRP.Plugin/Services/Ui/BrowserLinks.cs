using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Services.Ui;

internal static class BrowserLinks
{
    public static bool TryOpen(string url)
    {
        try
        {
            // An existing browser can accept the URL without returning a new process.
            using var process = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}

internal sealed class LinkCopyFeedback
{
    private double? copiedAt;
    public bool IsVisible => copiedAt is { } start && ImGui.GetTime() - start < 3;
    public static readonly Vector4 Green = new(.37f, .92f, .51f, 1);

    public bool Copy(string url)
    {
        Reset();
        ImGui.SetClipboardText(url);
        if (!string.Equals(ImGui.GetClipboardText(), url, StringComparison.Ordinal)) return false;
        copiedAt = ImGui.GetTime();
        return true;
    }

    public Vector4 Highlight(Vector4 normal)
    {
        if (copiedAt is not { } start) return normal;
        var elapsed = ImGui.GetTime() - start;
        var fade = (float)Math.Clamp(1 - (elapsed - .10) / .85, 0, 1);
        return Vector4.Lerp(normal, Green with { W = normal.W }, fade);
    }

    public void Reset() => copiedAt = null;
}
