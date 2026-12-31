# Plugin interface

Current behavior is implemented in feature-owned screens and the shell; see the
[source map](../engineering/repository-layout.md). Native rendering/scaling and
multi-character interaction still require [in-game acceptance](../delivery/acceptance.md).

| Window | Entry and purpose |
| --- | --- |
| Settings | `/amorrp` or `/amorrp settings`. Interface has collapsible sections alongside the Account and About tabs. |
| Home | Icon tabs for Home, Shop, Crafting, Content Creator, and the Writing Log. Home includes Character, Members, Groups, Noticeboard, Events, and Badges. The Content Creator shortcut opens Management for permitted editors. The `/amorrp season`, `/amorrp crafting`, and `/amorrp writing` commands select their respective tabs. |
| Groups | Home → Groups, the launcher flag, or `/amorrp groups`. Search and favorite groups from the directory. Open a profile for its activity and any controls you have permission to use. Group owners select members in the Members tab to manage staff permissions. |
| Season management | `/amorrp manage` opens Season for the profile, announcements, and season list. Badge limits are under Gameplay. Server administrators can run the onboarding preview under Testing. |
| Trade | The launcher or `/amorrp trade` opens the request popup. A member action or ♥ Amor RP → Trade sends the request directly. The exchange opens after acceptance. |

Home, Crafting and Writing shortcuts open the shared window on the
corresponding tab. Its gold heading appears above the page content. The title bar
holds window controls. Press the selected shortcut again to close it. Other window
buttons keep their own toggles. Context actions open their requested content.
All launcher icons, including Power, use the same icon-button size and renderer.
Choose the Home navigation edge under Settings → Interface → Main window.

Launcher order is Home, Crafting, Writing Log, Groups, Session, Trade, Season Management and Power. Season management follows its permission checks. Power shows or hides the HUD panels and remembers each panel’s visibility setting.

## Docking the quick bar

Drag the quick bar or any HUD by its handle. An outline shows where it will
land. Drop near a screen edge to dock or farther inside the viewport to float.
The quick bar runs horizontally on the top and bottom edges and vertically on
the left and right. Drops are saved for the next session.

With Auto-hide on, hover over the small edge handle to reveal the buttons. Click
the handle to pin the bar open for the session, or click again to let it retract.
The collapsed handle shows a red badge for incoming trades and a blue badge
for unread announcements in the viewed season. Hovering over the handle
labels the badges and shows their counts.
Favorite Events lists only upcoming event titles. Select a title to open its
details in Home → Events. The Events tab also lists other upcoming events in the
viewed season. Health scales its numbers and bar together. Potions fits the equipped potions, and
its icon size sets their scale. Actions visibility follows its Show Actions setting. Coins shows one balance based on
spendable coins less outstanding debt.

## Onboarding and testing

Onboarding opens when a signed-in player first opens Amor RP. Reopen it from
Settings → Interface. Each panel stays visible as the next one is introduced.
The guide points to Home on the quick bar and adds a tour card to each page it
visits. Finish saves the interface choices. Server administrators can still use
Season Management → Testing → Test onboarding to try it without saving.

Under Testing, **Height test** previews presets from an installed Penumbra mod
with an **Override Height** group. Use a Penumbra collection assigned only to
your character. **Smaller** and **Bigger** move by the chosen number of presets
and display the selected height in cm. Reset or leave Testing to restore the
previous settings.

## Content Creator

**Management → Content Creator** combines classes, skills, spells, effects, enemies,
terrain, recipes, tomes and reward items in a searchable tree. Use **+ Create**
to start a draft, then save it before filing or linking it. You can switch
between effect and enemy drafts in the tree without losing edits. Drafts stay
in memory and links use the last saved version. Each editor keeps
its own permissions. Player badges stay in Community.

The season owner can create folders, right-click for subfolders and drag saved
entries or folders onto a folder or the Library root. Removing a folder moves
its contents up one level. The combined library starts with copies of existing
folders, grouped by source. Its first folder edit saves that independent layout.
Use the menu above the tree to organize player class, crafting and session enemy
menus separately.

