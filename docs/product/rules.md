# Product rules

For controls see the [interface](interface.md). For acceptance and outstanding
decisions see [scope](scope.md).

## Identity, seasons and authority

Provider verification binds a stable character ID to ownership. Name and home world
are mutable display fields; renames/transfers never create or merge inventories.
Alts keep independent budgets. Public IDs and client hints do not prove ownership.

Every verified character belongs to every non-deleted season, including drafts and
archives. There are no season invitations, joining, leaving, removal or membership
blocks. User bans belong to separate account moderation. The migration restores
old inactive/blocked membership rows without reviving old grants or resetting assets.

Creating a draft requires global `seasons.create`. Privately configured Lodestone
administrators receive it automatically and can grant/revoke it with a reason.
Only administrators activate/archive seasons. One season is active. New seasons
can start empty or copy a live or archived season the creator owns. The copy takes
a snapshot of the settings, World guide, groups and rosters, recipe and effect
catalogs, classes, skills, and shop listings. The creator can include existing
player items and group stock. Balances, debts, trades, session history, awarded
badges, character progression, and direct season grants are scoped to the source.

Drafts are visible to their owner, configured administrators, and characters
with that draft's Preview draft season permission. The permission opens the draft.
Each editing tool checks its existing authorization. Owners can prepare the
season and grant or revoke preview access while the live season continues.
Gameplay is available in the active season. Archives are read-only. Durable
retries may recover their original receipt.

Season ownership is scoped authority, not global creation permission. Ownership
transfer is proposed by the owner and accepted by the recipient; it transfers
existing scoped authority and does not copy assets or grant global administration.

## Permissions and RP groups

Server checks use current database state, never long-lived token capability claims.
Owners have implicit scoped authority. General moderation (`season.moderate`),
announcement publishing, gameplay-grant management, currency adjustment, recipe
definition, crafting, item removal, group creation and group management are separate
actions. Staff may not escalate their own authority. Hide unauthorized UI controls.

RP groups live inside a season. Their open/closed/password joining rules and staff
permissions are independent of automatic season membership. A character may own
three groups per season; archives do not consume a new season's group allowance.
The season owner approves group features. The group owner delegates staff grants
within those approved features. Season moderation/deletion rights do not expose
private group content. Leaving a group clears its old staff grants.

## Currency, treasuries and billing

Money uses checked whole-unit integers internally and decimal strings on the wire.
A season has one currency identity and owner-managed name/icon. Available funds
exclude reservations and collection holds. No float calculations or client balances
are authoritative. Adjustments, transfers and settlement preserve ledger invariants.

Approved groups have a treasury. Deposits/withdrawals and receipts are atomic and
replay-safe. Disband returns funds to the actual group owner, never the deleting
moderator. Overflow remains claimable by that owner. Group storage requires a separate
feature grant. Deposits and withdrawals move items atomically. On disband,
stored items return to the group owner.

Trusted authorizes a group to bill a character, including offline. Billing staff
need the appropriate approved feature/grant. A durable bill ID prevents repeat
charges; a short cooldown also reduces accidental fresh charges. New debt is allowed
only under the season's debt policy. Existing debt remains payable when new debt
is disabled. Unpaid debt is a claim, not newly created spendable money.

Oldest unpaid bills collect available unreserved funds and subsequent income.
Collection retains trade reservations and continues durably for long queues. All
income paths use settlement; collection cycles terminate without minting money.
Disbanded-group claims persist and later payments go to the former owner through
Treasury returns. Billing applies the season tax first, then pays the issuing
cashier commission on the remainder. Each share rounds down against cumulative
collections and the rest goes to the group treasury. Bill rates are fixed at
issuance. Groups can require cashiers to clock in before issuing a bill.
The saved split uses the difference between the cumulative totals before and
after payment. Paying in installments yields the same distribution as paying
in full. Tax credits the season treasury. Commission enters ordinary debt
settlement, including when an individual cashier rate applies. A shift schedule
does not replace the clock-in check.

