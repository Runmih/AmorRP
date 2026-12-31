using AmorRP.Contracts.Currency;
using AmorRP.Contracts.Permits;
using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Features.Shell;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private const string ManagePermitListings = "permits.list.manage";
    private readonly BackgroundRefresh<PermitShop> permitsRefresh = new(TimeSpan.FromSeconds(12));
    private PermitShop? permitShop;
    private string permitBasePrice = "", permitFeedback = "";
    private bool permitEnabled, permitTabRequested;
    private Guid? selectedSlave;
    private bool CanNominatePermit => Owner || community?.MyCapabilities.Contains(ManagePermitListings) == true;

    private string PermitsPath => $"api/v2/seasons/{community!.Id}/permits";

    private void ClearPermits()
    {
        permitsRefresh.Reset();
        permitShop = null;
        permitBasePrice = permitFeedback = "";
        permitEnabled = permitTabRequested = false;
        selectedSlave = transferPermit = transferBuyer = null;
    }

    private void NominatePermit(Member member)
    {
        permitFeedback = "";
        permitTabRequested = true;
        Mutate("POST", PermitsPath + "/listings", new PermitListingEdit(member.Character.Id));
        OpenWorkspace(WorkspaceKind.Shop);
    }


    private void ReadPermitShop()
    {
        var now = DateTimeOffset.UtcNow;
        if (permitsRefresh.TryCollect(now, dataGeneration, out var result))
        {
            if (result.Permits.FirstOrDefault(permit => permit.CharacterId == session?.Character.Id && permit.Private) is { } own
                && permitShop?.Permits.Any(permit => permit.Id == own.Id) != true)
                feedback.AddHistory("Slave registration", $"{own.OwnerName} became your owner. See Home Overview.", now);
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
        if (permitFeedback.Length > 0) Wrapped(permitFeedback);
        if (permitShop == null) return;
        var disabled = !permitEnabled;
        if (ImGui.Checkbox("Disable slaves", ref disabled)) permitEnabled = !disabled;
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 9);
        ImGui.InputText("Base price", ref permitBasePrice, 21, ImGuiInputTextFlags.CharsDecimal);
        var valid = WholeUnits.TryNormalize(permitBasePrice, out var normalized, out var price) && price > 0;
        var unchanged = normalized == permitShop.Policy.BasePrice && permitEnabled == permitShop.Policy.Enabled;
        ImGui.BeginDisabled(!valid || unchanged);
        if (ActionButton("Save slave settings")) Mutate("PUT", PermitsPath + "/policy", new PermitPolicy(normalized, permitEnabled));
        ImGui.EndDisabled();
        ImGui.TextDisabled("Disabling preserves all listings and ownership.");
        ImGui.Separator();
        CleanupSlaves("Clear slave listings", "listings", "Remove every public offer in this season? Existing ownership stays intact.");
        CleanupSlaves("Release all slaves", "ownership", "Release all owned slaves in this season and cancel pending transfers? Payments will not be reversed.");
    }

    private void CleanupSlaves(string label, string action, string warning)
    {
        if (ImGui.Button(label)) ImGui.OpenPopup(label);
        if (!UiPanels.BeginDismissiblePopup(label, 26, 12)) return;
        Wrapped(warning);
        if (ActionButton("Confirm"))
        {
            Mutate("PUT", PermitsPath + "/policy", permitShop!.Policy with { Cleanup = action });
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    private void DrawPermits()
    {
        ReadDirectory();
        var shop = permitShop!;
        var me = session!.Character.Id;
        var mine = shop.Listings.FirstOrDefault(x => x.CharacterId == me && x.Status == "listed");
        var owned = shop.Permits.Where(x => x.OwnerId == me).ToArray();
        var available = shop.Listings.Where(x => x.Status == "listed").ToArray();
        if (mine != null || !shop.Permits.Any(x => x.CharacterId == me))
        {
            if (UiPanels.HeadingButton("Slaves", mine == null ? "Offer yourself as a slave" : "Remove offer", "SelfListing", WriteBlocked))
            {
                if (mine != null) Mutate("PUT", PermitsPath + "/listings/mine", new PermitListingConsent(false), mine.Etag);
                else ImGui.OpenPopup("List yourself");
            }
            if (UiPanels.BeginDismissiblePopup("List yourself", 28, 15))
            {
                Wrapped("Anyone can buy you. The buyer receives all available coins and transferable items and pays your debts plus the base price. Reserved assets and worn armor stay with you. You can remove your offer before purchase.");
                if (ActionButton("List my character"))
                {
                    Mutate("POST", PermitsPath + "/listings", new PermitListingEdit(me));
                    ImGui.CloseCurrentPopup();
                }
                ImGui.SameLine();
                if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
                ImGui.EndPopup();
            }
        }
        if (permitFeedback.Length > 0) Wrapped(permitFeedback);
        DrawRefreshState(permitsRefresh, "Slaves");
        if (!available.Any(x => x.CharacterId == selectedSlave) && !owned.Any(x => x.CharacterId == selectedSlave))
            selectedSlave = available.FirstOrDefault()?.CharacterId ?? owned.FirstOrDefault()?.CharacterId;
        if (!ImGui.BeginTable("SlaveDirectory", 2, ImGuiTableFlags.Resizable | ImGuiTableFlags.BordersInnerV)) return;
        ImGui.TableSetupColumn("Players", ImGuiTableColumnFlags.WidthStretch, .34f);
        ImGui.TableSetupColumn("Details", ImGuiTableColumnFlags.WidthStretch, .66f);
        ImGui.TableNextColumn();
        ImGui.BeginChild("SlaveMembers", new(0, 0), true);
        DrawSlaveRows("Available slaves", available.Select(x => (x.CharacterId, x.CharacterName)).ToArray());
        DrawSlaveRows("Owned slaves", owned.Select(x => (x.CharacterId, x.CharacterName)).ToArray());
        ImGui.EndChild();
        ImGui.TableNextColumn();
        ImGui.BeginChild("SlaveDetails", new(0, 0), true);
        if (available.FirstOrDefault(x => x.CharacterId == selectedSlave) is { } listing)
            DrawSlavePurchase(shop, listing, me);
        else if (owned.FirstOrDefault(x => x.CharacterId == selectedSlave) is { } slave)
        {
            DrawSectionHeading(slave.CharacterName);
            ImGui.PushID(slave.Id.ToString());
            if (ImGui.Button("Release")) ImGui.OpenPopup("Release slave");
            if (UiPanels.BeginDismissiblePopup("Release slave", 24, 10))
            {
                Wrapped($"Release {slave.CharacterName}? This does not reverse the purchase.");
                if (ActionButton("Confirm release"))
                {
                    Mutate("DELETE", PermitsPath + "/" + slave.Id, null);
                    ImGui.CloseCurrentPopup();
                }
                ImGui.SameLine();
                if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
                ImGui.EndPopup();
            }
            DrawPermitTransferDraft(slave);
            Wrapped($"Owned since {slave.RegisteredAt.LocalDateTime:g}");
            ImGui.PopID();
        }
        else ImGui.TextDisabled("No available or owned slaves.");
        if (directory.FirstOrDefault(x => x.Id == selectedSlave) is { } member)
        {
            ImGui.Separator();
            Wrapped($"{member.World} · {member.State}");
            if (member.Availability is { } rp)
            {
                if (rp.Location.Length > 0) Wrapped(rp.Location);
                if (rp.Message.Length > 0) Wrapped(rp.Message);
            }
            if (members.FirstOrDefault(x => x.Character.Id == member.Id) is { Description.Length: > 0 } profile)
                Wrapped(profile.Description);
        }
        DrawPermitTransferOffers();
        ImGui.EndChild();
        ImGui.EndTable();
    }

    private void DrawSlaveRows(string title, (Guid Id, string Name)[] rows)
    {
        DrawSectionHeading($"{title} ({rows.Length})");
        if (rows.Length == 0 || !ImGui.BeginTable(title, 1, ListRows)) return;
        foreach (var row in rows)
        {
            ImGui.TableNextColumn();
            if (SelectListRow(row.Name.Replace("##", "# #") + "###slave" + row.Id, selectedSlave == row.Id, true))
                selectedSlave = row.Id;
        }
        ImGui.EndTable();
    }

    private void DrawSlavePurchase(PermitShop shop, PermitListing listing, Guid me)
    {
        var currency = community!.Currency.Name;
        DrawSectionHeading(listing.CharacterName);
        ImGui.PushID(listing.CharacterId.ToString());
        if (listing.CharacterId == me) ImGui.TextDisabled("Your offer");
        else if (ImGui.Button("Purchase")) ImGui.OpenPopup("Purchase slave");
        if (UiPanels.BeginDismissiblePopup("Purchase slave", 28, 15))
        {
            Wrapped($"Buy {listing.CharacterName}? You receive their available currency and transferable items. You pay {shop.Policy.BasePrice} plus {listing.Debt} debt, less {listing.Wealth} assets. Net cost {listing.Total} {currency}.");
            if (ActionButton("Confirm purchase"))
            {
                Mutate("POST", PermitsPath + "/purchases", new PermitPurchase(listing.CharacterId, null, listing.Total), listing.Etag);
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        ImGui.PopID();
        if (!ImGui.BeginTable("SlavePrice", 3, ListRows)) return;
        ImGui.TableSetupColumn("Debts / Assets");
        ImGui.TableSetupColumn("Base price");
        ImGui.TableSetupColumn("Total");
        ImGui.TableHeadersRow();
        ImGui.TableNextColumn();
        Wrapped($"{listing.Debt} / {listing.Wealth} {currency}");
        ImGui.TableNextColumn();
        Wrapped($"{shop.Policy.BasePrice} {currency}");
        ImGui.TableNextColumn();
        Wrapped($"{listing.Total} {currency}");
        ImGui.EndTable();
    }

    private void DrawOwnPermitNotice()
    {
        ReadPermitShop();
        if (permitShop?.Policy.Enabled == true && permitShop.Permits.FirstOrDefault(x => x.CharacterId == session!.Character.Id) is { } own)
            Wrapped($"Your owner is {own.OwnerName}.");
    }

    private void ApplyPermitSuccess(CommandRequest request, string json)
    {
        permitFeedback = "";
        if (request.Operation.Kind == CommandKind.EditPermitPolicy)
        {
            var policy = ReadCommand<PermitPolicy>(json);
            if (permitShop != null) permitShop = permitShop with { Policy = policy };
            permitBasePrice = policy.BasePrice;
            permitEnabled = policy.Enabled;
        }
        if (request.Operation.Kind == CommandKind.OfferPermitTransfer) transferPermit = null;
        permitsRefresh.Invalidate();
    }
}
