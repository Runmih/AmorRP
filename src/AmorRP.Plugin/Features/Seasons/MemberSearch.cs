using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<RpDirectoryEntry[]> directoryRead = new(TimeSpan.FromSeconds(10));
    private RpDirectoryEntry[] directory = [];
    private DateTimeOffset directoryFetched, lastDirectoryView, lastProfileView;
    private bool availableOnly;
    private readonly BackgroundRefresh<RpAvailability> profileAvailabilityRead = new(TimeSpan.FromSeconds(15));
    private RpAvailability? profileAvailability;
    private string rpLocation = "", rpMessage = "";

    private void ClearMemberSearch()
    {
        memberSearch = appliedMemberSearch = rpLocation = rpMessage = "";
        availableOnly = false;
        directoryRead.Reset();
        profileAvailabilityRead.Reset();
        profileAvailability = null;
        directory = [];
    }

    private void ReadDirectory()
    {
        if (community is not { } season || session is not { } actor || origin is not { } uri) return;
        var now = DateTimeOffset.UtcNow;
        if (now - lastDirectoryView > TimeSpan.FromSeconds(10))
        {
            directoryRead.Reset();
            directory = [];
        }
        lastDirectoryView = now;
        if (directoryRead.TryCollect(now, dataGeneration, out var rows))
        {
            directory = rows;
            directoryFetched = now;
        }
        if (now - directoryFetched > TimeSpan.FromSeconds(30)) directory = [];
        var management = CanManageCommunityMembers || IsSeasonAdministrator;
        var path = $"api/v2/seasons/{season.Id}/directory" + (management ? "?management=true" : "");
        directoryRead.Start(now, dataGeneration, requests.Token, ct =>
            client.GetAsync<RpDirectoryEntry[]>(uri, path, actor.AccessToken, ct));
        DrawRefreshState(directoryRead, "Member status");
    }

    private static string FitLocation(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width) return text;
        var offsets = System.Globalization.StringInfo.ParseCombiningCharacters(text);
        for (var i = offsets.Length - 1; i >= 0; i--)
        {
            var shortened = text[..offsets[i]] + "…";
            if (ImGui.CalcTextSize(shortened).X <= width) return shortened;
        }
        return "";
    }

    private Guid? DrawDirectory(MemberView view)
    {
        Guid? clicked = null;
        if (view == MemberView.Directory) ImGui.Checkbox("Available for RP only", ref availableOnly);
        var query = memberSearch.Trim();
        var shown = directory.Where(x => (view == MemberView.Management || x.State != "inactive" && (!availableOnly || x.State == "available"))
            && (x.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || x.World.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToLookup(x => x.State);
        if (shown.Count == 0 && directoryRead.HasLoaded) Wrapped("No members found.");
        foreach (var (state, label) in new[] { ("available", "Available for RP"), ("online", "Online"), ("offline", "Offline"), ("inactive", "Inactive") })
        {
            var rows = shown[state];
            if (!rows.Any()) continue;
            DrawSectionHeading($"{label} ({rows.Count()})");
            var locations = rows.Any(x => x.Availability?.Location.Length > 0);
            if (!ImGui.BeginTable("MemberRows##" + state, locations ? 2 : 1, ListRows)) continue;
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch, .57f);
            if (locations) ImGui.TableSetupColumn("Location", ImGuiTableColumnFlags.WidthStretch, .43f);
            foreach (var row in rows)
            {
                ImGui.PushID(row.Id.ToString());
                ImGui.TableNextColumn();
                var name = FitLocation(row.Name, ImGui.GetContentRegionAvail().X);
                if (SelectListRow(name.Replace("##", "# #") + "###Member", memberSelection == row.Id, true))
                    clicked = row.Id;
                if (ImGui.IsItemHovered() && (row.Availability != null || name != row.Name))
                {
                    using var tooltip = UiTooltip.Begin();
                    ImGui.TextColored(InventoryGold, row.Name);
                    if (row.Availability is { } info) DrawAvailabilityText(info);
                }
                if (locations)
                {
                    ImGui.TableNextColumn();
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(FitLocation(row.Availability?.Location ?? "", ImGui.GetContentRegionAvail().X));
                }
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        return clicked;
    }

    private static void DrawAvailabilityText(RpAvailability info)
    {
        ImGui.TextColored(new System.Numerics.Vector4(.47f, .86f, .58f, 1), "Available for RP");
        if (info.Location.Length > 0) ImGui.TextUnformatted("Location · " + info.Location);
        if (info.Message.Length > 0) ImGui.TextUnformatted(info.Message);
    }

    private void DrawProfileAvailability()
    {
        if (community is not { } season || session is not { } actor || origin is not { } uri) return;
        var now = DateTimeOffset.UtcNow;
        if (now - lastProfileView > TimeSpan.FromSeconds(15))
        {
            profileAvailabilityRead.Reset();
            profileAvailability = null;
        }
        lastProfileView = now;
        if (profileAvailabilityRead.TryCollect(now, dataGeneration, out var value))
            profileAvailability = value;
        profileAvailabilityRead.Start(now, dataGeneration, requests.Token, ct =>
            client.GetAsync<RpAvailability>(uri, $"api/v2/seasons/{season.Id}/availability", actor.AccessToken, ct));
        DrawRefreshState(profileAvailabilityRead, "RP availability");
        DrawAvailabilityButton(true);
    }

    private void DrawAvailabilityButton(bool profile = false)
    {
        if (SeasonGameplayUnavailable || session == null) return;
        var me = directory.FirstOrDefault(x => x.Id == session.Character.Id);
        var ready = profile ? profileAvailability != null : me != null;
        var current = profile ? profileAvailability : me?.Availability;
        if (current?.Available != true) current = null;
        ImGui.BeginDisabled(!ready || Busy);
        var open = current == null ? ImGui.Button("Available for RP")
            : UiPanels.TintedButton("Available for RP · Edit", default, new(.15f, .39f, .23f, 1));
        ImGui.EndDisabled();
        if (open)
        {
            rpLocation = current?.Location ?? "";
            rpMessage = current?.Message ?? "";
            ImGui.OpenPopup("Availability");
        }
        if (!UiPanels.BeginDismissiblePopup("Availability", 29, 26)) return;
        BeginContentCard("AvailabilityForm", "RP availability");
        Wrapped("Other members can see what you share here until you disconnect or stop availability.");
        ImGui.Spacing();
        ImGui.TextUnformatted($"Location (optional)   {rpLocation.Length}/{RpAvailability.LocationLimit}");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##Location", "Where can people find you?", ref rpLocation, 241);
        ImGui.TextUnformatted($"Message (optional)   {rpMessage.Length}/{RpAvailability.MessageLimit}");
        ImGui.InputTextMultiline("##Message", ref rpMessage, 601, new(-1, ImGui.GetTextLineHeightWithSpacing() * 4));
        var draft = new RpAvailability(true, rpLocation, rpMessage);
        if (!draft.Valid()) ImGui.TextColored(InventoryGold, "Shorten the text or remove control characters.");
        ImGui.Separator();
        ImGui.BeginDisabled(!draft.Valid() || Busy || !ready);
        if (UiPanels.TintedButton(current == null ? "Set available" : "Save changes", default, new(.15f, .39f, .23f, 1)))
            SaveAvailability(draft);
        ImGui.EndDisabled();
        if (current != null)
        {
            if (UiPanels.FitsOnLine(ImGui.CalcTextSize("Stop availability").X + ImGui.GetFrameHeight())) ImGui.SameLine();
            if (ImGui.Button("Stop availability")) SaveAvailability(new(false));
        }
        if (UiPanels.FitsOnLine(ImGui.CalcTextSize("Cancel").X + ImGui.GetFrameHeight())) ImGui.SameLine();
        if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
        EndContentCard();
        ImGui.EndPopup();
    }

    private void SaveAvailability(RpAvailability draft)
    {
        var id = community!.Id;
        var actor = session!;
        var uri = origin!;
        ImGui.CloseCurrentPopup();
        Start(async ct =>
        {
            var result = await client.PostPresenceAsync<RpAvailability>(uri, $"api/v2/seasons/{id}/availability", actor.AccessToken, ct, draft);
            return () =>
            {
                if (community?.Id != id || session?.Character.Id != actor.Character.Id) return;
                profileAvailabilityRead.Invalidate();
                profileAvailability = result;
                directoryRead.Invalidate();
                directory = directory.Select(row => row.Id != actor.Character.Id ? row :
                    row with { State = result.Available ? "available" : "online", Availability = result.Available ? result : null }).ToArray();
                rpLocation = rpMessage = "";
            };
        }, "Updating RP availability…");
    }
}
