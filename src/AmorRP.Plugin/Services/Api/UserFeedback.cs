using System.Net;
namespace AmorRP.Plugin.Services.Api;

public static class UserFeedback
{
    public static string Error(HttpStatusCode status, string code, string serverMessage) => code switch
    {
        "season_read_only" => "This season is read-only. Select the active season to make changes.",
        "season_creation_required" => "You do not have permission to create seasons.",
        "season_administrator_required" => "Only a server administrator can activate or archive seasons or manage creation permissions.",
        "repayment_pending" => "Coins are being applied to unpaid bills. Try again after automatic repayment finishes.",
        "billing_not_trusted" => "The customer must enable Trusted for automatic billing on this group's profile.",
        "billing_insufficient_funds" => "The customer cannot afford this bill. Nothing was charged; this season does not allow new debt.",
        "billing_cooldown" => "Wait 30 seconds before charging this customer again. Check the previous bill in the records.",
        "bill_identity_mismatch" => "That bill ID already belongs to another charge. Refresh its receipt.",
        "invalid_bill" => "Choose a customer, a positive whole-number amount and a service of up to 100 characters.",
        "treasury_return_unavailable" => "Your balance is full or this return was already collected. Spend some coins, refresh and try again.",
        "group_capability_required" => "You do not have permission for this group action.",
        "group_feature_disabled" => "The season owner has not enabled that group feature.",
        "invalid_group_capability" => "Choose only the available group permissions.",
        "group_owner_protected" => "Group owner permissions are automatic.",
        "group_owner_required" => "Only this group’s owner can edit its contents.",
        "group_membership_required" => "Join this group to read its members and announcements.",
        "group_closed" => "This group is closed to new members.",
        "group_password_invalid" => "That group password is incorrect. Check it and try again.",
        "owned_groups_limit" => "You already own 3 groups. Delete one before creating another.",
        "invalid_event_range" => "Check the event dates and Server Time. The end must be after the start.",
        "authentication_required" or "refresh_reused" or "refresh_superseded" => "Your login has expired. Sign in again to continue.",
        "capability_required" or "owner_required" => "You do not have permission for this action. Ask your season owner for access.",
        "membership_inactive" or "membership_blocked" => "You no longer have access to this season. Contact its owner if you need help.",
        "version_mismatch" or "precondition_required" or "holding_changed" or "definition_changed" => "This information changed since you opened it. Refresh, check the latest values, and try again.",
        "quota_exhausted" => "You have used your weekly crafting limit. You can craft again after the next reset.",
        "insufficient_available_quantity" => "You do not have enough available items or currency. Some may already be reserved for another trade.",
        "combat_restricted" => "Combat actions are disabled for your character in this season.",
        "skill_not_granted" => "Your selected classes do not grant this skill or spell.",
        "invalid_operation_key" => "The server could not identify this action. Check the operation details.",
        "trading_restricted" => "Trading is disabled for one of these characters. Ask the season owner to check Trading permissions.",
        "trade_changed" => "The trade changed. Review the latest offer before accepting it.",
        "trade_busy" => "One of you already has a trade in progress. Finish or cancel it before starting another.",
        "trade_closed" or "trade_not_open" or "trade_not_invited" => "This trade is no longer available. Start a new trade if you still want to exchange items.",
        "trade_already_confirmed" => "You have already confirmed this trade. Waiting for the other player.",
        "letter_locked" => "This written item has been traded and can no longer be edited.",
        "operation_replay_expired" => "This saved action is too old to retry safely. Check your items and balance before trying a new action.",
        "idempotency_mismatch" => "This saved action could not be matched safely. Keep its details and contact support.",
        "login_expired" => "This login attempt expired. Start login again.",
        "login_not_ready" => "Finish verifying in your browser before entering the pairing code.",
        "login_pairing_invalid" => "The pairing code does not match. Check the code shown in your browser and try again.",
        "login_pairing_locked" => "Too many incorrect pairing codes. Start a new login attempt.",
        "rate_limited" => "Too many requests. Please wait a minute before trying again.",
        "identity_provider_unavailable" or "authentication_unavailable" => "XIVAuth is temporarily unavailable. Please try signing in again shortly.",
        "not_found" => "This season, member or item is no longer available. Refresh and select it again.",
        _ => (int)status switch
        {
            401 => "Your login has expired. Sign in again to continue.",
            403 => "You do not have permission for this action.",
            404 => "This feature or item is unavailable. Refresh and try again. If it continues, check that the server is up to date.",
            429 => "Too many requests. Please wait a minute before trying again.",
            >= 500 => "Amor RP is temporarily unavailable or starting up. Please wait a moment; your current information has been kept.",
            // Validation messages are written for users by the server. Never display a bare machine code.
            _ when serverMessage.Length > 0 && serverMessage.Contains(' ') && !serverMessage.Contains("Exception", StringComparison.OrdinalIgnoreCase) => serverMessage,
            _ => "This action could not be completed. Check the details or refresh and try again."
        }
    };