Open an assignment slot in the editor to link compatible entries by click or
drag. Cancel returns to browsing without linking. A link leaves the original
entry in place. **Used by** shows references found among loaded creations.

### Effect links and duration

For a skill, spell or item, add a saved modifier and enable **Deliver by proximity**
to configure Pack or Aura on that link. Choose a group or class and a radius.
Pack counts eligible nearby allies up to its cap. Aura grants the effect to nearby
recipients. Existing effects with their own proximity settings retain them.

Choose **Use duration stacks** on a timed modifier, Moodle-only effect or damage
over time. Set the seconds per stack and starting count. With **Use turns in combat**,
each subsequent target turn consumes one stack. Leaving combat resumes the timer,
including any partial interval if no turn consumed it. Each consumed poison stack
deals one damage roll multiplied by power. Remaining stacks and power appear in
the Moodle description. Conditional grants from terrain, proximity, equipment
and carried items still end with their source.

| Reapply | Duration | Power |
| --- | --- | --- |
| Refresh | Restart with the initial count | Increase up to the cap |
| Extend | Add the initial count up to the maximum, preserving the next tick | Increase up to the cap |
| Replace | Restart with the initial count | Reset to one |
| Ignore | Unchanged | Unchanged |

For automatic terrain, choose **Always on** to display a Moodle while a player
stands on the tile. The player also receives the effect through Moodles when
the integration is available. Leaving removes both icons after synchronization. Traps can apply a
Moodle-only effect for its saved duration. Turn start still excludes these effects.

In **Status Effects**, **Ability score** changes the selected score and the
modifier derived from it. **Ability checks** adds a bonus to the check roll.
Skills, spells and consumables can activate proximity effects. An **Other**
item can also provide a proximity effect while carried. Live proximity uses
eligible nearby participants in the same selected Session. A Pack Moodle
shows the authored description followed by a **Buff Power** count. An Aura
can link one saved timed effect for the bearer while its own effect applies
to nearby players. The linked effect lasts while the bearer is emitting the
aura. **Apply to self** previews a proximity effect for
30 seconds, including outside a Session. For a direct effect it applies the
actual effect to your character.

## Sessions

Select **Sessions** at the top right of the Session window to switch between Hosted and Joined
sessions or respond to invitations. A character can host or join up to five
active sessions in total. Actions rolls appear in the selected session. Drag
pawns onto the board from the toolbar below it. The host can also place enemies,
paint terrain, and share temporary notes with joined players. Board settings let
the host change the square grid size and how large cells appear. Clear occupied
squares outside the new edge before shrinking. The host sees health and movement
on each joined player’s roster card.

## Shared season context

Player windows follow the live season. In Season Management, choose **Create
season** and use **Copy from season** to start with an independent copy of a season
you own. **Carry over player items and group stock** includes those items as they
exist at creation. The draft has its own currency identity and starts with fresh
balances and character progression.

Open **Preview draft** in Season Management to prepare the draft. The owner can
grant **Preview draft season** from the draft's **Members → Season permissions**
and grant each collaborator the editing permissions they need. The season selector
returns you to the live season. Server administrators can also inspect archives.

Only `seasons.create` holders see creation controls. Administrators can activate or
archive with typed-name confirmation. They can grant creation permission with a
reason from Season Management → Members → Season permissions. Season owners and
delegated staff see only their relevant scoped management tools. No season
membership removal/block/restore or inactive-member controls remain.

## Data, drafts and feedback

Home → Character shows gear, stats, currency, a 30-slot inventory, class cards,
a description editor, and resource cards in a three-column grid with a shared weekly reset date.
Drag gear from Inventory into Equipped Gear, or drop a potion on a potion slot.
Existing stacks above the limit are accessible through the inventory's overflow
controls. Select an item to pin, use, or discard it where applicable. Consumables
can be used with a blank emote channel. Discard opens an amount dialog. Crafting
recipes show Name, Cost, and Access. Editing and crafting use the same recipe
card layout. In Crafting, the selected discipline’s points appear beside the
main navigation. Hover over the bar to see the weekly reset in local time.

