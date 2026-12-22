using AmorRP.Contracts.Common;
using AmorRP.Plugin.Services.Api;
using AmorRP.Contracts.History;
using AmorRP.Plugin.Services.Identity;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private void DrawLoginFeedback()
    {
        if (loginFeedback.Length == 0) return;
        Wrapped(loginFeedback);
        if (loginDiagnostic.Length == 0) return;
        if (ImGui.SmallButton("Login details")) ImGui.OpenPopup("LoginDetails");
        if (UiPanels.BeginDismissiblePopup("LoginDetails", 25, 22))
        {
            Wrapped(loginDiagnostic);
            ImGui.EndPopup();
        }
    }
    private string connectionError = "", connectionDiagnostic = "";
    private void DrawSeasonManagementSelection()
    {
        const string create = "Create season";
        var canSelect = CanSelectSeason && communities.Length > 0;
        var style = ImGui.GetStyle();
        var buttonWidth = ImGui.CalcTextSize(create).X + style.FramePadding.X * 2 + style.ItemSpacing.X;
        ImGui.SetNextItemWidth(Math.Max(1, ImGui.GetContentRegionAvail().X - (CanCreateSeasons ? buttonWidth : 0)));
        ImGui.BeginDisabled(!canSelect || WriteBlocked || Busy);
        if (ImGui.BeginCombo("##Season", community?.Name ?? "No season selected"))
        {
            var incoming = tradeInbox.Pending(DateTimeOffset.UtcNow).Select(x => x.CommunityId).ToHashSet();
            foreach (var entry in communities)
            {
                if (!IsSeasonAdministrator && entry.SeasonState == "archived") continue;
                var note = incoming.Contains(entry.Id) ? " • trade request" : announcementUnread.GetValueOrDefault(entry.Id) > 0 ? " • new announcements" : "";
                var state = entry.SeasonState == "draft" ? "Private draft" : entry.SeasonState == "active" ? "Live" : "Archived";
                if (ImGui.Selectable($"{entry.Name} · {state}{note}###community{entry.Id}", selected == entry.Id)
                    && community?.Id != entry.Id) SwitchCommunity(entry);
            }
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        if (!CanCreateSeasons) return;
        ImGui.SameLine();
        ImGui.BeginDisabled(WriteBlocked);
        if (ImGui.Button(create)) OpenCreateCommunity?.Invoke();
        ImGui.EndDisabled();
    }
    private bool showSuccessfulActivity;

    public void DrawActivityLog()
    {
        var pending = session == null ? null : configuration.PendingCommands.FirstOrDefault(
            x => x.Origin == origin?.AbsoluteUri && x.CharacterId == session.Character.Id);
        if (pending != null)
        {
            var running = queuedCommand?.Key == pending.Key || Busy && currentCommand?.Key == pending.Key;
            DrawSectionHeading("Pending action");
            Wrapped(running ? "Saving action…" : "Check this action's result before making another change.");
            Wrapped(UserFeedback.Action(pending.Read()));
            if (ImGui.TreeNode("Pending action details"))
            {
                Wrapped("Operation key: " + pending.Key);
                ImGui.TreePop();
            }
            if (!running)
            {
                ImGui.BeginDisabled(Busy);
                ImGui.BeginDisabled(pending.Read().Operation.Kind == CommandKind.Unknown);
                if (ImGui.Button("Retry original action")) ExecutePending(pending, false, recovering: true);
                ImGui.EndDisabled();
                ImGui.SameLine();
                if (ImGui.Button("Check action result")) CheckReceipt(pending);
                ImGui.EndDisabled();
            }
            ImGui.Spacing();
        }
        if (connectionError.Length > 0)
        {
            Wrapped(connectionError);
            Wrapped(connectionDiagnostic);
            ImGui.BeginDisabled(session == null || Busy || SyncBusy);
            ImGui.EndDisabled();
        }
        if (loginFeedback.Length > 0)
        {
            Wrapped(loginFeedback);
            if (loginDiagnostic.Length > 0) Wrapped(loginDiagnostic);
        }
        ImGui.Checkbox("Show successes and informational entries", ref showSuccessfulActivity);
        var entries = feedback.History.Where(x => showSuccessfulActivity || x.IsError).Reverse().ToArray();
        if (entries.Length == 0)
        {
            ImGui.TextDisabled(showSuccessfulActivity ? "No recent activity." : "No recent errors.");
            return;
        }
        DrawSectionHeading("Recent activity");
        foreach (var message in entries)
        {
            ImGui.PushID(message.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            ImGui.TextDisabled($"{message.CreatedAt.ToLocalTime():HH:mm:ss} · {message.Origin}");
            Wrapped(message.Text);
            if (message.Details.Length > 0 && ImGui.TreeNode("Details"))
            {
                Wrapped(message.Details);
                ImGui.TreePop();
            }
            ImGui.Separator();
            ImGui.PopID();
        }
    }

    private void CheckReceipt(PendingCommand pending)
    {
        var uri = origin!; var token = session!.AccessToken;
        Start(async ct => {
            var receipt = await client.GetAsync<Operation>(uri, $"api/v2/operation-keys/{pending.Key}", token, ct);
            return () => {
                configuration.PendingCommands.Remove(pending); save(); ApplyFormSuccess(pending.Read(), null);
                NoteAuthorizationReceipt(pending.Read(), receipt.Id);
                if (ContextBillFor(pending.Read()) is { } draft)
                {
                    draft.Recorded = true;
                    draft.Feedback = "Bill recorded. See Billing for the payment details.";
                }
                var request = pending.Read();
                if (request.Operation.Handler == CommandHandler.SeasonForm) selected = receipt.CommunityId;
                if (request.Operation.Handler == CommandHandler.Trade && request.AppliesToSeason(community?.Id))
                {
                    nextTradePoll = default;
                    if (request.Operation.Kind == CommandKind.CreateTrade
                        && trades.Any(trade => receipt.ResourceIds.Contains(trade.Id) && !Active(trade)))
                    {
                        outgoingRecipient = null;
                        tradeRequestMessage = "The trade request ended.";
                    }
                }
                actionResult = $"{UserFeedback.Action(request)} · The server recorded the action.";
                actionDiagnostic = "Operation key: " + pending.Key;
                status = "Refreshing current state."; refreshNeeded = true;
            };
        }, "Checking receipt…");
    }
}