    public static string Action(CommandRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.Activity)) return request.Activity;
        var kind = request.Operation.Kind;
        if (kind == CommandKind.Unknown) return $"{request.Method} {request.Path}";
        var words = System.Text.RegularExpressions.Regex.Replace(kind.ToString(), "(?<=[a-z])(?=[A-Z])", " ");
        return char.ToUpperInvariant(words[0]) + words[1..].ToLowerInvariant();
    }

    public static string Success(CommandRequest request) => request.Operation.Kind switch
    {
        CommandKind.ActivateSeason => "Season activated. The previous season is archived.",
        CommandKind.ArchiveSeason => "Season archived. Its assets and records have been preserved.",
        CommandKind.CreateSeason => "Season created.",
        CommandKind.SetSeasonCreationPermission => "Season creation permission saved.",
        CommandKind.EditSeason => "Season profile saved.",
        CommandKind.EditCurrency => "Currency settings saved.",
        CommandKind.AdjustCurrency => "Currency balance updated.",
        CommandKind.SetSeasonLogo => "Season logo updated.",
        CommandKind.EditSeasonWorld => "World guide saved.",
        CommandKind.SetClassImage => "Class image updated.",
        CommandKind.RemoveClassImage => "Class image removed.",
        CommandKind.SetSeasonWorldImage => "Season artwork updated.",
        CommandKind.RemoveSeasonWorldImage => "Season artwork removed.",
        CommandKind.RemoveSeasonLogo => "Season logo removed.",
        CommandKind.SetCurrencyIcon => "Currency icon updated.",
        CommandKind.RemoveCurrencyIcon => "Currency icon reset.",
        CommandKind.EditMemberDescription => "Character description saved.",
        CommandKind.EditMemberPermissions => "Member permissions saved.",
        CommandKind.EditMemberCraftingLimits => "Crafting limits saved.",
        CommandKind.EditTradingPermission => "Trading permission saved.",
        CommandKind.EditPolicy => "Writing allowance saved.",
        CommandKind.ProposeOwnership => "Ownership transfer proposed.",
        CommandKind.AcceptOwnership => "Season ownership transferred.",
        CommandKind.CancelOwnership => "Ownership transfer cancelled.",
        CommandKind.PublishAnnouncement => "Announcement published.",
        CommandKind.SaveStatusEffect => "Status effect saved.",
        CommandKind.EditEditorFolders => "Shared folders updated.",
        CommandKind.DeleteStatusEffect => "Status effect deleted.",
        CommandKind.RemoveStatusEffectFromSelf => "Cleared the selected status effect from your character.",
        CommandKind.TestStatusEffect => "Status effect applied to your character.",
        CommandKind.UseItem => "Item consumed.",
        CommandKind.CreateRecipe or CommandKind.EditRecipe or CommandKind.RetireRecipe => "Recipe saved.",
        CommandKind.CraftConsumables => "Items crafted and added to your inventory.",
        CommandKind.CreateWriting => "Written item created in your inventory.",
        CommandKind.EditWriting => "Written item saved.",
        CommandKind.CreateBadge or CommandKind.EditBadge => "Badge design saved.",
        CommandKind.ChangeHolding => "Item quantity updated.",
        CommandKind.DeleteHolding or CommandKind.RemoveInventory => "Items removed from the member's inventory.",
        CommandKind.DiscardHolding => "Items discarded. Weekly crafting points have not been refunded.",
        CommandKind.CreateTrade => "Trade request sent. Waiting for the other player to accept.",
        CommandKind.AcceptTrade => "Trade request accepted. Build your offer below.",
        CommandKind.EditTradeOffer => "Your trade offer was saved.",
        CommandKind.ConfirmTrade => "Offer accepted. Both players must complete the final review.",
        CommandKind.ReopenTrade => "Offers unlocked. Both players must accept again.",
        CommandKind.FinalConfirmTrade => "Final confirmation saved. Waiting for the other player.",
        CommandKind.CancelTrade => "Trade cancelled. Your items and currency have been released.",
        CommandKind.EditGroupTrust => "Automatic billing trust saved.",
        CommandKind.EditBillingPolicy => "Billing settings saved.",
        CommandKind.CreateBill => "Bill recorded. Open Billing for its receipt.",
        CommandKind.EditGroupBilling => "Group billing settings saved.",
        CommandKind.SetGroupClockIn => "Group clock-in status saved.",
        CommandKind.DepositTreasury => "Coins deposited into the group treasury.",
        CommandKind.WithdrawTreasury => "Coins withdrawn to your character.",
        CommandKind.CollectTreasuryReturn => "Treasury return collected.",
        CommandKind.EditGroupFeatures => "Group features saved.",
        CommandKind.EditGroupStaff => "Group member permissions saved.",
        CommandKind.MoveGroupStock => "Group storage updated.",
        CommandKind.CreateGroupShift => "Staff shift scheduled.",
        CommandKind.CancelGroupShift => "Staff shift cancelled.",
        CommandKind.DeleteShopProduct => "Shop listing deleted.",
        CommandKind.AcceptPermitTransfer => "Permit transfer completed.",
        CommandKind.CreateGroup => "Group created.",
        CommandKind.EditGroup => "Group profile saved.",
        CommandKind.DeleteGroup => "Group deleted.",
        CommandKind.SetGroupLogo => "Group logo updated.",
        CommandKind.RemoveGroupLogo => "Group logo removed.",
        CommandKind.JoinGroup => "Joined group.",
        CommandKind.LeaveGroup => "Left group.",
        CommandKind.RemoveGroupMember => "Group member removed.",
        CommandKind.FavoriteGroup => "Group added to favorites.",
        CommandKind.UnfavoriteGroup => "Group removed from favorites.",
        CommandKind.SaveGroupNotice => "Notice published.",
        CommandKind.DeleteGroupNotice => "Notice removed.",
        CommandKind.CreateGroupEvent or CommandKind.EditGroupEvent => "Event saved.",
        CommandKind.DeleteGroupEvent => "Event cancelled.",
        CommandKind.PublishGroupAnnouncement => "Group announcement published.",
        _ => "Changes saved."
    };
    public static string Details(Exception? error) => error is FoundationApiException api
        ? $"HTTP {(int)api.Status}; code: {api.Code}; request: {api.RequestId ?? "unavailable"}.\nServer: {api.ServerMessage}"
        : error is null ? "No additional details available." : $"Connection error: {error.GetType().Name}.";
}
