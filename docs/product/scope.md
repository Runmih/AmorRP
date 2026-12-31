# Implemented scope and remaining work

Amor RP is a Dalamud plugin and authoritative server for RP seasons. Players sign
in with XIVAuth, automatically receive all seasons, manage fictional assets and
use dedicated feature windows. One season is active; other seasons retain separate,
read-only economies.

| ID | Feature | Current scope |
| --- | --- | --- |
| F01 | Identity | Durable provider verification, pairing and session recovery; stable character ownership |
| F02 | Seasons | Automatic shared membership, guarded draft creation and administrator lifecycle |
| F03 | Permissions | Global creation permission, season gameplay grants, group feature/staff authority |
| F04 | Currency | Whole-unit personal accounts, adjustments, reservations, treasury and debt settlement |
| F05 | Types | Consumables, supplies, gear, tomes and written items |
| F06 | Categories | Season-owned organization and allowed types; no authority from category membership |
| F07 | Definitions | Authorized immutable recipe revisions, retirement and cost validation |
| F08 | Production | Character/season weekly quotas and atomic production |
| F09 | Writing | Shared writing allowance, owned text reader and untraded-author editing |
| F10 | Inventory | Search/filter/sort, item details, pins, finances and discard on the Character page |
| F11 | Use/chat | Explicit validated preview, one committed item use and chosen chat destination |
| F12 | Trading | Invitations, reservations, two-stage revision-bound confirmation and atomic exchange |
| F13 | History | Personal records, participant receipts and owner audit; private bodies excluded |
| F14 | Recovery | Durable idempotency, preserved pending requests and restart/reconnect recovery |
| F15 | Settings | Interface/Account/About, independent windows and panel visibility |
| F16 | Lifecycle | Version checks, migrations, home deployment and support; export/deletion and operating drills remain planned |
| F17 | Profiles/notices | Season/group profiles, logos, retained announcements, noticeboard and events |

## Expansion milestones

| Milestones | Implemented features |
| --- | --- |
| S01–S02 | Group permissions, treasury and disband settlement |
| S03–S04 | Trusted offline billing, debt collection, taxes, commissions and clock-in |
| S05–S06 | Season shop and ownership permits |
| S07–S09 | Gathering, hunting, classes, reset potion and group recipes |
| S10–S11 | Optional Moodles and Discord writing rewards |
| S12–S15 | Group storage, permit transfers, shifts and individual commissions |
| Later gameplay | Combat, session boards, terrain, badges, tomes, world guide, unified Content Creator and effect stacks |

## Remaining work

- [History](../delivery/history.md) records maintainer acceptance for S01 and S02.
  Use the [acceptance checklist](../delivery/acceptance.md) for the remaining game
  checks, including season changes, windows, combat and integrations. Verify Discord
  with a test installation before enabling live rewards.
- **Public permit consent needs a decision.** [Original decision D13](https://github.com/Runmih/AmorRP/blob/57f3eb44ee81b3800ec2ee6784528cc04cd62d23/docs/planning/decisions.md)
  requires out-of-character consent before publication and the listed character’s approval of the buyer.
  [NominateAsync](../../src/AmorRP.Server/Features/Permits/PermitService.cs) publishes
  immediately. Public purchase checks the listing and quote without a separate
  approval step for the listed character. Confirm the intended policy before
  marking that flow accepted. Private offers and permit transfers have separate consent steps.
- Account moderation is independent of season membership. Export, deletion and
  WebSocket events remain planned in [OpenAPI](../engineering/openapi.yaml).
  Define retention and authorization before processing destructive requests.
- Before 1.0, verify live gameplay, recovery from an isolated backup, operating
  limits and private-data handling. Official Dalamud submission is a separate gate.
