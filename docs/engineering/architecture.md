# Architecture

The Windows Dalamud plugin and optional Discord bot use an ASP.NET Core server
backed by PostgreSQL. XIVAuth verifies character ownership. The maintainer's private
home host runs the service. See the [source map](repository-layout.md),
[data model](data-model.md) and [scope](../product/scope.md).

```mermaid
flowchart LR
    P[Dalamud plugin] -->|HTTPS reads and commands| S[ASP.NET Core server]
    Bot[Discord bot] -->|Service API| S
    S -->|EF transactions| D[(PostgreSQL)]
    S -->|OAuth and verified identity| X[XIVAuth]
    P -->|Opens pairing flow| B[Browser]
    X -->|Registered callback| S
```

| Project | Responsibility |
| --- | --- |
| Plugin | ImGui views/drafts, protected settings, request coordination, game and media adapters |
| DiscordBot | Relays eligible Discord events to the API without direct database access |
| Server | Authoritative feature rules, authentication, authorization, transactions, persistence and workers |
| Core | Pure reusable text/chat validation and crafting-type classification |
| Contracts | Transport records, shared limits and ApiProtocol constants |

Plugin and server never reference one another. Pure Core/Contracts projects have
no game, HTTP or database dependencies. Feature rules stay beside their server
transactions; moving all rules into a new abstraction layer is not a maintenance goal.

## Server consistency

Feature endpoints bind concrete requests and call services. Services retain explicit
session checks, canonical ordered advisory locks, locked reauthorization, ETags,
replay and receipt ordering. CommandStore commits the original protected response
with the mutation and rejects fresh inactive-season gameplay writes. A timeout is
an unknown outcome, not proof that nothing happened.

SeasonMemberships provides one idempotent enrollment path. Every verified character
belongs to every non-deleted season; RP-group authority and private content remain
separate. Global seasons.create and lifecycle authority are distinct from season
ownership and group staff grants. No alternate community model or old API adapter exists.

CurrencyAccounts, TreasuryLedger, DebtSettlement and TradeReservations share the
financial primitives. Features still own their business decisions and transactions.
All income settles old claims using unreserved funds. Bounded collection persists
continuation/holds; workers recheck lifecycle and never mint currency. Group disband
settles to the actual owner; overflow/unpaid claims retain owner-only return paths.

Trade reads expire state in a short locked transaction, then assemble a consistent
response without keeping the write lock over every read. Commands independently
check expiry/revision, so delayed workers cannot authorize stale reservations.

Authentication keeps admission/callback/pairing transactions short and serializes
renewal/revocation per session. Provider calls can hold that session's transaction
and connection; the timeout is bounded, not a capacity guarantee. See
[authentication](authentication.md) for rotation and recovery limits.

StaticImageUpload is the shared hostile-input/normalization boundary. MediaAssets
handles fingerprints, asset construction, purpose/season-scoped PNG reads and cleanup.
Currency/season/group services retain their different ownership, limits, versions,
receipts and transactions. Stored purpose names and asset IDs remain unchanged.

## Plugin state and transport

PluginTheme scopes the shared palette/rounding around WindowSystem.Draw and restores
the ImGui stack afterwards. Launcher buttons use one icon renderer and actual window
state for highlighting/toggling; Trade uses its normal close lifecycle.

The shell owns independent windows. SeasonsPanel coordinates the verified character,
selected season, permissions, requests and navigation. Content Creator uses one library
and one set of link controls. Terrain, effect, skill and enemy editors own their
drafts and render inside the creator. Pass callbacks for shared controls and
return save requests to the host. Keep API credentials and unrelated drafts out
of the editor classes.
Inventory and Writing have independent filters, selection and pagination.

RequestCoordinator distinguishes foreground mutations/reads and background sync,
with generation checks that discard stale results. Feature refreshers isolate retry,
error and freshness state. GroupProfileDraft and TradeDraft own complete dirty-state
rules; context changes protect unfinished edits. HTTP polling is implemented;
WebSocket invalidation is planned.

CommandRoutes resolves exact verbs and paths to operation/result/refresh handlers.
CommandRequest is already the current shape. Pending requests retain original
method/path/body/ETag and operation key; no translation changes replay identity.
Unknown routes never choose a parser or become another mutation. Results for a
different season do not overwrite the active editor. Game chat lives in a dedicated
adapter and is never automatically resent by receipt recovery.

Saved sessions, pending commands and personal notes use Windows CurrentUser DPAPI
and origin/character binding. Preserve serialized keys, cryptographic purposes and
ImGui window IDs during refactoring. Feature visibility is not server authorization.

## Active effects and Moodles

`EffectCompatibility` defines where an effect can be attached.
`ActiveEffectResolver` resolves the target's timed grants, carried and equipped
items, terrain and proximity effects. Each resolved source can supply a combat
modifier and a Moodle independently. A zero bonus must never suppress a visual.
The session view supplies its room. Personal and combat reads use the character's
current battle or the selected joined session. A room-specific effect ends when
its source disappears. The original saved effect revision remains authoritative.

A skill or item can attach a proximity rule to its revision link. Skills retain
the link and items snapshot the resolved rule. Existing proximity definitions
remain valid. Conditional grants bypass duration stacks. Each effect kind must
explicitly declare duration stack support in the compatibility table.

For independent grants, EffectClock computes duration and power separately.
Only the server writes the clock into a grant snapshot or enemy state. Combat
transitions, turn starts and the five-second background worker use the same
transition function under the season lock. Damage and the new clock commit in
one transaction. A paused clock has no real-time deadline and uses a renewable
Moodle. Existing unconfigured turn damage and stun keep their encounter rules.

`MoodleService` adds ownership and character condition icons. Turn-based stun and
damage share one icon list for both views. The board shows turns remaining and
the personal feed uses a renewable grant until the turn effect clears. Enemy
icons stay on the board. The player's local adapter only writes to Moodles after
checking the logged-in character. It tracks outstanding removals per character
and retries unconfirmed changes on subsequent polls.

Moodles IPC v4 acts on the verified local character in the active season. Use
the remaining duration after reconnect. Check status readback and the Activity
Log for rejected applications. Remove only managed IDs. Missing IPC never blocks
a committed action or changes permit authority. Visibility to other clients
depends on their synchronization setup. See [upstream evidence](../sources.md#moodles).

## Verification

Contract tests check project boundaries; helper tests compile production pure
transport/draft/coordinator code without Dalamud. Integration tests use isolated
PostgreSQL and fake providers, including stalled-provider concurrency tests. CI
also builds the server container and checks model/docs/package/deployment integrity.
These checks do not render ImGui or prove game interaction, host capacity or a restore.
See [versions](versions.md) and [verification commands](../../CONTRIBUTING.md#verify-the-change).
