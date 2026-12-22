using Dalamud.Interface;
using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private SeasonContext? seasonContext;
    private Guid? previouslyActiveSeason, transitionSeason;
    private bool observedSeason, activateSeason;
    private string seasonConfirmation = "";
    private bool CanCreateSeasons => session != null && session.AccessExpiresAt > DateTimeOffset.UtcNow && SeasonSelection.CanCreate(seasonContext);
    private bool IsSeasonAdministrator => session != null && session.AccessExpiresAt > DateTimeOffset.UtcNow && seasonContext?.IsAdministrator == true;
    private bool SeasonReadOnly => SeasonSelection.ReadOnly(community);
    private bool SeasonGameplayUnavailable => !SeasonSelection.IsLive(community);
    private bool DraftPreview => community?.SeasonState == "draft";
    private bool CanSelectSeason => IsSeasonAdministrator || communities.Any(entry => entry.SeasonState == "draft");

    private void ResetSeasons()
    {
        ResetCreationRoster();
        seasonContext = null; previouslyActiveSeason = transitionSeason = null;
        observedSeason = false; seasonConfirmation = "";
    }

    private void DrawSeasonState()
    {
        if (SeasonReadOnly) Wrapped($"{community!.Name} · Archived, read-only");
        if (DraftPreview) Wrapped($"{community!.Name} · Private draft preview. Gameplay is available in the live season.");
    }

    private void DrawNoSeason() => Wrapped(seasonContext == null
        ? "Loading seasons…"
        : "No season is active. A server administrator can activate one from Season management.");

    private void DrawSeasonManagement()
    {
        if (!CanCreateSeasons && !CanSelectSeason) return;
        Wrapped("Open a draft to prepare it privately. Activating it for everyone archives the current live season.");
        if (ImGui.BeginTable("SeasonRows", 3, ListRows))
        {
            ImGui.TableSetupColumn("Season", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("State", ImGuiTableColumnFlags.WidthFixed);
            ListActionsColumn();
            foreach (var entry in seasonContext!.Seasons)
            {
                ImGui.PushID(entry.Id.ToString());
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(entry.Name);
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled(entry.State == "active" ? "Live" : entry.State == "draft" ? "Draft" : "Archived");
                ImGui.TableNextColumn();
                ImGui.BeginDisabled(WriteBlocked);
                var draft = entry.State == "draft" ? Array.Find(communities, item => item.Id == entry.Id) : null;
                if (draft != null && community?.Id != entry.Id)
                {
                    if (RowAction(FontAwesomeIcon.Eye, "Preview draft", mutation: false)) SwitchCommunity(draft);
                    if (IsSeasonAdministrator) ImGui.SameLine();
                }
                if (IsSeasonAdministrator && entry.State == "draft" && RowAction(FontAwesomeIcon.Play, "Activate for everyone", mutation: false))
                { transitionSeason = entry.Id; activateSeason = true; seasonConfirmation = ""; }
                if (IsSeasonAdministrator && entry.State == "active" && RowAction(FontAwesomeIcon.Archive, "Archive season", destructive: true, mutation: false))
                { transitionSeason = entry.Id; activateSeason = false; seasonConfirmation = ""; }
                ImGui.EndDisabled();
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        var target = seasonContext!.Seasons.FirstOrDefault(x => x.Id == transitionSeason);
        if (!IsSeasonAdministrator || target == null) return;
        ImGui.Separator();
        Wrapped(activateSeason
            ? "Everyone will move to this season. The current live season will become a read-only archive."
            : "This season will become a read-only archive. Open trades end and release their reservations. No season will be active until you activate another.");
        Wrapped("Type the exact name to confirm: " + target.Name);
        ImGui.InputText("##SeasonConfirmation", ref seasonConfirmation, 512);
        ImGui.BeginDisabled(WriteBlocked || seasonConfirmation != target.Name);
        if (ImGui.Button(activateSeason ? "Confirm activation" : "Confirm archive"))
            Mutate("POST", $"api/v2/seasons/{target.Id}/{(activateSeason ? "activation" : "archive")}",
                new SeasonTransition(seasonConfirmation), ETag("season", target.Id, target.Version));
        ImGui.EndDisabled(); ImGui.SameLine();
        if (ImGui.Button("Cancel transition")) { transitionSeason = null; seasonConfirmation = ""; }
    }
}
