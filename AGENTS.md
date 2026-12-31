# Product direction

- Seasons replace Communities. Ship one seasonal model with RP groups inside it.
- Do not introduce legacy modes, compatibility switches, fallback product flows or
  old API aliases unless the maintainer explicitly asks for them.
- Season creation requires the server-side `seasons.create` permission. Configured
  Lodestone administrators receive it automatically. Hide creation controls from
  characters without it and enforce the same rule on the server.
- Preserve existing player data through migrations. Migration history and stored
  records are data preservation, not a reason to retain superseded runtime behavior.
- Every verified character belongs to every non-deleted season automatically, including
  drafts and archives. Season membership has no join, leave, removal or block controls.
  User bans belong to account moderation, separate from seasons.
- Keep the Lodestone administrator identity setting. Seasons do not need an enable
  variable.

# Shared development and releases

- Use `Runmih/AmorRP`. All routine fixes, features and refactors go to `developer`.
  Reserve `main` for releases and maintainer-approved workflow changes.
- Give each concurrent chat its own checkout. For a fresh clone use
  `git clone --branch developer https://github.com/Runmih/AmorRP.git`.
  A clean, isolated checkout can be reused. Check `git status -sb`, fetch origin,
  switch to `developer` and run `git pull --ff-only origin developer` before editing.
  Preserve any existing changes. Coordinate overlapping edits with the other chat.
- Test the change, stage only your files or hunks and commit on `developer`.
  Fetch again before pushing. If the remote advanced, rebase your unpublished
  commits onto `origin/developer` in your clean checkout and retest the combined
  changes. Resolve conflicts without discarding others' work. Never force-push
  shared branches. Push with `git push origin developer` and report the commit.
- Development chats leave versions, packages, `repo.json` and publishing alone.
  Only the designated release manager acts on an explicit release request.
  Review and integrate the tested developer changes into `main`, bump affected
  versions once per release and follow the [publication runbook](docs/delivery/plugin-repository.md).
  Merge released `main` back into `developer`, preserving any work added during the release.
- Keep each procedure in one place. Start at the [documentation index](docs/README.md)
  and [build and test guide](CONTRIBUTING.md). Link to existing instructions
  instead of adding handoffs or per-patch guides. Preserve release evidence in
  package metadata and record significant acceptance results in history.

# Maintenance boundaries

- Directory.Build.props owns independent PluginVersion and ServerVersion values; ApiProtocol owns the wire-support floor.
- Keep milestone status and unresolved decisions in [scope](docs/product/scope.md).
- Preserve saved JSON keys, DPAPI purposes, ImGui IDs and applied migrations during
  refactors. Keep authorization, lock and receipt ordering explicit in feature services.

# Effect compatibility decisions

- Before adding an effect kind, adding a system or trigger that uses effects, or changing eligibility, show the project owner the affected compatibility matrix with recommendations. Ask for an explicit decision on every new or changed cell and wait for the answer. Honor decisions already given for the task.
- Use `src/AmorRP.Contracts/Inventory/EffectCompatibility.cs`. Register each kind in `EffectKind` and each use in `EffectUse`. A new use requires a mandatory Rule parameter and a named decision on every row. Preserve existing modifier strings in saved data.
- Treat missing switch cases or arguments as unresolved design decisions. Never guess values, add defaults, suppress CS8509, or weaken tests to get a green build.
- Use the same `Supports` rule in plugin selection and server validation. Cover accepted and rejected cases in contract tests and affected plugin and server tests. See the [navigation guide](docs/engineering/repository-layout.md#status-effects-and-terrain).

# Unified Content Creator

Keep one Content Creator with shared search, folders, entry selection and drag-and-drop.
Terrain remains available from + Create alongside skills and other content. Use the
same library for click and drop selection. Preserve source-qualified keys, saved
effect revisions and existing ImGui IDs. Do not replace the library with separate
windows or small per-editor lists.

Keep each editor's draft and rules inside its feature. The creator coordinates
selection, permission checks and commands. Pass editors only the data and actions
they use. When extracting an editor, test switching entries, reload and reset,
and compatible and incompatible library links.
