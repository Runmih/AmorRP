using System.Net;
using AmorRP.Contracts.Seasons;
using AmorRP.Contracts.Trading;
using AmorRP.Plugin.Services.Api;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly TradeInbox tradeInbox = new();
    private Task<Action>? inboxWork;
    private Season[]? inboxCommunities;
    private Guid? inboxCharacter;
    private DateTimeOffset nextInboxPoll;
    private long inboxScope, inboxData;
    private string inboxError = "";

    public int PendingTradeRequests => session == null ? 0 : tradeInbox.Pending(DateTimeOffset.UtcNow).Length;
    public bool HasOutgoingTradeRequest => session != null && ActiveTrade is { State: "invited" } trade
        && trade.Initiator.Character.Id == session.Character.Id && trade.ExpiresAt > DateTimeOffset.UtcNow;
    public string TradeNotificationStatus => inboxError.Length > 0 ? inboxError : tradePollError;

    public void OpenTradeFromLauncher()
    {
        if (ActiveTrade is { State: "open" or "confirming" })
        {
            SetTradeRequestWindow?.Invoke(false);
            OpenTradeWindow?.Invoke();
        }
        else OpenTradeRequests();
    }

    public void OpenTradeRequests()
    {
        nextTradePoll = default;
        SetTradeRequestWindow?.Invoke(true);
    }

    private void TickTradeInbox()
    {
        if (inboxCharacter != session?.Character.Id || !ReferenceEquals(inboxCommunities, communities))
        {
            inboxCharacter = session?.Character.Id; inboxCommunities = communities;
            var changed = tradeInbox.Bind(inboxCharacter, communities.Where(g => !SeasonSelection.ReadOnly(g)).Select(g => g.Id));
            foreach (var trade in trades) tradeInbox.Observe(trade.CommunityId, trade);
            if (changed) nextInboxPoll = default;
        }
        if (inboxWork is { IsCompleted: true })
        {
            var done = inboxWork; inboxWork = null;
            if (done.IsCompletedSuccessfully && inboxData == dataGeneration) done.Result();
            else
            {
                _ = done.Exception;
                if (done.IsCanceled || inboxData != dataGeneration) nextInboxPoll = default;
                else { inboxError = "Trade notifications could not refresh. Retrying shortly."; nextInboxPoll = DateTimeOffset.UtcNow.AddSeconds(30); }
            }
        }
        if (inboxWork != null || session == null || origin == null || !serviceCompatible || currentCommand != null
            || session.AccessExpiresAt <= DateTimeOffset.UtcNow || DateTimeOffset.UtcNow < nextInboxPoll) return;
        // The selected community already has its normal trade poll. Read only the
        // other joined communities, once per 15 seconds, without touching UI drafts.
        var ids = communities.Where(g => g.Id != community?.Id && !SeasonSelection.ReadOnly(g)).Select(g => g.Id).ToArray();
        nextInboxPoll = DateTimeOffset.UtcNow.AddSeconds(15);
        if (ids.Length == 0) { inboxError = ""; return; }
        var uri = origin; var token = session.AccessToken; var ct = requests.Token;
        var epoch = inboxScope; var actor = session.Character.Id;
        inboxData = dataGeneration;
        inboxWork = Task.Run(async () =>
        {
            var results = new List<(Guid Season, Trade? Trade)>();
            var refreshMembership = false;
            foreach (var id in ids)
            {
                try
                {
                    var page = await client.GetAsync<TradePage>(uri, $"api/v2/seasons/{id}/trades?limit=1", token, ct);
                    var latest = page.Items.FirstOrDefault();
                    if (latest != null && latest.CommunityId != id) throw new InvalidOperationException("Trade response belongs to another community.");
                    results.Add((id, latest));
                }
                catch (FoundationApiException error) when (error.Status is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
                { results.Add((id, null)); refreshMembership = true; }
            }
            return (Action)(() =>
            {
                if (epoch != inboxScope || actor != session?.Character.Id || uri != origin) return;
                foreach (var result in results)
                    if (result.Season != community?.Id) tradeInbox.Observe(result.Season, result.Trade);
                if (refreshMembership) refreshNeeded = true;
                inboxError = "";
            });
        }, ct);
    }

    private void ClearTradeInbox()
    {
        inboxScope++; tradeInbox.Clear(); inboxCommunities = null; inboxCharacter = null; inboxError = ""; nextInboxPoll = default;
        if (inboxWork != null) _ = inboxWork.ContinueWith(t => { _ = t.Exception; }, TaskScheduler.Default);
        inboxWork = null;
    }
}
