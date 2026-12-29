# Repository layout and navigation

Paths are relative to the repository. Plugin and server versions come from Directory.Build.props;
repo.json identifies the published package. [Architecture](architecture.md) explains
state ownership, dependencies and transaction boundaries.

| Location | Purpose |
| --- | --- |
| src/AmorRP.Plugin/Features/Shell | Settings shell, launcher and dedicated workspace windows |
| src/AmorRP.Plugin/Features/Seasons | Shared selected context, feature screens, drafts and refresh state |
| src/AmorRP.Plugin/Features/Effects | Effect editor, saved library and private edits |
| src/AmorRP.Plugin/Features/Skills | Ability fields, patterns, icons and versioned skill draft |
| src/AmorRP.Plugin/Features/Enemies | Enemy designs, ability links and stale version checks |
| src/AmorRP.Plugin/Features/Terrain | Terrain editor, draft, tile appearance and effect selection rules |
| src/AmorRP.Plugin/Features/Inventory | Inventory queries and compact inventory tools |
| src/AmorRP.Plugin/Features/Writing | Writing log snapshot and text helpers |
| src/AmorRP.Plugin/Features/Trading | Trade window host |
| src/AmorRP.Plugin/Services/Api | HTTP client, command routes, compatibility gate, request coordination and refresh helpers |
| src/AmorRP.Plugin/Services/Identity | DPAPI sessions, pending commands and local identity helpers |
| src/AmorRP.Plugin/Services/Game | Character/context/chat adapters |
| src/AmorRP.Plugin/Services/Media | Texture/image lifecycle |
| src/AmorRP.Plugin/Services/Ui | Wrapped text projection/input and feedback helpers |
| src/AmorRP.Server/Features | Feature HTTP endpoints, business services and workers |
| src/AmorRP.Server/Infrastructure | Persistence, command receipts, security, readiness and proxy/rate limiting |
| src/AmorRP.Server/Options | Validated deployment policies |
| src/AmorRP.Core | Pure text/chat/type rules |
| src/AmorRP.Contracts | Transport shapes, effect compatibility and ApiProtocol |
| tests/AmorRP.Contracts.Tests | Project dependency boundaries and effect compatibility |
| tests/AmorRP.Plugin.Tests | Linked production helper/coordinator/draft tests |
| tests/AmorRP.Server.IntegrationTests | HTTP/provider/accounting/upgrade tests against disposable PostgreSQL |
| deploy/home | Private host Compose, configuration generator and verified build helper |
| scripts | Reference fetch, docs/startup/deployment checks and package/feed validation/publication |
| docs/planning | Single milestone plan and accepted future feature requirements |
| packages | Immutable published ZIPs, digests and source/build provenance |

## Common changes