## Shop and ownership permits

A character spends available funds or an authorized buyer spends group treasury
funds. Shop purchases cannot create debt. Payment to the season treasury and
delivery to the buyer commit together with a replay-safe receipt.

A character can list themselves or a listing moderator can publish a listing.
Consent for public listings is handled through moderation. The listed character
can withdraw before purchase. The buying group pays the base price plus all
outstanding debt, then receives the character’s available currency. Reserved
funds and inventory stay with the character. Purchase checks the listing version,
buyer authority and group funds against the base price plus outstanding debt.
For private offers the recipient reviews the assets and price before accepting.
Changed terms require a fresh quote. Reserved assets remain protected.

Registration pays creditors, transfers agreed private-offer assets, closes the
listing and locks Trusted billing for the owning group. Only one active permit
can exist per character and season. Losing a Moodle never changes ownership.
A transfer requires the character's consent and acceptance by the receiving
group owner. The receiving treasury pays the selling treasury. Registration and
billing authority move together. Existing debts remain.

Only the owning group owner can release a character by destroying the permit.
Disbanding releases all active permits. Release unlocks Trusted without reversing
payments or erasing debt.

## Inventory, recipes, quotas and writing

Categories organize season-owned types; they never grant permission. Recipes have
immutable revisions. Creation checks current revision, category/type policy,
permission, quantity and weekly cost inside its transaction. Retirement preserves
existing copies. Upgrades do not silently broaden old categories or policies.

Quotas belong to a character/season/week. Alchemy and Cooking budgets are separate;
book/letter/note share the writing allowance. Monday 00:00 UTC is the reset, with
no rollover. Policy edits apply next period. Grant changes, refreshes, sign-in and
season selection do not refill spent budgets. All production is bounded and atomic.

Gathering and hunting share a weekly allowance. Supply items can take a
discipline above its base allowance. Unspent bonuses expire at reset.
Changing class, group membership or package design never restores spent points.
Group recipe limits count non-retired recipes. Group membership, definition
authority and crafting permission are distinct. Finished goods retain their
revision and remain usable after retirement.

Classes grant gameplay access independently of explicit grants. They cannot
grant moderation powers. Players can fill empty slots or correct choices after a
slot reduction or class removal. The Character Reset Potion clears classes and
refunds allocated ability points while preserving earned bonuses and weekly usage.

Holdings retain stable IDs, type and provenance. Reservations reduce availability.
Only a holder reads a private written body; moderator inspection is limited to the
summaries needed for authorized item removal. Eligible author-held untraded writing
can be edited; traded writing locks its content. Private bodies never enter logs,
public history or unrelated players' receipts. Text is bounded plain text.

Current bounds are reported by capabilities: profile/recipe descriptions use 300
text elements, written bodies 500, writing titles 80 and chat messages 50. Use the
shared validation limits instead of adding per-screen interpretations.

## Consumption, chat and trading

An explicit Use previews the exact validated message/channel. The server commits
one item use before the plugin posts to game chat. No startup chat-consent dialog
or checkbox exists. Literal `<3` stays literal. Reject commands, control characters,
unsupported placeholders and invalid destinations. A lost response or chat failure
never triggers automatic reposting or a second item mutation.

Trade invitations reserve nothing. Accepted offers reserve available items/currency.
Both players approve the current revision, then both approve final review. Changes
invalidate approvals; stale revisions cannot complete. Exchange commits atomically,
including currencies, items and settlement. Cancel/expiry releases reservations.
Disconnect, restart or a delayed worker never makes stale reservations authoritative.

## Profiles, notices and UI

Character descriptions are self-edited and season-scoped. Personal notes remain
private local protected data. Season/group profiles and normalized logos have
separate authorization and image bounds. Latest five season announcements have
persistent per-character read markers. Group-private announcements require group
membership. Notices/events and favorite-event HUD data stay season/group scoped.

See [plugin navigation](interface.md) for windows, HUDs and visibility controls.
