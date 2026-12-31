# Publishing the Dalamud package

[AGENTS.md](../../AGENTS.md) defines release authority and branch integration.
Use the [version policy](../engineering/versions.md) and [local verification commands](../../CONTRIBUTING.md).
Check server compatibility before publication because a newer feed pauses older clients.

## Release procedure

1. Push the reviewed release commit to `main`. Wait for **Plugin package** and
   **Server and contracts** to pass on that exact commit. Check that the remote
   branch still points to the reviewed source.
2. Run `gh workflow run plugin-ci.yml --ref main -f publish=true`. The
   [publisher](../../.github/workflows/plugin-ci.yml) builds the Windows artifact,
   checks the server workflow and compares source with the current branch.
   It uses that run’s inner `latest.zip` and
   [preparation script](../../scripts/prepare-plugin-repository.py) to commit
   the immutable ZIP, SHA-256 sidecar, source/build metadata and feed together.
   Never substitute local Linux bytes or overwrite a published ZIP. Stop on a
   downgrade, changed source or reused version with different bytes.
3. Check both the [public feed](https://raw.githubusercontent.com/Runmih/AmorRP/main/repo.json)
   and a cache-busted request against [repo.json](../../repo.json). Verify the
   assembly version and all three download URLs. Download the linked ZIP, compare
   its bytes and SHA-256 with the committed package, sidecar and metadata, then run
   `python3 scripts/check-plugin-package.py <downloaded-zip>`. Confirm the recorded
   commit and build URL match this publication.
4. The publisher explicitly queues checks on the package commit because its token
   push skips automatic workflows. Verify both results, especially the server check
   required by the [home updater](home-server.md). Report the source and published
   commits. Private host updates require a separate operator action.

## Player update behavior

The plugin checks the feed before use and every five
minutes while running. A newer published version pauses gameplay in the
background. Opening Amor RP from the quick bar, `/amorrp`, or Dalamud shows the
Update required window with a shortcut to Dalamud's update list. If verification
fails, the plugin pauses and retries in the background. Players can also retry
from the notice.
Amor RP also uses Dalamud's update result. Each feed check requests a fresh copy.
Settings → About → Check for updates checks both sources immediately and shows
the installed and published versions.