| Task | Start here |
| --- | --- |
| Effect eligibility or terrain triggers | [Status effects and terrain](#status-effects-and-terrain) |
| Season inclusion or lifecycle | Server Features/Seasons/SeasonMemberships.cs, SeasonService.cs and SeasonAccess.cs |
| Global creation rights | SeasonService.cs, Contracts/Seasons/Seasons.cs and plugin SeasonCreationAccessScreens.cs |
| Recipe/inventory rules | Server Features/Catalog and Features/Inventory; Core/Items |
| Personal money, treasury or debt | Features/Currency, Features/Groups/GroupLifecycle.cs, Features/Billing |
| Trade state/reservations | Server Features/Trading; plugin TradeScreens/TradeWindowScreens and API draft helpers |
| Authentication | Features/Authentication; engineering/authentication.md |
| Images | Features/Media/StaticImageUpload.cs and MediaAssets.cs; feature-specific image service callers |
| HTTP command recovery | CommandStore in Infrastructure/Persistence; plugin CommandRequest/CommandRoutes and pending-command state |
| Shared window appearance | Plugin Services/Ui/PluginTheme.cs, applied once around WindowSystem.Draw |
| Launcher sizing/toggles | Features/Shell/LauncherWindow.cs; open/close wiring in Plugin.cs |
| Client/server versions | Directory.Build.props, Contracts/Common/ApiProtocol.cs, plugin ServiceCompatibility.cs and server capabilities |
| Package publication | .github/workflows, prepare-plugin-repository.py and check-plugin-repository.py |
| Deployment/update | deploy/home/prepare-update.py, compose.yaml and delivery/home-server.md |

## Status effects and terrain

Start with [EffectCompatibility.cs](../../src/AmorRP.Contracts/Inventory/EffectCompatibility.cs).
Each row supplies a stable modifier ID, its editor label and the owner-approved
uses. `Supports` applies additional conditions such as duration and proximity.
`StatusEffectService.ValidEffect` validates the effect definition itself. Eligibility
does not replace target checks, permissions or combat rules.

### Unified Content Creator

`ContentCreator.cs` owns the shared library, folders, search and active editor.
`CreatorSlots.cs` routes clicks and drops through `CreatorLinkOptions`. Source keys
distinguish effects from abilities even when local IDs match. Both skills and
terrain use `CreatorEffect`.

`Seasons/TerrainScreens.cs` connects loading, saving and folder selection to
`Terrain/TerrainEditor.cs`, which draws inside the existing creator. The editor
receives the effect list, picker, summary and rename callbacks. `TerrainDraft`
owns the palette, selection, unsaved entry and mode transitions. The board
and editor share `TerrainAppearance`. Index zero stays reserved for erasing.

To check the UI in game, open **Content Creator → + Create → Terrain**.
Choose Automatic, search for a saved Moodle-only effect, drag it to Always on
and verify that turn start rejects it. Drag the same effect onto a trap. Switch to a skill and return to the tile.
Confirm the draft survived, then save and reload to verify the link.

The plugin files below default to `Features/Seasons`. Server paths start at
`Features`. Search for `EffectUse.` to see both sides of a decision.

| Question | Plugin | Server |
| --- | --- | --- |
| Where does the picker get its options? | ContentCreator.cs → CreatorSlots.cs → StatusEffectScreens.cs | Moodles/StatusEffectService.cs resolves saved revisions |
| Can the tile be saved? | TerrainScreens.cs → Terrain/TerrainEditor.cs → Terrain/TerrainEffectPicker.cs | Combat/TerrainLibraryService.cs → Combat/TerrainEffects.cs, also Roleplay/PlaySessionService.cs on map import |
| What applies while standing here? | Terrain/TerrainEditor.cs, Always on | Moodles/ActiveEffectResolver.cs reads the tile via Roleplay/SessionTraps.cs for both modifiers and icons |
| Why is a Moodle missing? | Seasons/MoodleScreens.cs → Services/Game/MoodleSyncState.cs and MoodleAdapter.cs | Compare MoodleService.SessionIcons and the target’s /api/v2/me/moodle-effects response with ActiveEffectResolver |
| What fires once? | Terrain/TerrainEditor.cs, turn start and traps | Roleplay/SessionTurns.cs → Roleplay/SessionTraps.cs → Combat/TerrainEffects.cs |
| How do other systems link effects? | SkillLibraryScreens.cs, GearRecipeScreens.cs, RewardItemEditor.cs, HuntingScreens.cs | Combat/CombatSkills.cs, Combat/Equipment.cs, Catalog/CatalogService.cs, Gathering/GatheringService.Hunts.cs |

For a new use, add a required column to `Rule` and review every effect kind with
the owner. A new kind needs a complete row. Named enum omissions produce CS8509
under the repository build settings. Keep the switch expressions exhaustive.
Update `EffectCompatibilityTests.cs` and the relevant picker and HTTP tests.
For terrain, run `dotnet test tests/AmorRP.Plugin.Tests --filter FullyQualifiedName~Terrain`
and the same filter in `tests/AmorRP.Server.IntegrationTests` with a disposable
`AMORRP_TEST_DATABASE`.

## Maintenance rules

Keep services beside their feature and preserve explicit financial/authorization
ordering. Extract concrete repeated operations; do not introduce a generic command
engine or empty future modules. Preserve applied migrations and the storage names
that map existing records. Preserve saved JSON keys, DPAPI purposes and window IDs.

Historical CommunityId/communities names in persistence and transport backing
properties are mapped storage identifiers, not an alternative product model. The
current wire API uses seasons. Retired milestone packagers, request conversion and
testing-branch publication paths are removed. Earlier detailed documents remain
available through Git history; current instructions start at the [documentation index](../README.md).
