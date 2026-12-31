namespace AmorRP.Contracts.Permits;

public sealed record PermitPolicy(string BasePrice, bool Enabled, string? Cleanup = null);
public sealed record PermitListingEdit(Guid CharacterId);
public sealed record PermitListing(Guid CharacterId, string CharacterName, string Status, string Total, string Etag, string Wealth = "0", string Debt = "0");
public sealed record PermitListingConsent(bool Publish, string? ExpectedTotal = null);
public sealed record PermitPurchase(Guid CharacterId, Guid? GroupId, string ExpectedTotal);
public sealed record OwnershipPermit(Guid Id, Guid CharacterId, string CharacterName, Guid OwnerId, string OwnerName, DateTimeOffset RegisteredAt, DateTimeOffset? ReleasedAt, bool Private = false);
public sealed record PermitShop(PermitPolicy Policy, PermitListing[] Listings, OwnershipPermit[] Permits, PermitTransfer[]? Transfers = null);

public sealed record PermitTransferCreate(Guid BuyerId, string Price);
public sealed record PermitTransfer(Guid Id, Guid PermitId, Guid CharacterId, string CharacterName,
    Guid SellerId, string SellerName, Guid BuyerId, string BuyerName, string Price, DateTimeOffset ExpiresAt, bool Approved);
