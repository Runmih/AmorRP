# Release and acceptance history

[Package metadata](../../packages/AmorRP-0.39.0.0.json) illustrates how each published
ZIP is tied to a source commit, Windows build and checksum. See the [installer feed](../../repo.json)
for the published version. The [archive before consolidation](https://github.com/Runmih/AmorRP/tree/57f3eb44ee81b3800ec2ee6784528cc04cd62d23/docs)
preserves the individual release notes, decision registers and milestone specifications.
For example, retrieve a past note with `git show 57f3eb4:docs/delivery/release-0.4.0.4.md`.

## Recorded checkpoints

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
| 0.4.0.3–0.4.0.18 | Shared membership, media and version foundations, launcher, tabs, events and required updates | Archived CI evidence covers individual builds |
| 0.5–0.16 | Billing splits, shop, permits, gathering, classes, restricted recipes, Moodles, Discord, storage, transfers and shifts | S04–S15 require separate live checks |
| 0.17–0.22 | Combat, equipment, skills, status effects, badges, character sheet and sessions | Migration and package records remain in source control |
| 0.38–0.39 | Shared creator, target-specific Moodles, trap icons, proximity links and duration stacks | Automated release checks passed for 0.39.0.0. Live checks remain separate. |

For outstanding work see [scope](../product/scope.md). Record future maintainer
acceptance with the date, tested build, scenario and result. A published package
alone establishes neither the private host version nor a successful restore.
