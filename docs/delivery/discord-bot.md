# Discord writing rewards on the home server

The bot runs beside the Amor RP API as a separate container. It has no database
access. It relays eligible new Discord posts to the API, which checks linking
and rewards, credits the character, and collects eligible debt.

## Set up the Discord application

Create a Discord bot application, enable **Message Content Intent**, and invite
it with the bot and application command scopes. Give it permission to view the
writing channels you plan to enable. A Discord member with **Manage Server**
permission connects the server and selects channels. Enable the privileged
intent through Discord’s approval process if your application requires it.

## Add the container

1. Use a checkout matching the deployed server release and a compatible plugin.
2. From the AmorRP checkout, build the bot image on the home server.

   ```bash
   image="amorrp-discord:$(git rev-parse HEAD)"
   docker build -f deploy/discord.Dockerfile -t "$image" .
   echo "$image"
   ```

3. Add `deploy/home/compose.discord.yaml` to the existing stack as a Compose
   override. If using the Portainer web editor, merge its service, API
   environment and network entries into the current stack. Keep the existing
   API networks and all existing environment values.
4. Set `AMORRP_DISCORD_IMAGE` to the printed image tag. Add
   `AMORRP_DISCORD_TOKEN` from the Discord Developer Portal, and
   `AMORRP_DISCORD_SERVICE_KEY` as a new random private value of at least 32
   characters. Keep the token and service key in Portainer’s private environment
   values.
5. Deploy the stack. The bot registers the `/amorrp` commands after connecting.

## Connect and use

For the official Discord, enable Discord Developer Mode and right-click the
server to **Copy Server ID**. Set `AMORRP_DISCORD_GUILD_ID` to that numeric ID
in Portainer. The updated override passes it to both **api** and **discord**.
If you merged the stack manually, include this line under both environment maps
and redeploy both services.

```yaml
AMORRP_DISCORD_GUILD_ID: "${AMORRP_DISCORD_GUILD_ID:-}"
```

1. Check the configured ID in **Season Management → Economy → Discord rewards**.
   The official server follows the active season automatically. Allow up to
   45 seconds for the bot to refresh. Skip the group code for this server.
2. For additional group servers, grant **Discord Bot Permission** under **Group
   access**. The group owner opens **Home → Groups → Discord → Create bot link**.
   A Discord administrator redeems the code with `/amorrp connect`.
3. For paid posts, enable writing rewards in Economy and use `/amorrp channels`
   in each server to choose channel mentions and an optional required role.
   Neither is required just to link a character. Welcome rewards are separate.
4. Open **Home → Character → Connections** and choose **Link Discord**. Check the
   character and world, then authorize Discord. The plugin refreshes automatically.
   For manual linking, choose **Use a code instead** and paste the private code
   into the connected server's `/amorrp link` command within ten minutes. Use
   **Unlink Discord** to opt out. One Discord account earns on one character
   per season. Linking again switches that character.

## Writing reward limits

The season policy controls payment, minimum length, cooldown, weekly personal
limit, total weekly budget and balance ceiling. Switching characters or servers
does not reset weekly usage. The ceiling uses owned funds, including reservations.
The full award counts against usage even when debt collection absorbs it.
Check the ledger for duplicate deliveries and test channel and role restrictions
on a test server before enabling payments.

## Browser authorization and welcome rewards

Register `https://YOUR-PUBLIC-HOST/auth/discord/callback` in the Discord developer
portal under OAuth2. Match AMORRP_PUBLIC_ORIGIN exactly. Set
`AMORRP_DISCORD_CLIENT_ID` and `AMORRP_DISCORD_CLIENT_SECRET` as private API
deployment variables in the Discord overlay. The client secret differs from the
bot token. Without these variables the plugin offers manual codes.
Forward both /auth/discord routes over HTTPS and omit query strings from access
logs. The API requests identify and guilds.members.read, checks membership in
a connected server and discards the access token. Do not share browser links.

The owner can optionally select welcome coins, one active item and one of their
own badge designs. The server grants the bundle once per character and Discord
account per season, outside the weekly post budget. The balance ceiling applies.
Free inventory space before retrying if the item cannot fit. Rewards are
retained on unlink. A seasonal invite URL alone does not connect the bot.

For optional automatic roles, enable Server Members Intent in Discord and set
`AMORRP_DISCORD_ROLE_SYNC=1` on the bot. Give the bot Manage Roles. A Discord
administrator can specify a dedicated cosmetic `linked_role` in
`/amorrp channels`. The bot adds and removes that role to match linked members
of that server every 45 seconds. Use a fresh role below the bot with no permissions
or channel grants. Omitting the option stops syncing and leaves existing roles
in place. Do not use it for access control.

A group can connect one Discord server. At activation, copied groups that
retain Discord Bot Permission keep their server, channels and roles. Links
pause between seasons. Missing groups, disbanding, permission withdrawal or
explicit disconnection queue removal from that group server. Character links
are season-specific. Players link again each season.
The bot reconciles removals after reconnecting. There is no backfill for activity
missed while the bot was offline. The reward ledger records message identifiers
and a keyed fingerprint for repeat detection. It does not store message bodies.