The Character combat panel shows AC, the bonus to the attack roll, and the
damage formula for the equipped weapon. With no weapon equipped, unarmed attacks
use Strength and deal 1 plus the Strength modifier, with a minimum of zero damage.

Home → Badges → My designs has one editable card per allowed design slot.
Complete designs save when the card loses focus. New designs need a title and
image. Updating a design updates the badges already given from it.

Drafts survive polling. Switching member/group context protects unfinished edits.
Permission updates reload after confirmed writes and keep conflict/recovery details
available. Background reads do not reorder or overwrite active editing unnecessarily.

The note icon opens Activity Log with recent results, detail, and pending-action recovery. The cog opens Settings. The refresh icon requests current data.
Keep the original operation key and request for recovery. Checking/retrying a saved
operation never repeats game chat. Do not reinterpret an unknown old command as a
new action. Authentication mismatch blocks feature use while preserving assets.

Account uses verified XIVAuth browser pairing. Open XIVAuth from the sign-in
button or copy the sign-in link into a browser. Both actions use the same
pairing attempt. The Discord invite button copies the link on Wine and opens
the default browser on Windows. Interface preferences work while signed out.
About reports installed/last-connected versions without credentials.
The release endpoint is fixed in ProductServer; players do not edit hosting URLs.

## Feature details

Noticeboard entries show the title, request, and offered reward in a card.
The footer pairs the group's logo with its name as a handwritten signature.
Groups without a logo show their initial. Selecting the seal or signature
opens the group profile.
Event cards use the same footer and show the date, time, location, and description.
Selecting a favorite event brings its card to the top of Home → Events.

Writing reads only currently owned private bodies. Creation/edits use bounded
wrapped text without adding soft-wrap characters to stored content. In an accepted
trade, move items between the Amor RP inventory and your offer grids by dragging
or right-clicking. Pick a quantity for stacks. Your partner's grid is read-only.
Hover over offer slots for item details. The final prompt asks for confirmation
of the visible offer. Both approval stages are revision-bound, and closing the
exchange cancels it.
With billing enabled, Home → Groups → Billing contains charges and commission
settings. Authorized staff can bill trusted customers. Right-click a character and choose ♥ Amor RP →
Billing to enter the amount and what they were billed for. Pick the issuing group
if you have billing access for multiple groups. Return reopens the character's
context menu. Season Management → Economy contains the tax rate and season
treasury balance. Bills show the split for the amount collected so far and each
payment has its own receipt. Billing and treasury controls require their approved
group permissions. Manage Groups
never exposes group-private content. Financial success/failure leaves a durable
receipt and accurate available/reserved balances.

