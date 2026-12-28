using AmorRP.Contracts.Common;
using AmorRP.Contracts.Seasons;
using AmorRP.Contracts.Currency;
using AmorRP.Contracts.Announcements;
using AmorRP.Plugin.Services.Api;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private bool homeDraftLoaded;
    private string editCommunityName = "", savedCommunityName = "", savedHomeDescription = "", savedCurrencyName = "";
    private void LoadHomeDrafts()
    {
        var current = community!;
        if (!homeDraftLoaded || editCommunityName == savedCommunityName) editCommunityName = savedCommunityName = current.Name;
        if (!homeDraftLoaded || editDescription == savedHomeDescription) editDescription = savedHomeDescription = current.Description;
        if (savedCommunityName == current.Name && savedHomeDescription == current.Description) editCommunityVersion = current.Version;
        if (!homeDraftLoaded || editCurrencyName == savedCurrencyName)
        { editCurrencyName = savedCurrencyName = current.Currency.Name; editCurrencyVersion = current.Currency.Version; }
        else if (savedCurrencyName == current.Currency.Name) editCurrencyVersion = current.Currency.Version;
        homeDraftLoaded = true;
    }
    private void DrawHomeProfile()
    {
        LoadHomeDrafts();
        var current = community!;
        var spacing = ImGui.GetTextLineHeightWithSpacing();
        BeginHomeCard("CommunityProfile", spacing * 4 + ImGui.GetFrameHeightWithSpacing() * 3 + 28);
        if (ImGui.BeginTable("ProfileLayout", 2, ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("Logo", ImGuiTableColumnFlags.WidthFixed, 116);
            ImGui.TableSetupColumn("Profile", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableNextColumn(); DrawCommunityLogo(); ImGui.TableNextColumn(); ImGui.PushItemWidth(-1);
            if (Owner) LimitedInput("##HomeCommunityName", ref editCommunityName, 80, countCodeUnits: true);
            else ImGui.TextUnformatted(current.Name);
            WrappedInput("##HomeDescription", ref editDescription, 8192, new(-1, spacing * 4), maximumCharacters: SeasonEdit.MaximumDescriptionCharacters);
            var conflict = savedCommunityName != current.Name || savedHomeDescription != current.Description;
            var error = string.IsNullOrWhiteSpace(editCommunityName) || editCommunityName.Length > 80 ? "Season name must contain 1–80 characters."
                : AmorRP.Core.Items.PlainText.Characters(editDescription) > SeasonEdit.MaximumDescriptionCharacters ? "Description must be at most 300 characters." : null;
            if (error != null) Wrapped(error);
            if (conflict) { Wrapped("The saved profile changed elsewhere."); if (ImGui.Button("Reload profile")) { homeDraftLoaded = false; LoadHomeDrafts(); } }
            var dirty = editCommunityName != current.Name || editDescription != current.Description;
            if (dirty)
            {
                ImGui.BeginDisabled(conflict || error != null);
                if (ActionButton("Save profile")) Mutate("PATCH", $"api/v2/seasons/{current.Id}", new SeasonEdit(Owner ? editCommunityName : current.Name, editDescription), ETag("season", current.Id, editCommunityVersion));
                ImGui.EndDisabled();
            }
            ImGui.PopItemWidth(); ImGui.EndTable();
        }
        EndHomeCard();
    }
    private void DrawCurrencyNameEditor()
    {
        if (!CanEdit("currency.settings") || community == null) return;
        FieldLabel("Currency name"); LimitedInput("##HomeCurrencyName", ref editCurrencyName, 80, countCodeUnits: true);
        var conflict = savedCurrencyName != community.Currency.Name;
        if (conflict) { Wrapped("Currency name changed elsewhere."); if (ImGui.Button("Reload currency name")) { editCurrencyName = savedCurrencyName = community.Currency.Name; editCurrencyVersion = community.Currency.Version; } }
        if (editCurrencyName != community.Currency.Name)
        {
            ImGui.BeginDisabled(conflict || string.IsNullOrWhiteSpace(editCurrencyName) || editCurrencyName.Length > 80);
            if (ActionButton("Save currency name")) Mutate("PATCH", $"api/v2/seasons/{community.Id}/currency", new CurrencyEdit(editCurrencyName, community.Currency.Symbol), ETag("currency", community.Currency.Id, editCurrencyVersion));
            ImGui.EndDisabled();
        }
    }
    private void ApplyHomeSuccess(CommandRequest request, string json)
    {
        if (request.Operation.Kind == CommandKind.PublishAnnouncement)
        {
            var submitted = JsonSerializer.Deserialize<AnnouncementCreate>(request.Json!, FoundationClient.Json)!;
            if (announcementTitle == submitted.Title && announcementBody == submitted.Body) announcementTitle = announcementBody = "";
            announcementPostError = ""; InvalidateAnnouncements(); return;
        }
        if (community == null) return;
        if (request.Operation.Kind is CommandKind.SetSeasonLogo or CommandKind.RemoveSeasonLogo)
        {
            var updated = JsonSerializer.Deserialize<CommandResult<Season>>(json, FoundationClient.Json)!.Result;
            community = community with { LogoAssetId = updated.LogoAssetId, LogoVersion = updated.LogoVersion };
            logos.Clear(); return;
        }
        if (request.Operation.Kind == CommandKind.EditSeason)
        {
            var updated = JsonSerializer.Deserialize<CommandResult<Season>>(json, FoundationClient.Json)!.Result;
            var submitted = JsonSerializer.Deserialize<SeasonEdit>(request.Json!, FoundationClient.Json)!;
            if (submitted.DiscordInviteUrl != null)
                savedDiscordInvite = discordInviteDraft = updated.DiscordInviteUrl;
            community = updated; communities = communities.Select(x => x.Id == updated.Id ? updated : x).ToArray();
            if (editCommunityName == submitted.Name) editCommunityName = updated.Name;
            if (editDescription == submitted.Description) editDescription = updated.Description;
            savedCommunityName = updated.Name; savedHomeDescription = updated.Description; editCommunityVersion = updated.Version;
        }
        if (request.Operation.Kind == CommandKind.EditCurrency)
        {
            var updated = JsonSerializer.Deserialize<CommandResult<AmorRP.Contracts.Currency.Currency>>(json, FoundationClient.Json)!.Result;
            var submitted = JsonSerializer.Deserialize<CurrencyEdit>(request.Json!, FoundationClient.Json)!;
            community = community with { Currency = updated };
            if (editCurrencyName == submitted.Name) editCurrencyName = updated.Name;
            savedCurrencyName = updated.Name; editCurrencyVersion = updated.Version;
        }
    }
    private void ClearHomeViews()
    {
        ResetWorldGuide();
        homeDraftLoaded = false; editCommunityName = savedCommunityName = savedHomeDescription = savedCurrencyName = "";
        discordInviteDraft = savedDiscordInvite = "";
        ClearSelectedAnnouncements();
    }
}
