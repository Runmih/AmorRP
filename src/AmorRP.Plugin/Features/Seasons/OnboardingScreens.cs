using AmorRP.Plugin.Features.Shell;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private int onboardingStep;
    private bool requestedInterfaceSettings;
    public bool CanPreviewOnboarding => IsSeasonAdministrator;
    public Action? OpenOnboardingWindow { get; set; }
    public Action? CloseOnboardingWindow { get; set; }

    private void StartOnboardingPreview()
    {
        if (!CanPreviewOnboarding) return;
        onboardingStep = 0;
        OpenOnboardingWindow?.Invoke();
    }

    public void DrawOnboardingPreview()
    {
        if (!CanPreviewOnboarding) return;
        switch (onboardingStep)
        {
            case 0:
                DrawSectionHeading("Set up your interface");
                Wrapped("Open Interface settings to choose which panels you want and where the main menu navigation sits. Drag a panel’s handle to a screen edge to dock it, or drop it away from the edges to let it float.");
                ImGui.Spacing();
                if (ImGui.Button("Open Interface settings"))
                {
                    onboardingStep = 1;
                    requestedInterfaceSettings = true;
                    OpenSettingsWindow?.Invoke();
                }
                break;
            case 1:
                DrawSectionHeading("Choose your panels");
                Wrapped("Quick bar opens the main menus. Favorite Events shows upcoming events you follow. Coins shows your balance.");
                Wrapped("Health shows your HP. Potions uses equipped potions. Actions rolls ability checks, attacks, skills, and spells.");
                Wrapped("Use the quick bar’s Power button to show or hide automatic HUDs together.");
                ImGui.Spacing();
                if (ImGui.Button("Open Character"))
                {
                    onboardingStep = 2;
                    requestedCommunityPage = CommunityBrowserPage.Character;
                    OpenWorkspace(WorkspaceKind.Season);
                }
                break;
            case 2:
                DrawSectionHeading("Define your character");
                Wrapped("In Home → Character, assign points in Stats and apply them. Under Classes, choose from the classes your season offers and confirm your selection.");
                Wrapped("Add a character description to introduce yourself. Drag items from Inventory into Equipped Gear or an unlocked potion slot.");
                if (community?.SeasonState != "active") ImGui.TextDisabled("Character editing requires the active season.");
                ImGui.Spacing();
                if (ImGui.Button("Finish")) CloseOnboardingWindow?.Invoke();
                break;
        }
        if (onboardingStep > 0)
        {
            ImGui.SameLine();
            if (ImGui.Button("Back")) onboardingStep--;
        }
    }
}
