using AmorRP.Contracts.Roleplay;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly BackgroundRefresh<EnemyLibrary> enemyRefresh = new(TimeSpan.FromSeconds(15));
    private EnemyLibrary? enemyLibrary;
    private EnemyDesign? enemyDraft;
    private int enemyDraftVersion;
    private Guid? spawnDesign;
    private readonly BackgroundRefresh<EnemyLibrary> spawnRefresh = new(TimeSpan.FromSeconds(15));
    private EnemyLibrary? spawnLibrary;
    private readonly FolderList spawnFolders = new("spawn", "Enemies");

    private void ResetSpawnLibrary()
    {
        spawnRefresh.Reset();
        spawnLibrary = null;
        spawnDesign = null;
        spawnFolders.Refresh.Reset();
        spawnFolders.Clear();
    }

    private void ReadEnemies()
    {
        var now = DateTimeOffset.UtcNow;
        if (enemyRefresh.TryCollect(now, dataGeneration, out var result) && result.Version >= (enemyLibrary?.Version ?? 0))
            enemyLibrary = result;
        if (origin is not { } uri || session is not { } actor || community == null) return;
        var path = CombatPath + "/enemies";
        enemyRefresh.Start(now, dataGeneration, requests.Token, ct => client.GetAsync<EnemyLibrary>(uri, path, actor.AccessToken, ct));
    }

    private void SaveEnemy(EnemyDesign entry)
    {
        var current = enemyLibrary!;
        var rows = current.Entries.Where(e => e.Id != entry.Id).Append(entry).ToArray();
        Mutate("PUT", CombatPath + "/enemies", current with { Entries = rows }, activity: "Save enemy library");
    }

    private void DrawEnemyLibrary()
    {
        ReadEnemies();
        DrawRefreshState(enemyRefresh, "Enemy library");
        if (enemyLibrary is not { } library) return;
        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
        if (ImGui.Button("+ New enemy"))
        {
            enemyDraftVersion = library.Version;
            enemyDraft = new(Guid.NewGuid(), true, new("New enemy"), new(1, 20, 0), new(1, 6, 0));
        }
        if (BeginModeratorEditor("EnemyEditor"))
        {
            var folders = BeginEditorFolderTree("enemies", "Enemies");
            if (ImGui.BeginTable("EnemyList", 2, ListRows))
            {
                ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
                ListActionsColumn();
                DrawEditorFolderRows(folders, library.Entries.OrderBy(e => e.Stats.Name), e => e.Id, (e, branch) =>
                {
                    ImGui.PushID(e.Id.ToString());
                    if (SelectEditorTreeEntry(folders, branch, e.Id, e.Stats.Name + "###Enemy", enemyDraft?.Id == e.Id, canRename: false))
                    {
                        enemyDraft = e;
                        enemyDraftVersion = library.Version;
                    }
                    ImGui.TableNextColumn();
                    if (RowAction(FontAwesomeIcon.PowerOff, e.Enabled ? "Disable" : "Enable", active: e.Enabled))
                        SaveEnemy(e with { Enabled = !e.Enabled });
                    ImGui.PopID();
                });
                ImGui.EndTable();
            }
            EndEditorFolderTree(folders);
            NextModeratorEditorColumn();
            if (enemyDraft is { } draft)
            {
                BeginContentCard("EnemyDesign", "Enemy pawn");
                var (name, _, hp, movement, ac) = draft.Stats;
                ImGui.InputText("Name", ref name, 61);
                ImGui.InputInt("HP", ref hp);
                ImGui.InputInt("Movement", ref movement);
                ImGui.InputInt("AC", ref ac);
                var hit = DrawEnemyDice("To hit", draft.Hit);
                var damage = DrawEnemyDice("Damage", draft.Damage);
                var pattern = PaintPattern(draft.Pattern);
                enemyDraft = draft with { Stats = new(name.TrimStart(), hp, hp, movement, ac), Hit = hit, Damage = damage, Pattern = pattern };
                if (enemyDraftVersion != library.Version) Wrapped("Library changed. Select the enemy again.");
                ImGui.BeginDisabled(enemyDraftVersion != library.Version || !hit.IsValid || !damage.IsValid || hp < 1 ||
                    string.IsNullOrWhiteSpace(name) || !AttackPattern.Valid(pattern));
                if (ActionButton("Save enemy")) SaveEnemy(enemyDraft);
                ImGui.EndDisabled();
                EndContentCard();
            }
            EndModeratorEditor();
        }
        ImGui.EndDisabled();
    }

    private Guid? DrawSpawnPicker()
    {
        if (playSessionSeason is not { } season || origin is not { } uri || session is not { } actor) return null;
        var now = DateTimeOffset.UtcNow;
        if (spawnRefresh.TryCollect(now, dataGeneration, out var library)) spawnLibrary = library;
        spawnRefresh.Start(now, dataGeneration, requests.Token, ct =>
            client.GetAsync<EnemyLibrary>(uri, $"api/v2/seasons/{season}/combat/enemies", actor.AccessToken, ct));
        var selected = spawnLibrary?.Entries.FirstOrDefault(e => e.Enabled && e.Id == spawnDesign);
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 7);
        ImGui.SetNextWindowSize(new(ImGui.GetFontSize() * 18, ImGui.GetFrameHeight() * 10));
        if (ImGui.BeginCombo("##SpawnEnemy", selected?.Stats.Name ?? "Custom pawn"))
        {
            if (ImGui.Selectable("Custom pawn")) spawnDesign = null;
            if (spawnLibrary != null)
            {
                var folders = spawnFolders;
                if (folders.Refresh.TryCollect(now, dataGeneration, out var data)) folders.Apply(data);
                folders.Refresh.Start(now, dataGeneration, requests.Token, ct =>
                    client.GetAsync<AmorRP.Contracts.Seasons.EditorFolders>(uri, $"api/v2/seasons/{season}/editor-folders/enemies", actor.AccessToken, ct));
                if (ImGui.BeginTable("SpawnList", 1, ListRows))
                {
                    DrawEditorFolderRows(folders, spawnLibrary.Entries.Where(e => e.Enabled).OrderBy(e => e.Stats.Name), e => e.Id, (e, branch) =>
                    {
                        if (SelectEditorTreeEntry(folders, branch, e.Id, e.Stats.Name + "###" + e.Id, spawnDesign == e.Id, false, false))
                        {
                            spawnDesign = e.Id;
                            ImGui.CloseCurrentPopup();
                        }
                    });
                    ImGui.EndTable();
                }
            }
            ImGui.EndCombo();
        }
        return selected?.Id;
    }

    private static int[]? PaintPattern(int[]? cells, bool caster = false)
    {
        var enabled = cells != null;
        if (ImGui.Checkbox("Custom area", ref enabled)) cells = enabled ? (caster ? [16, 17, 18] : [23, 24, 25]) : null;
        if (cells == null) return null;
        Wrapped(caster ? "The + is your pawn. Paint facing up. The pattern turns toward your aim." : "Paint affected cells. The + marks the anchor you place on the board.");
        if (ImGui.Button("Slash")) cells = (caster ? [16, 17, 18] : [23, 24, 25]);
        ImGui.SameLine();
        if (ImGui.Button("Cone")) cells = caster ? [17, 9, 10, 11, 1, 2, 3, 4, 5] : [8, 9, 10, 11, 12, 16, 17, 18, 24];
        if (caster) { ImGui.SameLine(); if (ImGui.Button("Line")) cells = [17, 10, 3]; }
        var size = Math.Max(10, Math.Min(ImGui.GetFrameHeight(), (ImGui.GetContentRegionAvail().X - 6 * ImGui.GetStyle().ItemSpacing.X) / 7));
        for (var i = 0; i < 49; i++)
        {
            if (i % 7 != 0) ImGui.SameLine();
            var on = cells.Contains(i);
            if (UiPanels.TintedButton((i == 24 ? "+" : "") + "###Pattern" + i, new(size),
                on ? PluginTheme.SelectedButton : ImGui.GetStyle().Colors[(int)ImGuiCol.FrameBg]))
                cells = on ? cells.Where(c => c != i).ToArray() : [.. cells, i];
        }
        return cells;
    }
}
