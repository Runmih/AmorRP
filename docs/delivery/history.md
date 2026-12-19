# Implementation and acceptance history

This is a condensed historical record, not deployment instructions. Full removed
milestone guides, patch notes and detailed review findings remain in Git history.
Current behavior belongs in the [rules](../product/rules.md); current work belongs
in the [milestone plan](../planning/README.md).

| Checkpoint | Lasting result | Acceptance/evidence |
| --- | --- | --- |
| M0–M1 | Toolchain/bootstrap and identity feasibility | Historical proof; current authentication uses durable XIVAuth pairing |
| M2–M3 | Verified identity, personal currency, inventories, recipes, quotas and media | Maintainer accepted M3 on plugin 0.0.4.2; later migrations preserve stable IDs and assets |
| M4 | Persistent reservations and two-stage atomic trading | Maintainer accepted interaction for progression, 2026-10-15; automated accounting/recovery tests remain required |
| 0.0.6.x | Request recovery, literal chat safety, secure pairing, member profiles, announcements, group events | Security corrections are incorporated in current feature services and regression tests |
| S01 / 0.1.0.0 | Group feature approval and scoped staff grants | Maintainer confirmed major game checks, 2026-10-29 |
| S02 / 0.2.0.0 | Treasury transfers, receipts and disband returns to actual owner | Maintainer confirmed all four game checks, 2026-11-05 |
| S03 / 0.3.0.0 | Trusted offline billing, optional debt, durable collection and disbanded-group claims | Automated tests passed; major game acceptance remains pending |
| 0.3.0.1 | Private home-server origin and durable callback cutover | Maintainer confirmed public service readiness, 2026-11-07; old Render test data was explicitly not restored |
| 0.3.0.2–0.4.0.1 | Attached inventory, writing reader, icon-only panel switch, feature workspaces, Settings | Implemented; native placement and final interaction acceptance remain separate |
| 0.4.0.2 | Seasons replace Communities; explicit global creation permission; no mode switch or old API aliases | Matching source CI passed 370 automated tests; administrator identity remains private deployment configuration |
| 0.4.0.3 | Every verified character belongs to every season; no season join/leave/exclusion; inactive-season lifecycle commands work | [Release evidence](release-0.4.0.3.md); matching source CI passed 372 tests; game acceptance pending |
| 0.4.0.4 | Shared media/version foundations, canonical requests, main-only release tooling and condensed current documentation | [Maintenance evidence](release-0.4.0.4.md); 381 tests and both matching source workflows passed |
| 0.4.0.5 | Equal-sized Power icon, launcher window toggles/highlights and shared dark/gold styling including Trade and Settings | [UI release evidence](release-0.4.0.5.md); 381 tests and both matching source workflows passed; in-game visual/lifecycle checks pending |
| 0.20.0.0 | Compact shop product cards, potion and gear loadouts, season Discord invites, and class-based crafting allowances with member overrides | Deploy the server migration before installing the matching plugin |
| 0.20.0.1 | Equipped gear silhouette, class-based potion slots, Discord invite on Overview and window headers, and a request-only trade launcher | Deploy both server and plugin. Potion slot allowances default to zero. |
| 0.21.0.0 | Character sheet, reusable character-owned badge designs with seasonal collections, and shared roleplay sessions | Update the server and apply its migration before installing the plugin. |
| 0.21.0.1 | Aligned Character sheet with 30 item-stack slots, badge artwork cards, separate action groups, draggable Session figurines, and the Discord header icon | Update both the plugin and server. The server applies the Session figurine migration and enforces the inventory limit. |
| 0.21.0.2 | Inventory folded into Character, class cards and resource grid, editable badge slots with autosave, combat ratings and unarmed attacks, and aligned Discord title control | Update both the plugin and server. The server applies the badge design revision migration. |
| 0.21.0.3 | Drag-to-dock panels, administrator onboarding preview, reorganized Season Management, and a centered sign-in card | Plugin update. Server 0.21.0.2 supports this release. |
| 0.21.0.4 | Compact recipe cards and crafting points beside the main navigation, with a guided onboarding preview | Plugin update. Server 0.21.0.2 supports this release. |
| 0.21.0.5 | HUD sizing, cumulative onboarding preview, and Session board tools, shared notes, and switching | Update the server and apply its migration before installing the plugin. |
| 0.22.0.0 | Public onboarding, fixed crafting tabs, three-column Character cards, dispels, chained ability effects, and class weapon proficiencies | Deploy server 0.22.0.0 to migrate existing skills before updating the plugin. |
| 0.22.0.1 | Ability tiers, current-week resource cards, movement in squares, resizable Session boards and an integrated session list. Retired the login probe and Render deployment code. | Update the server first to apply the movement and board migrations. |

## Boundaries retained from earlier decisions

- Public Lodestone IDs, name/world hints and first login never grant authority.
  Browser pairing requires the player to possess the browser-only code.
- Same-key retries and receipt recovery never duplicate money/items or repost chat.
- Reservations remain owned by the offerer until atomic trade settlement.
- Collection uses unreserved funds; disbanded-group claims continue to belong to
  the actual former owner, not a deleting moderator.
- Recipes and category policies are not silently broadened during migration.
- Private written bodies are visible only to the holder; moderation grants do not
  bypass group-private content or another player's operation receipts.
- Names/worlds are display fields. Ownership follows stable verified character IDs.
- Applied migrations and immutable packages are retained. Old instructions are not
  a reason to restore retired community flows or a legacy mode.

The old three-owned/six-joined community limits, invitation admission, season
membership exclusions, testing-branch promotion and Render deployment instructions
are superseded. The main feed is the single distribution path. No final 1.0 approval,
capacity claim or production restore drill is recorded by these historical checkpoints.
