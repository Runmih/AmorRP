# Developing Amor RP

Read [AGENTS.md](AGENTS.md) for branch, collaboration and release responsibilities.
Use the Runmih commit identity. The [source map](docs/engineering/repository-layout.md)
lists the projects, and [architecture](docs/engineering/architecture.md) explains their boundaries.
Update the relevant [documentation](docs/README.md) and tests with behavior changes.
Keep secrets out of source, logs and issues. The example password below is local only.

## Setup

Use the SDK in global.json and locked dependency graphs. Fetch official pinned
Dalamud references with scripts/Fetch-Dalamud.ps1 and set DALAMUD_HOME to the verified
directory. Plugin builds need Windows references; in-game validation needs actual
FFXIV/Dalamud. Server tests use a disposable PostgreSQL 18 database, not live secrets.

```sh
dotnet restore AmorRP.sln --locked-mode
dotnet tool restore
python3 -m pip install -r scripts/requirements-docs.lock.txt
docker compose -f deploy/compose.yaml --profile test up -d --wait test-database
export AMORRP_TEST_DATABASE='Host=127.0.0.1;Port=55432;Database=amorrp_test;Username=amorrp;Password=amorrp-local-only'
export ConnectionStrings__Database="$AMORRP_TEST_DATABASE"
```

The integration fixture requires an amorrp_test... name and creates/drops its own
isolated databases. Fixture identity providers avoid real accounts and credentials.

## Verify the change

```sh
dotnet build src/AmorRP.Plugin -c Release --no-restore -p:Platform=x64
dotnet build src/AmorRP.Server -c Release --no-restore
dotnet test tests/AmorRP.Contracts.Tests -c Release --no-restore
dotnet test tests/AmorRP.Plugin.Tests -c Release --no-restore
dotnet test tests/AmorRP.Server.IntegrationTests -c Release --no-restore
dotnet ef migrations has-pending-model-changes --project src/AmorRP.Server --configuration Release --no-build
python3 scripts/check-docs.py
python3 scripts/check-plugin-package.py
python3 scripts/check-plugin-repository.py
python3 scripts/check-home-deployment.py
python3 scripts/check-home-updates.py
python3 scripts/check-server-startup.py
```

Run focused checks while developing; run release checks for the final candidate.
Tests must exercise actual accounting, authorization, upgrade and recovery behavior.
Do not add tests that merely copy UI conditionals or incidental implementation shape.
Documentation validation checks links, headings, reachability from the index,
API and source agreement, and acceptance coverage. Link each new guide from an
existing one. Run application tests separately.


For dependency and migration changes, follow the [version policy](docs/engineering/versions.md).
For publication use the [installer runbook](docs/delivery/plugin-repository.md).
Game checks are in [acceptance](docs/delivery/acceptance.md).
