# Home deployment and Portainer updates

The maintainer's home host runs Docker, Portainer, Nginx Proxy Manager and DuckDNS.
The API is reachable through the configured HTTPS origin; PostgreSQL is private.
Use [deploy/home/compose.yaml](../../deploy/home/compose.yaml), not the local test
Compose file. The home-server cutover was reported working on 2026-11-07.

## Existing installation

Keep the existing database volume, password, vault key and XIVAuth credentials.
On Windows, run your configured copy of [Update-AmorRP.bat](../../deploy/home/Update-AmorRP.bat).
Set `AMORRP_SSH_TARGET` once in a private copy outside the checkout. The batch
file calls the preparation script over SSH. After it succeeds, continue in Portainer.

For manual preparation directly on the home host, use the clean `main` checkout.

```sh
cd /opt/amorrp/source
git fetch origin main
git merge --ff-only origin/main
python3 deploy/home/prepare-update.py
```

Stop if the checkout has unresolved local changes. The updater verifies
latest-main server CI, fast-forwards the clean checkout, builds the
version/commit image and prints its tag. It does not modify the running service.

In Portainer, open **Stacks → amorrp → Editor**. Keep the stack aligned with the
tracked home Compose file and retain private values. Set AMORRP_SERVER_IMAGE to
the exact printed local tag, then **Update the stack** with image re-pull disabled.
Keep the database volumes. The API runs pending migrations before becoming ready.

The administrator variable in Portainer is:

```text
AMORRP_ADMIN_LODESTONE_ID=<your administrator character's numeric Lodestone ID>
```

Its existing API environment mapping is:

```yaml
SeasonPolicy__AdministratorLodestoneIds__0: ${AMORRP_ADMIN_LODESTONE_ID}
```

The stack variable alone is not forwarded without that YAML line. Set the friendly
variable once; do not add a second season setting. There is no season-enable flag.
After a configuration change, update the stack so the running container receives it.

Check the public /health/ready and /api/v2/capabilities endpoints and plugin About.
All verified players receive every season automatically. Only creation-permission
holders see Create season; configured administrators can activate drafts. See
[acceptance](acceptance.md). Record the deployed image, commit and observed versions.

## Fresh installation only

Create private configuration with deploy/home/create-env.py and its required HTTPS
origin, pinned proxy address and administrator ID. It generates a new database
password/vault key without printing them or overwriting an existing environment
file. Supply the private XIVAuth application credentials and register the exact
HTTPS /auth/xivauth/callback URL. Never use this fresh-secret process to update an
existing installation.

Build the server from verified main, prepare the tracked home stack in Portainer,
and retain the generated configuration securely. Host-specific addresses and
credentials must not enter source.

## Network boundaries

NPM terminates HTTPS and forwards to amorrp-api:8080 over the existing external
web-proxy network. API/database also share an isolated internal network. Neither
publishes a host port. Pin the proxy container's actual address, configure that
single address as trusted, and keep ForwardLimit=1. Do not trust an entire subnet
or arbitrary client forwarding headers. Keep NPM certificate/data volumes and
unrelated networks intact. Logs are bounded; PostgreSQL storage is persistent.

## Backup and restore

Run [backup.sh](../../deploy/home/backup.sh) on the Docker host with a private
destination directory and optional Portainer stack name. The default stack is
`amorrp`. Separately retain the vault key ring,
private provider settings, stack configuration and matching source/image provenance.
Keep backup access restricted; test restorations on an isolated target. Verify
identities, balances, holdings, quotas, receipts, private text and restart/replay
behavior before declaring a restore successful. Do not run an experiment on live data.

Application rollback uses a known image only if its schema expectations are still
valid. Do not automatically run migration Down methods or erase data. For a failed
migration, retain logs and current data, identify the cause and recover from tested
backups as an explicit operating action. Startup migration failure blocks readiness.

## Incidents and support

Review bounded container logs, database readiness, resource use and the sanitized
request/operation IDs. Do not paste full environments, tokens, browser login links,
pairing codes, private writing or vault material into chat/issues. A provider timeout
may require re-login but never a new inventory. Unknown mutation outcomes require
receipt reconciliation before another fresh action.

Use the [GitHub Issues page](https://github.com/Runmih/AmorRP/issues) for sanitized
reports. No automatic diagnostic uploads or issue posting is authorized. Track
capacity measurements, retention/export/deletion policy and restore drills as open
readiness work. A CI container build proves neither live host capacity nor a backup.
