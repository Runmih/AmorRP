using AmorRP.Core.Combat;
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
    private PanelSlide enemySlide;
    private readonly BackgroundRefresh<EnemyLibrary> spawnRefresh = new(TimeSpan.FromSeconds(15));
    private EnemyLibrary? spawnLibrary;
    private readonly FolderList spawnFolders = new("spawn", "Enemies");

    private void ResetEnemyLibrary()
    {
        enemyLibrary = null;
        enemyDraft = null;
        enemyRefresh.Reset();
    }

    private void ResetSpawnLibrary()
    {
        spawnRefresh.Reset();
        spawnLibrary = null;
        enemySlide = default;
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
        ReadSkillLibrary();
        DrawRefreshState(enemyRefresh, "Enemy library");
        if (enemyLibrary is not { } library) return;
        ImGui.BeginDisabled(WriteBlocked || SeasonReadOnly);
        {
            if (library.Entries.FirstOrDefault(x => x.Id == enemyDraft?.Id) is { } entry &&
                ImGui.Button(entry.Enabled ? "Disable enemy" : "Enable enemy"))
                SaveEnemy(entry with { Enabled = !entry.Enabled });
            if (enemyDraft is { } draft)
            {
                BeginContentCard("EnemyDesign", "Enemy pawn");
                var (name, _, hp, movement, ac) = draft.Stats;
                ImGui.InputText("Name", ref name, 61);
                ImGui.InputInt("HP", ref hp);
                ImGui.InputInt("Movement", ref movement);
                ImGui.InputInt("AC", ref ac);
                var hit = DiceInput.Draw("To hit", draft.Hit);
                var damage = DiceInput.Draw("Damage", draft.Damage);
                var types = CombatRules.WeaponTypes.ToArray();
                var type = Math.Max(0, Array.IndexOf(types, draft.WeaponType));
                ImGui.Combo("Weapon type", ref type, types, types.Length);
                DrawSectionHeading("Skills & Spells");
                var ids = draft.SkillIds ?? [];
                var options = skillEditor.Saved?.Skills ?? [];
                foreach (var id in ids)
                {
                    var ability = options.FirstOrDefault(s => s.Id == id);
                    ImGui.PushID(id.ToString());
                    if (RowAction(FontAwesomeIcon.Trash, "Unassign ability", destructive: true))
                        ids = ids.Where(x => x != id).ToArray();
                    ImGui.SameLine();
                    Wrapped((ability?.Name ?? "Unavailable") + (ability?.Effects.Any(e => e.Kind == "weapon" &&
                        !e.WeaponTypes!.Contains(types[type])) == true ? " · Requires another weapon" : ""));
                    ImGui.PopID();
                }
                if (CreatorSlot("+ Add skill or spell", "abilities", options.Where(s => !s.AlwaysActive && !ids.Contains(s.Id)).Select(s => s.Id)) is { } added)
                    ids = [.. ids, added];
                Wrapped("One action per turn. Enemies use their own dice and spend no AP.");
                enemyDraft = draft with { Stats = new(name.TrimStart(), hp, hp, movement, ac), Hit = hit, Damage = damage, SkillIds = ids, WeaponType = types[type] };
                if (enemyDraftVersion != library.Version) Wrapped("Library changed. Select the enemy again.");
                ImGui.BeginDisabled(enemyDraftVersion != library.Version || !hit.IsValid || !damage.IsValid || hp < 1 ||
                    string.IsNullOrWhiteSpace(name));
                if (ActionButton("Save enemy")) SaveEnemy(enemyDraft);
                ImGui.EndDisabled();
                EndContentCard();
            }
        }
        ImGui.EndDisabled();
    }

    private void DrawSpawnLibrary(PlaySessionView room)
    {
        if (playSessionSeason is not { } season || origin is not { } uri || session is not { } actor) return;
        var now = DateTimeOffset.UtcNow;
        if (spawnRefresh.TryCollect(now, dataGeneration, out var library)) spawnLibrary = library;
        spawnRefresh.Start(now, dataGeneration, requests.Token, ct =>
            client.GetAsync<EnemyLibrary>(uri, $"api/v2/seasons/{season}/combat/enemies", actor.AccessToken, ct));
        if (UiPanels.HeadingButton("Enemy library", "Close", "Close")) enemySlide.Open = false;
        Wrapped("Drag a name onto an empty square.");
        DrawRefreshState(spawnRefresh, "Enemies");
        if (spawnLibrary == null) return;
        var folders = spawnFolders;
        if (folders.Refresh.TryCollect(now, dataGeneration, out var data)) folders.Apply(data);
        folders.Refresh.Start(now, dataGeneration, requests.Token, ct =>
            client.GetAsync<AmorRP.Contracts.Seasons.EditorFolders>(uri, $"api/v2/seasons/{season}/editor-folders/enemies", actor.AccessToken, ct));
        if (!ImGui.BeginTable("SpawnList", 1, ListRows)) return;
        DrawEditorFolderRows(folders, spawnLibrary.Entries.Where(e => e.Enabled).OrderBy(e => e.Stats.Name), e => e.Id, (e, branch) =>
        {
            SelectEditorTreeEntry(folders, branch, e.Id, e.Stats.Name + "###" + e.Id, false, false, false, true);
            if (CanEditBoard) SendBoardTool(new(room.Id, room.BoardVersion, BoardTool.EnemyPawn, e.Id), e.Stats.Name);
        });
        ImGui.EndTable();
    }

}
