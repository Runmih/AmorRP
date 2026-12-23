using AmorRP.Contracts.Discord;
using AmorRP.Plugin.Services.Ui;
using AmorRP.Contracts.Groups;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;
using GroupProfile = AmorRP.Contracts.Groups.Group;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<DiscordPlayerState> discordPlayerRefresh = new(TimeSpan.FromSeconds(15));
    private readonly BackgroundRefresh<DiscordGroupState> discordGroupRefresh = new(TimeSpan.FromSeconds(15));
    private DiscordRewardPolicy? discordPolicy, savedDiscordPolicy;
    private string? discordCeilingText;
    private DiscordPlayerState? discordPlayer;
    private DiscordGroupState? discordGroup;
    private DiscordCode? discordPlayerCode, discordGroupCode;
    private Guid? discordGroupId;

    private void ResetDiscordViews()
    {
        discordPlayerRefresh.Reset();
        discordGroupRefresh.Reset();
        discordPlayer = null;
        discordGroup = null;
        discordGroupId = null;
        discordPlayerCode = discordGroupCode = null;
        discordBrowserCopy.Reset();
        discordPolicy = savedDiscordPolicy = null;
        discordCeilingText = null;
    }

    private string DiscordPath => $"api/v2/seasons/{community!.Id}/discord";

    private void TickDiscordSettings()
    {
        var now = DateTimeOffset.UtcNow;
        if (discordPlayerRefresh.TryCollect(now, dataGeneration, out var result))
        {
            discordPlayer = result;
            if (result.Linked || !result.Available) discordPlayerCode = null;
            if (discordPolicy == savedDiscordPolicy)
            {
                discordPolicy = result.Policy;
                discordCeilingText = null;
            }
            savedDiscordPolicy = result.Policy;
        }
        if (session == null || origin == null || SessionRenewalInProgress) return;
        var uri = origin;
        var token = session.AccessToken;
        var path = DiscordPath;
        discordPlayerRefresh.Start(now, dataGeneration, requests.Token,
            ct => client.GetAsync<DiscordPlayerState>(uri, path, token, ct));
    }

    private readonly LinkCopyFeedback discordBrowserCopy = new();

    private string? DiscordBrowserLink(DiscordCode code) =>
        origin is { Scheme: "https" } && code.BrowserTicket is { Length: > 0 } ticket && code.ExpiresAt > DateTimeOffset.UtcNow
            ? new Uri(origin, "auth/discord/start?ticket=" + Uri.EscapeDataString(ticket)).AbsoluteUri : null;

    private void DrawDiscordPlayer()
    {
        TickDiscordSettings();
        var invite = community?.DiscordInviteUrl ?? "";
        DrawSectionHeading("Connections");
        var canLink = discordPlayer is { Available: true, Linked: false }
            && (discordPlayerCode == null || discordPlayerCode.ExpiresAt <= DateTimeOffset.UtcNow);
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Discord writing rewards");
        if (canLink)
        {
            var width = ImGui.CalcTextSize("Link Discord").X + 2 * ImGui.GetStyle().FramePadding.X;
            if (UiPanels.FitsOnLine(width)) ImGui.SameLine(right - width);
            if (ActionButton("Link Discord")) Mutate("POST", DiscordPath + "/link", null);
        }
        if (discordPlayer is { Linked: true } linked)
        {
            ImGui.TextColored(InventoryGold, "Discord linked");
            if (linked.Available) Wrapped($"Writing rewards this week · {linked.Earned:N0} / {linked.WeeklyLimit:N0} {community?.Currency.Name}");
            else ImGui.TextDisabled("Writing rewards are paused.");
            if (ActionButton("Unlink Discord")) Mutate("DELETE", DiscordPath + "/link", null);
            return;
        }
        if (discordPlayer?.Available == true) Wrapped("Earn " + community?.Currency.Name + " for eligible posts in connected Discord channels.");
        else if (discordPlayer != null) ImGui.TextDisabled("Rewards are unavailable this season.");
        else ImGui.TextDisabled("Checking availability…");
        if (invite.Length > 0) DrawJoinDiscordButton(invite);
        if (discordPlayer?.Available != true || canLink || discordPlayerCode is not { } code) return;
        if (DiscordBrowserLink(code) is { } url)
        {
            if (ImGui.Button("Open Discord authorization")) BrowserLinks.TryOpen(url);
            UiPanels.ContinueLine(ImGui.GetFontSize() * 7);
            if (UiPanels.TintedButton("Copy link", System.Numerics.Vector2.Zero, discordBrowserCopy.Highlight(ImGui.GetStyle().Colors[(int)ImGuiCol.Button])))
                discordBrowserCopy.Copy(url);
            Wrapped("Finish in your browser. This page updates automatically.");
            if (ImGui.TreeNode("Use a code instead"))
            {
                DrawDiscordCode(code, "link");
                ImGui.TreePop();
            }
        }
        else DrawDiscordCode(code, "link");
        if (ActionButton("New link")) Mutate("POST", DiscordPath + "/link", null);
    }

    private void DrawDiscordGroup(GroupProfile group)
    {
        if (discordGroupId != group.Id)
        {
            discordGroupId = group.Id;
            discordGroup = null;
            discordGroupCode = null;
            discordGroupRefresh.Reset();
        }
        var now = DateTimeOffset.UtcNow;
        if (discordGroupRefresh.TryCollect(now, dataGeneration, out var loaded))
        {
            discordGroup = loaded;
            if (loaded.Connected) discordGroupCode = null;
        }
        TickDiscordSettings();
        var path = GroupPath(group) + "/discord";
        var uri = origin!;
        var token = session!.AccessToken;
        discordGroupRefresh.Start(now, dataGeneration, requests.Token,
            ct => client.GetAsync<DiscordGroupState>(uri, path, token, ct));
        DrawRefreshState(discordGroupRefresh, "Discord connection");
        if (discordGroup is { Connected: true })
        {
            ImGui.TextUnformatted("Connected to Discord");
            if (ActionButton("Disconnect bot")) Mutate("DELETE", path + "/link", null);
        }
        else if (discordPlayer?.Available == true)
        {
            if (ActionButton("Create bot link")) Mutate("POST", path + "/link", null);
            DrawDiscordCode(discordGroupCode, "connect");
        }
        else ImGui.TextDisabled("Discord rewards are disabled for this season.");
    }

    private static void DrawDiscordCode(DiscordCode? code, string verb)
    {
        if (code is not { } active || active.ExpiresAt <= DateTimeOffset.UtcNow) return;
        ImGui.TextWrapped("Use this command on Discord to complete the link within 10 minutes.");
        ImGui.TextUnformatted("/amorrp " + verb);
        ImGui.SameLine();
        if (ImGui.SmallButton("Copy link code")) ImGui.SetClipboardText(active.Code);
    }

    private void DrawDiscordPolicy()
    {
        TickDiscordSettings();
        DrawRefreshState(discordPlayerRefresh, "Discord settings");
        if (discordPolicy is not { } draft) return;
        var enabled = draft.Enabled;
        var coins = draft.CoinsPerPost;
        var minimum = draft.MinimumCharacters;
        var cooldown = draft.CooldownSeconds;
        var weekly = draft.WeeklyLimit;
        var budget = draft.SeasonWeeklyBudget;
        var ceiling = draft.BalanceCeiling;
        ImGui.Checkbox("Enable Discord writing rewards", ref enabled);
        ImGui.InputInt("Coins per eligible post", ref coins);
        ImGui.InputInt("Minimum message length", ref minimum);
        ImGui.InputInt("Cooldown (seconds)", ref cooldown);
        ImGui.InputInt("Weekly coins per player", ref weekly);
        ImGui.InputInt("Season weekly budget", ref budget);
        var ceilingInput = discordCeilingText ?? ceiling.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (ImGui.InputText("Personal balance ceiling", ref ceilingInput, 21, ImGuiInputTextFlags.CharsDecimal))
            discordCeilingText = ceilingInput;
        var validCeiling = long.TryParse(ceilingInput, out var limit) && limit > 0;
        if (validCeiling) ceiling = limit;
        DrawSectionHeading("Welcome rewards");
        Wrapped("Once per Discord account and character each season. Welcome coins count toward the balance ceiling, outside the weekly writing budget.");
        var welcome = draft.WelcomeCoins;
        ImGui.InputInt("Welcome coins", ref welcome);
        var item = DrawRewardItemPicker("Welcome item", draft.WelcomeItem ?? Guid.Empty);
        if (item != Guid.Empty && ImGui.SmallButton("Clear welcome item")) item = Guid.Empty;
        ReadBadgeDesigns();
        var badge = draft.WelcomeBadge;
        if (ImGui.BeginCombo("Welcome badge", badgeDesigns.FirstOrDefault(d => d.Id == badge)?.Title ?? "None"))
        {
            if (ImGui.Selectable("None", badge == null)) badge = null;
            foreach (var design in badgeDesigns)
                if (ImGui.Selectable(design.Title + "###" + design.Id, design.Id == badge)) badge = design.Id;
            ImGui.EndCombo();
        }
        discordPolicy = new(enabled, coins, minimum, cooldown, weekly, budget, ceiling, welcome, item == Guid.Empty ? null : item, badge);
        var valid = validCeiling && welcome is >= 0 and <= 1000000 && welcome <= ceiling && coins is >= 1 and <= 10000 && minimum is >= 10 and <= 2000
            && cooldown is >= 10 and <= 86400 && weekly is >= 1 and <= 1000000 && budget is >= 1 and <= 100000000;
        ImGui.BeginDisabled(!valid || discordPolicy == savedDiscordPolicy);
        if (ActionButton("Save Discord settings")) Mutate("PUT", DiscordPath + "/policy", discordPolicy);
        ImGui.EndDisabled();
    }

    private void ApplyDiscordSuccess(CommandRequest request, string json, bool recovering)
    {
        switch (request.Operation.Kind)
        {
            case CommandKind.SetDiscordPolicy:
                discordPolicy = savedDiscordPolicy = ReadCommand<DiscordRewardPolicy>(json);
                discordCeilingText = null;
                break;
            case CommandKind.CreateDiscordPlayerCode when !recovering:
                discordPlayerCode = ReadCommand<DiscordCode>(json);
                if (DiscordBrowserLink(discordPlayerCode) is { } url && !Dalamud.Utility.Util.IsWine())
                    BrowserLinks.TryOpen(url);
                break;
            case CommandKind.CreateDiscordGroupCode when !recovering && request.AppliesToGroup(discordGroupId):
                discordGroupCode = ReadCommand<DiscordCode>(json);
                break;
            case CommandKind.UnlinkDiscordPlayer:
                discordPlayerCode = null;
                break;
            case CommandKind.UnlinkDiscordGroup when request.AppliesToGroup(discordGroupId):
                discordGroupCode = null;
                break;
        }
        discordPlayerRefresh.Invalidate();
        discordGroupRefresh.Invalidate();
    }
}
