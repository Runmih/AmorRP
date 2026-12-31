# Versions and release boundaries

[Directory.Build.props](../../Directory.Build.props) defines independent release numbers.
Bump `PluginVersion` for a new Dalamud package and `ServerVersion` for a server release.
The package validator reads the plugin number. Home image tools read the server
number. The default `Version` applies to shared libraries and tests and can stay
unchanged for maintenance releases. Capabilities report the server assembly version.

[ApiProtocol](../../src/AmorRP.Contracts/Common/ApiProtocol.cs) defines the API and
minimum supported versions. ServiceCompatibility checks the advertised versions.
Unsupported versions fail closed. Schema changes require an explicit migration
and a model parity check.

Release versions follow `0.feature.0.patch`. Increment the second component and
reset the patch for a feature release. Increment the fourth for a patch. A change
to published bytes needs a new version. Documentation-only changes need no bump.
See [publication](../delivery/plugin-repository.md) for the feed and update behavior.

| Dependency | Where to check the exact pin |
| --- | --- |
| .NET SDK and roll-forward | [global.json](../../global.json) |
| Target framework and compiler options | [Directory.Build.props](../../Directory.Build.props) |
| Dalamud API, assembly and archive digest | [Reference manifest](../../scripts/dalamud-reference.json) |
| PostgreSQL image | [Test Compose](../../deploy/compose.yaml) and [home Compose](../../deploy/home/compose.yaml) |
| Libraries, image decoder and test packages | [Package versions](../../Directory.Packages.props) and project lockfiles |
| Documentation tools | [Requirements lock](../../scripts/requirements-docs.lock.txt) |

Restore with --locked-mode. Change pins intentionally and regenerate only affected
lockfiles; do not hand-edit locks or upgrade unrelated dependencies during cleanup.
The plugin excludes host DLLs and ships Contracts, Core, protected-data support,
license metadata and its exact icon. The validator inspects the actual ZIP.