Shop offers personal purchases and authorized group treasury purchases. The
Slave tab groups available and owned characters. See the
[permit rules](rules.md#shop-and-ownership-permits) for the different approval steps.
Home includes Gathering & Hunting for authorized players.

## Shared theme

PluginTheme applies one dark-and-gold palette and scaled rounding around the plugin
WindowSystem. Settings, Trade, Writing, workspaces and popups
inherit that same style. Individual windows retain placement/behavior; the theme
stack restores after drawing and does not restyle other plugins.

## Classes and effects

Class cards show potion slots, abilities, and weapon proficiencies. A class can
grant up to ten potion slots and assign up to five abilities. The potion HUD wraps
to two rows once six or more potions are equipped. An equipped weapon adds +2 to accuracy when a
selected class grants proficiency in its type. Proficiency is shared across
selected classes and does not stack. Unarmed attacks are always proficient.
The season sets base movement. Selected class modifiers add together, with a
minimum of zero squares per turn. The Character page shows movement and score
tiers, and the tier tooltip explains the full scale.
Existing weapons without a category use Other.

The Skills & Spells editor uses a visual icon picker and an effect card for each
damage roll, heal, or status. Effects resolve in their displayed order after a
successful roll. A Dispel status can remove all buffs, all debuffs, or a selected
status. Assign it to a potion or ability from the same effect library.

Blacksmithing recipes can define **Temp Armor** with Armor HP per piece and a
stack limit. Equip a stack in the separate Temp Armor slot on the Character page.
One piece provides protection at a time. Armor HP absorbs damage from a hit and
any excess reaches character HP. A shattered piece spends one unit, and the
next piece in that stack is ready for the next hit. Unequipping preserves wear.

The **Armor HP** status effect adds timed protection alongside equipped Temp Armor.
Spells absorb damage before the equipped piece. Reapplying the same effect renews
its pool. **On kill** binds one or more saved effects to a timed buff. They apply
to the bearer when they bring a standing target to zero HP with an attack or
ability. The same action can trigger the buff only once.

### Always-active spells

In **Skills & Spells**, enable **Always active** on a spell and attach saved
proximity effects. A class or Tome that grants the spell also grants its passive
effects. The spell has no AP cost or castable action. Pack bonuses follow eligible
characters within range, and aura effects come from nearby eligible bearers.
Outside a Session, both clients report nearby characters in the same in-game
world and territory. The server resolves registered characters and uses matching
observations that expire after 12 seconds. Losing the spell grant removes its
benefits even if the characters stay nearby.

## Gathering, rewards and access

Home → Gathering & Hunting offers a choice of named routes and shows each
route's total point cost and overall chance of injury. Hunts resolve immediately.
Each reached stage grants one item or currency reward before rolling for injury.
An injury ends the hunt, and the player keeps the rewards already earned. Currency
goes to the character's season balance and follows normal bill repayments.

Season Management → Gathering & Hunting configures up to two stages. Each stage
has weighted reward and injury pools. An injury can remove HP, apply timed
effects, or both. Hunting Risk modifiers adjust each stage's injury chance in
percentage points. Recovery effects replenish crafting resources, and overflow
on weekly resources lasts until the shared reset.

Content Creator → Other defines private **Other** and **Supply** items for GM
rewards and hunting pools. Every item has a saved status effect. Consumables
spend one copy on use. Passive items apply one modifier per design while the
character carries a copy, using the newest carried passive revision.

Season Management → Members gives the GM item rewards permission access to a
selected member's reward form. Global classes and recipes are public. Group
classes and recipes require current group membership. A Tome unlocks a private
class or recipe for the character who reads it. Private recipes still require
the normal crafting permission and points. GMs can distribute the items directly.

## Permit controls and world guide

Season owners use Shop → Manage products to search and organize listings in
shared folders. Select Special items → Character → Character Reset Potion to
edit its name, description, price, visibility and seasonal limit per character.
Zero means unlimited. Only listed items appear under Products.
Choose Slave Settings to set the base price or disable slaves. Disabling hides
the tab and prevents purchases while retaining listings and ownership. Clear
slave listings and Release all slaves are separate season-wide actions.

In Shop → Slave select an available player to purchase or an owned player to
transfer or release. Offer yourself as a slave publishes a listing. Remove offer
withdraws it. Listing moderators can also publish from Members.

For a private sale, open a trade with the intended buyer and select Offer
yourself. Review the locked amounts and items before both players confirm.
The trade can be cancelled before completion.
Home Overview shows the registered character their current owner.
The Overview also shows the World guide. The season heading holds the Discord invite, with the world description and optional artwork below. Locations have hover descriptions and selectable details. The newest story chapter appears beside Locations with earlier chapters available beneath it. Announcements sit below the story.

Season owners and members with General Moderation can update the setting, artwork, location list and story from **Season Management → World guide**. Artwork accepts static PNG, JPEG or WebP files up to 2 MiB. The server stores the normalized artwork within 1024 × 1024 pixels. The season description supplies the overview text until a world description is added.
