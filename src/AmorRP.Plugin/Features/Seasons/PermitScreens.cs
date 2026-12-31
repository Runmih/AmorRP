using Dalamud.Interface;
using AmorRP.Contracts.Currency;
using AmorRP.Contracts.Groups;
using AmorRP.Contracts.Permits;
using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Features.Shell;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Game;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using GroupProfile = AmorRP.Contracts.Groups.Group;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private const string ManagePermitListings = "permits.list.manage";
    private readonly BackgroundRefresh<PermitShop> permitsRefresh = new(TimeSpan.FromSeconds(12));
    private PermitShop? permitShop;
    private string permitBasePrice = "", permitFeedback = "";
    private bool permitEnabled, permitTabRequested;
    private Guid? permitBuyerGroup;
    private CharacterTarget? privatePermitTarget;
    private Member? privatePermitMember;
    private bool openPrivatePermitPopup;
    private readonly BackgroundRefresh<PrivatePermitPrice> privatePriceRefresh = new(TimeSpan.FromSeconds(8));
    private PrivatePermitPrice? privatePermitPrice;
    private Guid? privatePriceGroup;
    private bool CanNominatePermit => Owner || community?.MyCapabilities.Contains(ManagePermitListings) == true;
    public bool CanOfferPrivatePermit => session != null && community != null && !SeasonGameplayUnavailable
        && communityGroups.Any(CanBuyPermitForGroup);

    private string PermitsPath => $"api/v2/seasons/{community!.Id}/permits";

    private void ClearPermits()
    {
        permitsRefresh.Reset();
        permitShop = null;
        permitBasePrice = permitFeedback = "";
        permitEnabled = permitTabRequested = false;
        permitBuyerGroup = transferPermit = transferBuyerGroup = null;
        privatePermitTarget = null;
        privatePermitMember = null;
        openPrivatePermitPopup = false;
        ResetPrivatePrice();
    }

    private void NominatePermit(Member member)
    {
        permitFeedback = "";
        permitTabRequested = true;
        Mutate("POST", PermitsPath + "/listings", new PermitListingEdit(member.Character.Id));
        OpenWorkspace(WorkspaceKind.Shop);
    }

    public void OpenPrivatePermit(CharacterTarget target)
    {
        if (!CanOfferPrivatePermit || session == null || community == null || origin == null) return;
        var uri = origin;
        var seasonId = community.Id;
        var actor = session.Character.Id;
        var token = session.AccessToken;
        privatePermitTarget = target;
        privatePermitMember = null;
        openPrivatePermitPopup = true;
        ResetPrivatePrice();
        permitFeedback = "Finding " + target.Name + "…";
        permitTabRequested = true;
        OpenWorkspace(WorkspaceKind.Shop);
        Start(async ct =>
        {
            var match = await FindSeasonCharacterAsync(uri, token, seasonId, target, ct);
            return () =>
            {
                if (!ReferenceEquals(privatePermitTarget, target) || community?.Id != seasonId) return;
                privatePermitMember = match?.Character.Id == actor ? null : match;
                permitFeedback = privatePermitMember == null ? "Choose another verified character in this season." : "";
            };
        }, "Finding permit participant…");
    }

    private void ReadPermitShop()
    {
        var now = DateTimeOffset.UtcNow;
        if (permitsRefresh.TryCollect(now, dataGeneration, out var result))
        {
            if (result.Permits.FirstOrDefault(permit => permit.CharacterId == session?.Character.Id && permit.Private) is { } own
                && permitShop?.Permits.Any(permit => permit.Id == own.Id) != true)
                feedback.AddHistory("Slave registration", $"{own.GroupName} bought your permit. See Home Overview for the terms.", now);
            if (permitShop == null || permitBasePrice == permitShop.Policy.BasePrice && permitEnabled == permitShop.Policy.Enabled)
            {
                permitBasePrice = result.Policy.BasePrice;
                permitEnabled = result.Policy.Enabled;
            }
            permitShop = result;
        }
        if (origin is { } uri && session is { } actor && !SessionRenewalInProgress)
        {
            var path = PermitsPath;
            permitsRefresh.Start(now, dataGeneration, requests.Token,
                ct => client.GetAsync<PermitShop>(uri, path, actor.AccessToken, ct));
        }
    }

    private void DrawSlaveSettings()
    {
        if (!Owner) return;
        ReadPermitShop();
        DrawSectionHeading(SlaveSettingsLabel);
        DrawRefreshState(permitsRefresh, SlaveSettingsLabel);
        if (permitShop == null) return;
        ImGui.Checkbox("Enable new permits", ref permitEnabled);
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 9);
        ImGui.InputText("Base price", ref permitBasePrice, 21, ImGuiInputTextFlags.CharsDecimal);
        var valid = WholeUnits.TryNormalize(permitBasePrice, out var normalized, out var price) && price > 0;
        var unchanged = normalized == permitShop.Policy.BasePrice && permitEnabled == permitShop.Policy.Enabled;
        ImGui.BeginDisabled(!valid || unchanged);
        if (ActionButton("Save permit settings")) Mutate("PUT", PermitsPath + "/policy", new PermitPolicy(normalized, permitEnabled));
        ImGui.EndDisabled();
    }

    private void DrawPermits()
    {
        ReadPermitShop();
        DrawRefreshState(permitsRefresh, "Permits");
        if (permitFeedback.Length > 0) Wrapped(permitFeedback);
        if (permitShop == null) return;
        var groups = communityGroups.Where(CanBuyPermitForGroup).ToArray();
        DrawPrivatePermitDraft(groups);
        DrawPermitTransferOffers();
        DrawPermitListings(groups);
        if (permitShop.Permits.Length > 0 && ImGui.CollapsingHeader("Registered permits", ImGuiTreeNodeFlags.DefaultOpen))
        {
            foreach (var permit in permitShop.Permits)
            {
                ImGui.PushID(permit.Id.ToString());
                Wrapped(permit.CharacterName + " · " + permit.GroupName);
                if (communityGroups.Any(group => group.Id == permit.GroupId && group.OwnerCharacterId == session!.Character.Id))
                {
                    if (ActionButton("Release character")) Mutate("DELETE", PermitsPath + "/" + permit.Id, null);
                    DrawPermitTransferDraft(permit);
                }
                ImGui.PopID();
            }
        }
    }

    private bool CanBuyPermitForGroup(GroupProfile group) =>
        group.OwnerCharacterId == session?.Character.Id && CanGroupAction(group, GroupCapabilities.TreasuryWithdraw);

    private bool DrawPermitBuyer(GroupProfile[] groups)
    {
        if (groups.Length == 1) permitBuyerGroup = groups[0].Id;
        var selected = groups.FirstOrDefault(x => x.Id == permitBuyerGroup);
        if (groups.Length > 1 && ImGui.BeginCombo("Buying group", selected?.Name ?? "Choose a group"))
        {
            foreach (var group in groups)
                if (ImGui.Selectable(group.Name.Replace("##", "# #") + "###permitGroup" + group.Id, permitBuyerGroup == group.Id))
                    permitBuyerGroup = group.Id;
            ImGui.EndCombo();
        }
        return groups.Any(x => x.Id == permitBuyerGroup);
    }

    private void DrawPermitListings(GroupProfile[] groups)
    {
        var playerId = session!.Character.Id;
        var mine = permitShop!.Listings.FirstOrDefault(x => x.CharacterId == playerId);
        if (mine is { Status: "listed" })
        {
            ImGui.TextUnformatted($"Your listing · {mine.Total} {community!.Currency.Name}");
            if (ActionButton("Remove offer"))
                Mutate("PUT", PermitsPath + "/listings/mine", new PermitListingConsent(false), mine.Etag);
            ImGui.Spacing();
        }

        else if (permitShop.Policy.Enabled && !permitShop.Permits.Any(x => x.CharacterId == playerId && x.ReleasedAt == null))
        {
            const string popup = "Offer yourself as a slave?";
            if (ActionButton("Offer yourself as a slave")) ImGui.OpenPopup(popup);
            if (UiPanels.BeginDismissiblePopup(popup, 27, 16))
            {
                Wrapped("Your character will be listed publicly. You can remove the offer until a group buys your permit.");
                Wrapped($"The group pays {permitShop.Policy.BasePrice} {community!.Currency.Name} plus all outstanding debt. Your available currency goes to its treasury. Reserved funds and items stay with you.");
                Wrapped("The group gains Trusted billing until it releases you.");
                if (ActionButton("List my character"))
                {
                    Mutate("POST", PermitsPath + "/listings", new PermitListingEdit(playerId));
                    ImGui.CloseCurrentPopup();
                }
                ImGui.SameLine();
                if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
                ImGui.EndPopup();
            }
        }

        var listings = permitShop.Listings.Where(x => x.Status == "listed" && permitShop.Policy.Enabled).ToArray();
        if (listings.Length == 0)
        {
            ImGui.TextDisabled(permitShop.Policy.Enabled ? "No active listings." : "The shop is closed.");
            return;
        }

        var hasBuyer = DrawPermitBuyer(groups);
        if (groups.Length == 0) ImGui.TextDisabled("Purchases use a group treasury and require a group owner.");
        ImGui.TextUnformatted($"Available players ({listings.Length}) · Base price {permitShop.Policy.BasePrice} {community!.Currency.Name}");
        if (!ImGui.BeginTable("PermitListings", 4, ListRows)) return;
        ImGui.TableSetupColumn("Character", ImGuiTableColumnFlags.WidthStretch, 0.55f);
        ImGui.TableSetupColumn("Wealth / debt", ImGuiTableColumnFlags.WidthStretch, 0.45f);
        ImGui.TableSetupColumn("Total price", ImGuiTableColumnFlags.WidthStretch, 0.45f);
        ListActionsColumn(2);
        ImGui.TableHeadersRow();
        foreach (var listing in listings)
        {
            ImGui.PushID(listing.CharacterId.ToString());
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(listing.CharacterName);
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            var debt = Int128.Parse(listing.Total) - Int128.Parse(permitShop.Policy.BasePrice);
            ImGui.TextUnformatted($"{listing.Wealth} / {debt}");
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted($"{listing.Total} {community!.Currency.Name}");
            ImGui.TableNextColumn();
            if (listing.CharacterId != playerId && groups.Length > 0)
            {
                ImGui.BeginDisabled(!hasBuyer);
                if (ImGui.Button("Buy")) ImGui.OpenPopup("Buy permit");
                ImGui.EndDisabled();
                if (UiPanels.BeginDismissiblePopup("Buy permit", 24, 12))
                {
                    if (groups.FirstOrDefault(g => g.Id == permitBuyerGroup) is { } buyer)
                    {
                        Wrapped($"{buyer.Name} pays {listing.Total} {community.Currency.Name} for {listing.CharacterName}, including {debt} in debt, and receives their available funds (currently {listing.Wealth}).");
                        if (ActionButton("Buy permit"))
                        {
                            Mutate("POST", PermitsPath + "/purchases", new PermitPurchase(listing.CharacterId, buyer.Id, listing.Total), listing.Etag);
                            ImGui.CloseCurrentPopup();
                        }
                        ImGui.SameLine();
                    }
                    if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
                    ImGui.EndPopup();
                }
            }
            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    private void DrawPrivatePermitDraft(GroupProfile[] groups)
    {
        const string id = "PrivatePermitPurchase";
        if (openPrivatePermitPopup)
        {
            openPrivatePermitPopup = false;
            ImGui.OpenPopup(id);
        }
        if (!UiPanels.BeginDismissiblePopup(id, 28, 22)) return;
        if (privatePermitTarget == null || UiPanels.HeadingButton("Private slave trade", "Close", "ClosePrivatePermit"))
            ImGui.CloseCurrentPopup();
        else if (privatePermitMember is { } target && permitShop!.Policy.Enabled)
        {
            Wrapped(target.Character.DisplayName);
            if (DrawPermitBuyer(groups) && permitBuyerGroup is { } groupId)
                DrawPrivatePermitPrice(target.Character.Id, groupId);
        }
        else if (!permitShop!.Policy.Enabled) Wrapped("The Slave shop is closed.");
        else Wrapped(permitFeedback);
        ImGui.EndPopup();
    }

    private void ResetPrivatePrice()
    {
        privatePriceRefresh.Reset();
        privatePermitPrice = null;
        privatePriceGroup = null;
    }

    private void DrawPrivatePermitPrice(Guid characterId, Guid groupId)
    {
        if (privatePriceGroup != groupId)
        {
            ResetPrivatePrice();
            privatePriceGroup = groupId;
        }
        var now = DateTimeOffset.UtcNow;
        if (privatePriceRefresh.TryCollect(now, dataGeneration, out var price)) privatePermitPrice = price;
        if (origin is { } uri && session is { } actor && !SessionRenewalInProgress)
        {
            var query = PermitsPath + $"/private-purchases?characterId={characterId}&groupId={groupId}";
            privatePriceRefresh.Start(now, dataGeneration, requests.Token,
                ct => client.GetAsync<PrivatePermitPrice>(uri, query, actor.AccessToken, ct));
        }
        DrawRefreshState(privatePriceRefresh, "Price");
        if (privatePermitPrice is not { } quote) return;
        Wrapped($"Price {quote.Total} {community!.Currency.Name} · base {quote.BasePrice}");
        if (!quote.CanAfford) { Wrapped("Your buying group cannot afford this permit."); return; }
        if (ActionButton("Enslave"))
            Mutate("POST", PermitsPath + "/private-purchases", new PermitPurchase(characterId, groupId, quote.Total));
    }

    private void DrawOwnPermitNotice()
    {
        ReadPermitShop();
        if (permitShop?.Permits.FirstOrDefault(permit => permit.CharacterId == session!.Character.Id) is not { } own) return;
        BeginContentCard("OwnPermit", "Slave registration");
        Wrapped($"{own.GroupName} holds your permit. Bills from this group are automatically trusted while it is active.");
        if (own.Private) Wrapped("A private purchase transfers your available coins and items to the buyer and pays your outstanding debt.");
        EndContentCard();
    }

    private void ApplyPermitSuccess(CommandRequest request, string json)
    {
        var purchased = request.Operation.Kind is CommandKind.BuyPermit or CommandKind.BuyPrivatePermit or CommandKind.ConsentPermitOffer ? ReadCommand<OwnershipPermit>(json) : null;
        permitFeedback = request.Operation.Kind switch
        {
            CommandKind.EditPermitPolicy => "",
            CommandKind.NominatePermit => "Character listed.",
            CommandKind.BuyPermit => "Purchased " + purchased!.CharacterName + ".",
            CommandKind.CreatePermitOffer => "Registration offer sent.",
            CommandKind.ConsentPermitOffer or CommandKind.BuyPrivatePermit => "Private purchase completed.",
            CommandKind.WithdrawPermitOffer => "Offer closed.",
            CommandKind.ReleasePermit => "The character was released.",
            CommandKind.OfferPermitTransfer => "Transfer offer sent.",
            CommandKind.ApprovePermitTransfer => "Transfer approved.",
            CommandKind.AcceptPermitTransfer => "Permit transferred.",
            CommandKind.CancelPermitTransfer => "Transfer offer closed.",
            _ => "Permit changes saved."
        };
        if (purchased is { } permit && permitShop != null)
        {
            permitShop = permitShop with
            {
                Offers = permitShop.Offers.Where(offer => offer.CharacterId != permit.CharacterId).ToArray(),
                Listings = permitShop.Listings.Where(listing => listing.CharacterId != permit.CharacterId).ToArray(),
                Permits = permitShop.Permits.Where(x => x.Id != permit.Id).Append(permit).ToArray()
            };
            privatePriceRefresh.Invalidate();
            if (request.Operation.Kind == CommandKind.BuyPrivatePermit) privatePermitTarget = null;
        }
        else if (request.Operation.Kind == CommandKind.OfferPermitTransfer) transferPermit = null;
        else if (request.Operation.Kind == CommandKind.CreatePermitOffer)
        {
            privatePermitMember = null;
            privatePermitTarget = null;
        }
        else if (request.Operation.Kind == CommandKind.EditPermitPolicy)
        {
            var policy = ReadCommand<PermitPolicy>(json);
            if (permitShop != null) permitShop = permitShop with { Policy = policy };
            permitBasePrice = policy.BasePrice;
            permitEnabled = policy.Enabled;
        }
        permitsRefresh.Invalidate();
    }
}
