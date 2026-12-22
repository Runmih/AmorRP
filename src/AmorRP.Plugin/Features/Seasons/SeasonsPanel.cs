using AmorRP.Contracts.Inventory;
using AmorRP.Plugin.Services.Game;
using AmorRP.Plugin.Services.Media;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AmorRP.Contracts.Auth;
using AmorRP.Contracts.Seasons;
using AmorRP.Contracts.Currency;
using AmorRP.Contracts.Common;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Identity;
using AmorRP.Plugin.Features.Shell;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Plugin.Services;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel(IPlayerState player, Configuration configuration, Action save, IPartyList party, ITextureProvider textures, IFontAtlas atlas, ITargetManager targets) : IDisposable
{
    private readonly AmorRP.Plugin.Services.Ui.InterfaceFonts interfaceFonts = new(atlas);
    private readonly FoundationClient client = new();
    private readonly RequestCoordinator requests = new();
    private bool Busy => requests.ForegroundBusy;
    private bool SyncBusy => requests.SynchronizationBusy;
    private long viewGeneration => requests.ViewGeneration;
    private long dataGeneration => requests.DataGeneration;
    private readonly Queue<(Func<CancellationToken, Task<Action>> Run, string Message)> reads = new();
    private bool WriteBlocked => !serviceCompatible || currentCommand != null || configuration.PendingCommands.Any(x => x.Origin == origin?.AbsoluteUri && x.CharacterId == session?.Character.Id);
    private bool SessionRenewalInProgress => session != null && saved?.PendingRefreshKey != null && Busy;
    private bool ActionButton(string label, bool mutation = true)
    {
        ImGui.BeginDisabled(mutation && (WriteBlocked || SeasonReadOnly)); var clicked = ImGui.Button(label); ImGui.EndDisabled(); return clicked;
    }
    private string scope = "";
    private readonly SeasonImageCache icons = new(textures, "currency icon", true);
    private readonly SeasonImageCache logos = new(textures, "season logo");
    private DateTimeOffset lastRefresh, nextRefresh;
    private int syncFailures;
    private bool serviceCompatible;
    private string? memberDraftEtag;
    private int policyDraftVersion, editCommunityVersion, editCurrencyVersion;
    private string editDescription = "", editCurrencyName = "";
    private PublicLimits? serviceLimits;
    private string status = "Sign in with XIVAuth to access your seasons.";
    private Uri? origin;
    private SessionTokens? session;
    private SavedSession? saved;
    private PendingCommand? currentCommand, queuedCommand;
    private bool queuedSignOut, queuedRecovery;
    private bool refreshNeeded;
    private DateTimeOffset nextRenewAttempt;
    private Season[] communities = [];
    private Season? community;
    private Member[] members = [];
    private SeasonPolicies? policies;
    private OwnershipTransfer? transfer;
    private string? membersCursor;
    private Guid? selected;
    private string name = "", description = "", currencyName = "Coins", symbol = "C";
    private int initialLetters = 5;
    private Guid? memberSelection;
    private bool grantGameMaster, grantPermitListings, grantGathering, grantBlacksmithing, grantBlacksmithDefinitions, combatAllowed;
    private bool grantCoins, grantPotions, grantRemoval, grantDefinitions, grantGeneralModeration, grantAnnouncements, grantGameplayPermissions, grantGroupCreation, grantGroupManagement, grantCooking, grantCookingDefinitions;
    private bool tradingAllowed = true;
    private string reason = "", delta = "";
    private Balance? selectedMemberBalance;
    private Guid? balanceFor;
    private int nextLetters;

    public void Draw(string backendUrl, bool compactMode = false, WorkspaceKind? workspace = null)
    {
        EnsureScope(backendUrl);
        var world = player.HomeWorld;
        var localName = player.IsLoaded ? player.CharacterName : "";
        var localWorld = player.IsLoaded && world.IsValid ? world.Value.Name.ToString() : "";
        Collect(); CollectSync();
        PumpForeground();
        var busy = Busy;
        if (!busy && session != null && session.AccessExpiresAt < DateTimeOffset.UtcNow.AddMinutes(5) && saved != null && DateTimeOffset.UtcNow >= nextRenewAttempt) Resume(saved);
        if (refreshNeeded && !Busy && !SyncBusy && session != null && session.AccessExpiresAt > DateTimeOffset.UtcNow)
        { refreshNeeded = false; Refresh(); }
        busy = Busy;
        if (!compactMode && workspace == null)
        {
            DrawSettingsWindow(busy, localName, localWorld, world.RowId);
            return;
        }
        if (compactMode && session == null) { Wrapped("Open /amorrp to sign in and select your character."); return; }
        if (!compactMode && session == null) { DrawLogin(busy, localName, localWorld, world.RowId); DrawSharedDialogsOnce(); return; }
        var pending = configuration.PendingCommands.FirstOrDefault(x => x.Origin == origin?.AbsoluteUri && x.CharacterId == session?.Character.Id);
        if (session == null || session.AccessExpiresAt <= DateTimeOffset.UtcNow) return;
        if (session.Character.DisplayName != localName || session.Character.HomeWorldName != localWorld)
        { ImGui.TextWrapped("The verified profile does not match the character currently in game. Wait for XIVAuth to refresh it, then resume login. Existing assets are preserved."); return; }
        if (!Busy && !SyncBusy && pending == null && DateTimeOffset.UtcNow >= nextRefresh && !refreshNeeded) Refresh();
        TickTrades(); icons.Draw(); logos.Draw();
        if (workspace is { } activeWorkspace) { DrawWorkspace(activeWorkspace); return; }
        DrawSeasonState();
        ImGui.BeginChild("ProductContent", System.Numerics.Vector2.Zero, false);
        DrawConsumables();
        ImGui.EndChild();
        DrawSharedDialogsOnce();
    }
    public void EnsureScope(string backendUrl)
    {
        var world = player.HomeWorld;
        var localName = player.IsLoaded ? player.CharacterName : "";
        var localWorld = player.IsLoaded && world.IsValid ? world.Value.Name.ToString() : "";
        var nextScope = backendUrl + "|" + localName + "|" + localWorld;
        if (scope != nextScope)
        {
            Clear(); scope = nextScope;
            if (BackendAddress.TryParse(backendUrl, out var parsed)) origin = parsed;
            saved = configuration.SavedSessions.LastOrDefault(x => x.Origin == origin?.AbsoluteUri && x.DisplayName == localName && x.HomeWorldName == localWorld);
            if (saved != null && localName.Length > 0) Resume(saved);
        }
    }
    private string loginFeedback = "", loginDiagnostic = "";
    private readonly LinkCopyFeedback loginLinkCopy = new();
    private bool showManualSignInLink;
    private bool waitingForBrowser;
    private LoginAttemptCreated? loginAttempt;
    private string loginPairingCode = "";
    private bool loginPairingReady;
    private Guid loginExchangeKey;
    private void ResetLogin()
    {
        loginAttempt = null;
        loginPairingCode = "";
        loginPairingReady = waitingForBrowser = showManualSignInLink = false;
        loginExchangeKey = default;
        loginLinkCopy.Reset();
    }
    private void BeginLogin(string localName, string localWorld, uint worldId, bool copy)
    {
        loginFeedback = loginDiagnostic = ""; ResetLogin();
        var body = new LoginStart(localName, worldId.ToString(System.Globalization.CultureInfo.InvariantCulture), localWorld, saved?.CharacterId);
        var uri = origin!;
        Start(async ct => {
            var created = await client.StartAsync(uri, body, ct);
            return () => {
                if (!XivAuthAuthorization.IsTrusted(created.AuthorizationUrl)) throw new InvalidOperationException("The server returned an untrusted login page.");
                loginAttempt = created; loginExchangeKey = Guid.CreateVersion7(); waitingForBrowser = true;
                Start(async token => { await client.WaitForVerificationAsync(uri, created, token); return () => { waitingForBrowser = false; loginPairingReady = true; }; }, "Waiting for XIVAuth…");
                ShowLoginLink(created.AuthorizationUrl, copy);
            };
        }, "Signing in…");
    }

    private void ShowLoginLink(string url, bool copy)
    {
        loginFeedback = loginDiagnostic = "";
        if (copy)
        {
            showManualSignInLink = !loginLinkCopy.Copy(url);
            return;
        }
        if (!BrowserLinks.TryOpen(url)) loginFeedback = "Could not open your browser. Use Copy sign-in link.";
    }

    private void DrawLoginLinkActions(string localName, string localWorld, uint worldId)
    {
        const string copyLabel = "Copy sign-in link";
        var availableAttempt = waitingForBrowser && loginAttempt is { } attempt && attempt.ExpiresAt > DateTimeOffset.UtcNow
            ? loginAttempt
            : null;
        var openLabel = availableAttempt == null ? "Sign in with XIVAuth" : "Open browser";
        var style = ImGui.GetStyle();
        var available = ImGui.GetContentRegionAvail().X;
        var copyWidth = ImGui.CalcTextSize(copyLabel).X + 2 * style.FramePadding.X;
        var sideBySide = available >= ImGui.CalcTextSize(openLabel).X + 2 * style.FramePadding.X + style.ItemSpacing.X + copyWidth;
        var height = ImGui.GetFrameHeight() * 1.45f;
        var openSize = new Vector2(sideBySide ? available - copyWidth - style.ItemSpacing.X : -1, height);

        ImGui.BeginDisabled(availableAttempt == null && (Busy || origin == null || localName.Length == 0 || localWorld.Length == 0));
        if (LoginAction(openLabel + "###Sign in with XIVAuth", openSize)) UseLink(copy: false);
        if (sideBySide) ImGui.SameLine();
        if (UiPanels.TintedButton(copyLabel, new Vector2(sideBySide ? copyWidth : -1, height),
            loginLinkCopy.Highlight(PluginTheme.SelectedButton))) UseLink(copy: true);
        ImGui.EndDisabled();

        if (loginLinkCopy.IsVisible)
            ImGui.TextColored(LinkCopyFeedback.Green, "Link copied. Paste it into your browser.");
        if (showManualSignInLink && availableAttempt != null)
        {
            Wrapped("Select the link and copy it into your browser.");
            var url = availableAttempt.AuthorizationUrl;
            ImGui.SetNextItemWidth(-1);
            ImGui.InputText("##ManualSignInLink", ref url, Encoding.UTF8.GetByteCount(url) + 1,
                ImGuiInputTextFlags.ReadOnly | ImGuiInputTextFlags.AutoSelectAll);
        }

        void UseLink(bool copy)
        {
            if (availableAttempt != null) ShowLoginLink(availableAttempt.AuthorizationUrl, copy);
            else if (!Busy) BeginLogin(localName, localWorld, worldId, copy);
        }
    }
    private void DrawLogin(bool busy, string localName, string localWorld, uint worldId)
    {
        if (session != null)
        {
            ImGui.TextUnformatted($"{session.Character.DisplayName} @ {session.Character.HomeWorldName}");
            ImGui.BeginDisabled(busy);
            if (ImGui.Button("Sign out this device")) Mutate("DELETE", "api/v2/auth/sessions/current", null, null, signOut: true);
            ImGui.EndDisabled();
            return;
        }

        if (!busy && loginPairingReady && loginAttempt is { } expired && expired.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            ResetLogin();
            loginFeedback = "Login attempt expired. Start again.";
        }

        var font = ImGui.GetFontSize();
        var available = ImGui.GetContentRegionAvail();
        var width = Math.Min(available.X, font * 30);
        var height = font * 17;
        ImGui.SetCursorPos(ImGui.GetCursorPos() + new System.Numerics.Vector2(
            Math.Max(0, (available.X - width) / 2), Math.Max(0, (available.Y - height) / 2)));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new System.Numerics.Vector2(font));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, font * .55f);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new System.Numerics.Vector4(.091f, .098f, .115f, 1));
        ImGui.PushStyleColor(ImGuiCol.Border, new System.Numerics.Vector4(.40f, .33f, .23f, .72f));
        if (ImGui.BeginChild("LoginCard", new System.Numerics.Vector2(Math.Max(1, width), height), true))
        {
            var pairing = loginPairingReady && loginAttempt != null;
            DrawSectionHeading(pairing ? "Pair Amor RP" : "Sign in to Amor RP");
            Wrapped("XIVAuth verifies the character you’re playing so Amor RP can keep your progress tied to that character. Other players can see your verified name and home world.");
            ImGui.Spacing();

            if (busy)
            {
                Wrapped(waitingForBrowser ? "Complete sign-in in your browser." : pairing ? "Pairing your character…" : "Signing in…");
                if (waitingForBrowser) DrawLoginLinkActions(localName, localWorld, worldId);
                DrawCancelLogin();
            }
            else if (pairing && loginAttempt is { } attempt)
            {
                FieldLabel("Pairing code");
                ImGui.SetNextItemWidth(-1);
                var submitted = ImGui.InputTextWithHint("##PairingCode", "Paste the code from your browser", ref loginPairingCode, 64, ImGuiInputTextFlags.EnterReturnsTrue);
                var canSubmit = !string.IsNullOrWhiteSpace(loginPairingCode);
                ImGui.BeginDisabled(!canSubmit);
                if ((LoginAction("Finish login", new Vector2(-1, ImGui.GetFrameHeight() * 1.45f)) || submitted) && canSubmit)
                {
                    var code = loginPairingCode;
                    var key = loginExchangeKey;
                    var uri = origin!;
                    Start(async ct =>
                    {
                        var tokens = await client.ExchangeLoginAsync(uri, attempt, code, key, ct);
                        return () => Accept(tokens);
                    }, "Pairing this plugin…");
                }
                ImGui.EndDisabled();
                DrawCancelLogin();
            }
            else
            {
                var characterLoaded = localName.Length > 0 && localWorld.Length > 0;
                DrawLoginLinkActions(localName, localWorld, worldId);
                if (!characterLoaded) Wrapped("Log into your FFXIV character first.");
            }
            DrawLoginFeedback();
        }
        ImGui.EndChild();
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(2);
    }

    private static bool LoginAction(string label, Vector2 size)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, InventoryGold);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new System.Numerics.Vector4(.96f, .84f, .61f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new System.Numerics.Vector4(.76f, .63f, .36f, 1));
        ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(.15f, .12f, .08f, 1));
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    private void DrawCancelLogin()
    {
        if (!ImGui.SmallButton("Cancel login")) return;
        ClearWork();
        ResetLogin();
        loginFeedback = loginDiagnostic = "";
    }

    public void Tick()
    {
        ExpireFeedback();
        if (session != null && (!player.IsLoaded || !player.HomeWorld.IsValid || session.Character.DisplayName != player.CharacterName || session.Character.HomeWorldName != player.HomeWorld.Value.Name.ToString()))
        { Clear(); return; }
        if (scope.Length > 0 && !scope.StartsWith(ProductServer.Origin + "|", StringComparison.Ordinal)) { Clear(); return; }
        Collect(); CollectSync(); PumpForeground();
        if (session != null && !Busy && saved != null && session.AccessExpiresAt < DateTimeOffset.UtcNow.AddMinutes(5) && DateTimeOffset.UtcNow >= nextRenewAttempt) Resume(saved);
        if (refreshNeeded && !Busy && !SyncBusy && session != null && session.AccessExpiresAt > DateTimeOffset.UtcNow) { refreshNeeded = false; Refresh(); }
        if (session != null && !Busy && !SyncBusy && !WriteBlocked && DateTimeOffset.UtcNow >= nextRefresh) Refresh();
        TickFeatureRefreshes(); TickClasses(); TickCombat(); TickPlaySession(); TickMoodles(); TickFavoriteEvents();
        PumpContextTargetResolution(); TickTradeInbox(); TickTrades(); TickAnnouncements();
    }
    private bool Owner => community != null && session?.Character.Id == community.OwnerCharacterId;
    private bool CanManageGameplay => Owner || community?.MyCapabilities.Contains("members.gameplay.manage") == true;
    private bool CanGeneralModerate => Owner || community?.MyCapabilities.Contains("season.moderate") == true;
    private bool CanAnnounce => Owner || community?.MyCapabilities.Contains("announcements.manage") == true;
    private bool CanCraftPotions => Owner || community?.MyCapabilities.Contains("items.potion.create") == true;
    private bool CanCraftCooking => Owner || community?.MyCapabilities.Contains("items.cooking.create") == true;
    private bool CanDefineCooking => Owner || community?.MyCapabilities.Contains("items.cooking.define") == true;
    private bool CanDefinePotions => Owner || community?.MyCapabilities.Contains("items.potion.define") == true;
    private bool CanCoins => Owner || community?.MyCapabilities.Contains("currency.manage") == true;
    private void Resume(SavedSession entry)
    {
        try {
            nextRenewAttempt = DateTimeOffset.UtcNow.AddMinutes(1);
            saved = entry; selected = saved.SelectedCommunityId; var tokens = saved.Read();
            saved.PendingRefreshKey ??= Guid.CreateVersion7(); save(); var key = saved.PendingRefreshKey.Value;
            Start(async ct => { var renewed = await client.RenewAsync(origin!, tokens, key, ct); return () => Accept(renewed); }, "Renewing saved login…");
        } catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException)
        { status = "Saved login could not be restored. Log in again with XIVAuth."; loginFeedback = status; }
    }
    private void Accept(SessionTokens tokens)
    {
        if (session?.Character.Id != tokens.Character.Id) ResetSeasons();
        requests.ChangeData();
        session = tokens; loginFeedback = loginDiagnostic = ""; ResetLogin();
        saved = configuration.SavedSessions.SingleOrDefault(x => x.Origin == origin!.AbsoluteUri && x.CharacterId == tokens.Character.Id);
        if (saved == null) { saved = new SavedSession { Origin = origin!.AbsoluteUri, CharacterId = tokens.Character.Id }; configuration.SavedSessions.Add(saved); }
        saved.DisplayName = tokens.Character.DisplayName; saved.HomeWorldName = tokens.Character.HomeWorldName;
        saved.ProtectedTokens = SavedSession.Protect(tokens); saved.PendingRefreshKey = null; save();
        status = "Character login saved. Loading seasons…"; refreshNeeded = true;
    }
    private string foregroundActivity = "";

    private void Start(Func<CancellationToken, Task<Action>> run, string message)
    {
        if (requests.StartForeground(run) == null) { if (reads.Count >= 4) reads.Clear(); reads.Enqueue((run, message)); return; }
        status = foregroundActivity = message;
    }
    private void PumpForeground()
    {
        if (Busy) return;
        if (session == null || origin == null) { queuedCommand = null; reads.Clear(); return; }
        if (queuedCommand != null) { var pending = queuedCommand; queuedCommand = null; ExecutePending(pending, queuedSignOut, queuedRecovery); }
        else if (reads.TryDequeue(out var read)) Start(read.Run, read.Message);
    }
    private void StartSync(Func<CancellationToken, Task<Action>> run) => requests.StartSynchronization(run);
    private void CollectSync()
    {
        // Renewal can invalidate the token used by an old read. Collect it only
        // after renewal has applied its result and advanced the data generation.
        if (!requests.TakeSynchronization(SessionRenewalInProgress, out var finished, out var stale)) return;
        if (stale) { refreshNeeded = true; return; }
        if (finished.IsCompletedSuccessfully) { connectionError = connectionDiagnostic = ""; syncFailures = 0; finished.Result(); }
        else
        {
            var error = finished.Exception?.GetBaseException();
            syncFailures = Math.Min(syncFailures + 1, 5);
            nextRefresh = DateTimeOffset.UtcNow.AddSeconds(Math.Min(60, 5 * Math.Pow(2, syncFailures - 1)));
            if (error is InvalidOperationException) serviceCompatible = false;
            status = error is FoundationApiException or InvalidOperationException ? error.Message : "Reconnecting to Amor RP… Your last confirmed information and unfinished edits have been kept.";
            connectionError = status; connectionDiagnostic = UserFeedback.Details(error);
            if (error is FoundationApiException api && api.Status is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.NotFound)
            { ClearCommunityViews(); if (api.Status == System.Net.HttpStatusCode.Unauthorized) session = null; else refreshNeeded = true; }
        }
    }
    private void Collect()
    {
        if (!requests.TakeForeground(out var finished, out var stale)) return;
        if (stale) { currentCommand = null; return; }
        if (finished.IsCompletedSuccessfully) { currentCommand = null; status = "Ready."; finished.Result(); }
        else
        {
            var failure = finished.Exception?.GetBaseException();
            if (session == null)
            {
                if (waitingForBrowser || failure is FoundationApiException { Code: "login_pairing_locked" or "login_not_ready" or "login_expired" })
                    ResetLogin();
                loginFeedback = failure is FoundationApiException or InvalidOperationException ? failure.Message : "Could not reach Amor RP. Wait a moment and try logging in again.";
                loginDiagnostic = UserFeedback.Details(failure);
            }
            nextRefresh = DateTimeOffset.UtcNow.AddMinutes(1);
            status = failure is FoundationApiException or InvalidOperationException ? failure.Message : "Could not reach Amor RP. Your changes have been kept; check the action result before trying again.";
            if (currentCommand == null && session != null)
            {
                connectionError = foregroundActivity.TrimEnd('…', '.') + " · " + status;
                connectionDiagnostic = UserFeedback.Details(failure);
            }
            if (currentCommand != null)
            {
                var failedRequest = currentCommand.Read();
                NoteBadgeSaveFailure(failedRequest, failure);
                if (failedRequest.Operation.Kind == CommandKind.EditPlaySession)
                {
                    playSessionError = status;
                    NoteSessionSaveFailure(failedRequest, status);
                    playSessionRefresh.Invalidate();
                }
                actionResult = $"{UserFeedback.Action(failedRequest)} failed. {status}";
                if (feedback.Latest("action") is { } entry) entry.IsError = true;
                switch (currentCommand.Read().Operation.Handler)
                {
                    case CommandHandler.Member when currentCommand.Read().Operation.Kind == CommandKind.EditMemberDescription:
                        characterDescriptionRefresh.Invalidate();
                        break;
                    case CommandHandler.Shop: shopReceipt = status; shopRefresh.Invalidate(); break;
                    case CommandHandler.Permit: permitFeedback = status; permitsRefresh.Invalidate(); break;
                    case CommandHandler.Policy: policyRefresh.Invalidate(); break;
                    case CommandHandler.Gathering: huntingRefresh.Invalidate(); break;
                }
                if (ContextBillFor(currentCommand.Read()) is { } draft) draft.Feedback = status;
                actionDiagnostic = UserFeedback.Details(failure) + "\nAction ID: " + currentCommand.Key;
                if (currentCommand.Read().Operation.Kind == CommandKind.PublishAnnouncement)
                    announcementPostError = status + (failure is FoundationApiException { OutcomeUncertain: false } ? "" : " Close this window to recover the saved action.");
                NoteAuthorizationFailure(currentCommand.Read(), failure);
            }
            if (!groupLogos.Matches(requestedGroupLogo)) requestedGroupLogo = "";
            NoteAuthorizationReadFailure(failure);
            NoteTradeFailure(currentCommand?.Read(), failure);
            if (failure is FoundationApiException api)
            {
                var commandFailed = currentCommand != null;
                if (api.OutcomeUncertain && commandFailed && feedback.Latest("action") is { } message)
                    message.Text += " This may already have been saved. Use Check action result after reconnecting before trying again.";
                if (!api.OutcomeUncertain && (int)api.Status is >= 400 and < 500 && api.Status != System.Net.HttpStatusCode.TooManyRequests && api.Code != "operation_replay_expired" && currentCommand != null)
                { configuration.PendingCommands.Remove(currentCommand); save(); currentCommand = null; refreshNeeded = session != null; }
                if (api.Status == System.Net.HttpStatusCode.NotFound && !commandFailed && community != null) refreshNeeded = true;
                if (api.Status == System.Net.HttpStatusCode.Unauthorized) { ClearWork(); ClearCommunityViews(); session = null; if (saved != null) { saved.PendingRefreshKey = null; save(); } }
            }
            currentCommand = null;
        }
    }
    private void Mutate(string method, string path, object? body, string? etag = null, bool signOut = false, string? activity = null)
    {
        if (session == null || origin == null || WriteBlocked) return;
        var command = new CommandRequest(method, path, body == null ? null : JsonSerializer.Serialize(body, FoundationClient.Json), etag, Activity: activity);
        if (!SeasonSelection.CanSubmit(community, command))
        {
            if (DraftPreview) actionResult = "Switch to the live season to use this action.";
            return;
        }
        requests.ChangeData();
        var pending = new PendingCommand { Origin = origin.AbsoluteUri, CharacterId = session.Character.Id, Key = Guid.CreateVersion7(), ProtectedRequest = PendingCommand.Protect(command) };
        configuration.PendingCommands.Add(pending); save(); ExecutePending(pending, signOut);
    }
    private void ExecutePending(PendingCommand pending, bool signOut, bool recovering = false)
    {
        if (Busy) { queuedCommand = pending; queuedSignOut = signOut; queuedRecovery = recovering; return; }
        var wireRequest = pending.Read(); var request = wireRequest; currentCommand = pending; var token = session!.AccessToken;
        Start(async ct => {
            var response = await client.CommandWithMetadataAsync(origin!, wireRequest, pending.Key, token, ct);
            return () => {
                configuration.PendingCommands.Remove(pending);
                save();
                status = UserFeedback.Success(request);
                feedback.Clear("action");
                ApplyCommandSuccess(request, response, recovering);
                AcceptBadgeSave(request, response);
                AcceptSessionNoteSave(request);
                if (feedback.Latest("action") == null) actionResult = $"{UserFeedback.Action(request)} · {status}";
                actionDiagnostic = "Operation key: " + pending.Key;
                if (signOut || request.Operation.Handler == CommandHandler.SignOut) { ForgetCurrent(); status = "This device session was revoked. Sign in to reconnect."; }
                else { requests.ChangeData(); RefreshAffected(request); }
            };
        }, UserFeedback.Action(request) + "…");
    }
    private void Refresh()
    {
        var uri = origin!; var token = session!.AccessToken; var selectedId = selected;
        var refreshFeatures = DateTimeOffset.UtcNow >= nextRefresh;
        nextRefresh = DateTimeOffset.UtcNow.AddMinutes(1);
        StartSync(async ct => {
            var capability = await client.GetAsync<CapabilitiesResponse>(uri, "api/v2/capabilities", token, ct);
            ServiceCompatibility.Require(capability, typeof(SeasonsPanel).Assembly.GetName().Version!);
            if (capability.Maintenance) throw new InvalidOperationException(capability.Message);
            var list = new List<Season>(); string? cursor = null;
            do
            {
                var page = await client.GetAsync<SeasonPage>(uri, "api/v2/seasons" + (cursor == null ? "" : "?cursor=" + Uri.EscapeDataString(cursor)), token, ct);
                list.AddRange(page.Items); cursor = page.NextCursor;
            } while (cursor != null);
            var seasons = await client.GetAsync<SeasonContext>(uri, "api/v2/seasons/context", token, ct);
            var observedActive = SeasonSelection.ObservedActive(list, seasons.ActiveSeasonId);
            var active = SeasonSelection.Choose(list, selectedId, observedActive, previouslyActiveSeason, observedSeason, seasons.IsAdministrator);
            return () => {
                var changedCommunity = community?.Id != active?.Id;
                if (active?.SeasonState == "archived") { writingLogComposing = false; editingLetter = null; }
                serviceCompatible = true; serviceLimits = capability.Limits; connectedServerVersion = capability.ServerVersion;
                seasonContext = seasons; previouslyActiveSeason = observedActive; observedSeason = true;
                if (lastRefresh == default && !initialAllowancesEdited) initialLetters = capability.Limits.DefaultLettersPerWeek;
                if (changedCommunity) { ClearCommunityViews(); ClearMemberSearch(); }
                communities = list.ToArray(); community = active; selected = active?.Id;
                if (saved != null) { saved.SelectedCommunityId = selected; save(); }
                if (changedCommunity || refreshFeatures) RefreshCommunityFeatures();
                lastRefresh = DateTimeOffset.UtcNow; nextRefresh = lastRefresh.AddMinutes(1); status = "Data refreshed.";
            };
        });
    }
    private void ForgetCurrent()
    { ResetSeasons(); ClearFavoriteEvents(); ClearAnnouncementNotifications(); ClearWork(); if (saved != null) configuration.SavedSessions.Remove(saved); save(); session = null; saved = null; community = null; communities = []; members = []; ClearCommunityViews(); }
    private void ClearWork()
    {
        if (pendingAuthorizationRead.HasValue) { authorizationResult = "Permission check cancelled. Reload saved permissions to try again."; pendingAuthorizationRead = null; }
        reads.Clear(); queuedCommand = null;
        requests.Reset(); currentCommand = null;
    }
    private void Clear()
    { connectedServerVersion = null; ResetSeasons(); ClearFavoriteEvents(); ClearMemberSearch(); personalNote = savedPersonalNote = noteKey = ""; ClearAnnouncementNotifications(); ClearTradeInbox(); ResetCommunityForms(); ResetLogin(); loginFeedback = loginDiagnostic = ""; syncFailures = 0; scope = ""; serviceCompatible = false; ClearWork(); origin = null; session = null; saved = null; selected = null; community = null; communities = []; members = []; transfer = null; refreshNeeded = false; ClearTransientFeedback(); feedback.ClearHistory(); connectionError = connectionDiagnostic = ""; lastRefresh = default; nextRefresh = default; ClearCommunityViews(); }
    private static void Wrapped(string message) { ImGui.PushTextWrapPos(); ImGui.TextUnformatted(message); ImGui.PopTextWrapPos(); }
    public void Dispose() { ResetHunting(); ClearShop(); ClearContextBilling(); ResetCommunityRefreshes(); worldGuideRefresh.Dispose(); worldArtworkRefresh.Dispose(); worldArtwork.Dispose(); ClearFavoriteEvents(); ClearMemberSearch(); personalNote = savedPersonalNote = noteKey = ""; ClearAnnouncementNotifications(); ClearTradeInbox(); ClearWork(); requests.Dispose(); icons.Dispose(); logos.Dispose(); groupLogos.Dispose(); ClearGroupCardLogos(); interfaceFonts.Dispose(); client.Dispose(); }
}
