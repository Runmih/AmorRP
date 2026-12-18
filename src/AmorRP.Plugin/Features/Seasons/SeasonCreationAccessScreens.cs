using AmorRP.Contracts.Auth;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private const string CreationPermissionsPath = "api/v2/seasons/creation-permissions";
    private readonly BackgroundRefresh<SeasonCreationPermission?> creationPermissionRefresh = new(TimeSpan.FromSeconds(20));
    private SeasonCreationPermission? creationPermission;
    private bool? creationPermissionDraft;
    private string? creationPermissionDraftEtag;
    private string creationPermissionReason = "";
    private SeasonCreationPermissionPage creationRoster = new([], null);
    private Character? globalRosterSelection;
    private bool creationRosterRequested;

    private void ResetCreationPermissionEditor()
    {
        creationPermissionRefresh.Reset();
        creationPermission = null;
        creationPermissionDraft = null;
        creationPermissionDraftEtag = null;
        creationPermissionReason = "";
    }

    private void ResetCreationRoster()
    {
        creationRoster = new([], null);
        globalRosterSelection = null;
        creationRosterRequested = false;
        ResetCreationPermissionEditor();
    }

    private void ReadCreationRoster(bool search = false, bool more = false)
    {
        if (!IsSeasonAdministrator || Busy || origin is not { } uri || session is not { } actor
            || (creationRosterRequested && !search)) return;
        var query = more ? appliedMemberSearch : memberSearch.Trim();
        var cursor = more ? creationRoster.NextCursor : null;
        creationRosterRequested = true;
        Start(async ct =>
        {
            var page = await ReadCreationPermissionsAsync(uri, actor.AccessToken, query, cursor, ct);
            return () =>
            {
                if (!IsSeasonAdministrator || community != null) return;
                appliedMemberSearch = query;
                creationRoster = more ? page with { Items = [.. creationRoster.Items, .. page.Items] } : page;
            };
        }, "Loading members…");
    }

    private Task<SeasonCreationPermissionPage> ReadCreationPermissionsAsync(Uri uri, string token, string query, string? cursor, CancellationToken ct) =>
        client.GetAsync<SeasonCreationPermissionPage>(uri, CreationPermissionsPath + "?search=" + Uri.EscapeDataString(query)
            + (cursor == null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)), token, ct);

    private async Task<SeasonCreationPermission?> ReadCreationPermissionAsync(Uri uri, string token, Character target, CancellationToken ct)
    {
        var query = target.DisplayName + " " + target.HomeWorldName;
        string? cursor = null;
        do
        {
            var page = await ReadCreationPermissionsAsync(uri, token, query, cursor, ct);
            if (page.Items.FirstOrDefault(row => row.Character.Id == target.Id) is { } permission) return permission;
            cursor = page.NextCursor;
        } while (cursor != null);
        return null;
    }

    private void DrawCreationPermission(Character target)
    {
        if (!IsSeasonAdministrator || origin is not { } uri || session is not { } actor) return;
        var now = DateTimeOffset.UtcNow;
        if (creationPermissionRefresh.TryCollect(now, dataGeneration, out var result)) creationPermission = result;
        if (!SessionRenewalInProgress)
            creationPermissionRefresh.Start(now, dataGeneration, requests.Token, ct => ReadCreationPermissionAsync(uri, actor.AccessToken, target, ct));
        DrawRefreshState(creationPermissionRefresh, "Season creation permission");
        if (creationPermission is not { } permission || permission.Character.Id != target.Id)
        {
            if (creationPermissionRefresh.HasLoaded) ImGui.TextDisabled("Season creation permission is unavailable for this character.");
            return;
        }

        var canCreate = creationPermissionDraft ?? permission.CanCreate;
        ImGui.BeginDisabled(permission.IsAdministrator || WriteBlocked || Busy);
        if (ImGui.Checkbox("May create seasons", ref canCreate))
        {
            creationPermissionDraft = canCreate == permission.CanCreate ? null : canCreate;
            creationPermissionDraftEtag = permission.Etag;
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(permission.IsAdministrator ? "Granted automatically to configured server administrators."
                : "Applies across all seasons. Allows this character to create drafts.");
        if (creationPermissionDraft is not { } requested || permission.IsAdministrator) return;
        if (creationPermissionDraftEtag != permission.Etag)
        {
            Wrapped("Season creation permission changed. Reload it before saving.");
            if (ImGui.SmallButton("Reload season creation permission"))
            {
                creationPermissionDraft = null;
                creationPermissionDraftEtag = null;
                creationPermissionReason = "";
            }
            return;
        }

        FieldLabel("Reason for permission change");
        ImGui.InputText("##SeasonCreatorReason", ref creationPermissionReason, 501);
        ImGui.BeginDisabled(WriteBlocked || Busy || PlainText.Error(creationPermissionReason, 500) != null || creationPermissionReason.Length > 500);
        if (ImGui.Button("Save season creation permission"))
            Mutate("PUT", $"{CreationPermissionsPath}/{target.Id}", new SeasonCreationPermissionEdit(requested, creationPermissionReason), permission.Etag);
        ImGui.EndDisabled();
    }

    private void AcceptCreationPermission(SeasonCreationPermission savedPermission)
    {
        if (memberSelection != savedPermission.Character.Id) return;
        ResetCreationPermissionEditor();
        creationPermission = savedPermission;
    }
}
