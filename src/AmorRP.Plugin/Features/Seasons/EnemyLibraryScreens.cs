using AmorRP.Plugin.Features.Enemies;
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
    private readonly EnemyDraft enemyEditor = new();
    private PanelSlide enemySlide;
    private readonly BackgroundRefresh<EnemyLibrary> spawnRefresh = new(TimeSpan.FromSeconds(15));
    private EnemyLibrary? spawnLibrary;
    private readonly FolderList spawnFolders = new("spawn", "Enemies");

    private void ResetEnemyLibrary()
    {
        enemyEditor.Accept(null);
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
        if (enemyRefresh.TryCollect(now, dataGeneration, out var result))
            enemyEditor.Refresh(result);
        if (origin is not { } uri || session is not { } actor || community == null) return;
        var path = CombatPath + "/enemies";
        enemyRefresh.Start(now, dataGeneration, requests.Token, ct => client.GetAsync<EnemyLibrary>(uri, path, actor.AccessToken, ct));
    }

    private void DrawEnemyLibrary()
    {
        ReadEnemies();
        ReadSkillLibrary();
        DrawRefreshState(enemyRefresh, "Enemy library");
        if (EnemyEditor.Draw(enemyEditor, skillEditor.Saved?.Skills ?? [],
                (label, ids) => CreatorSlot(label, "abilities", ids)) is { } request)
            Mutate("PUT", CombatPath + "/enemies", enemyEditor.ForSave(request), activity: "Save enemy library");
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
        FolderView.DrawRows(folders, spawnLibrary.Entries.Where(e => e.Enabled).OrderBy(e => e.Stats.Name), e => e.Id, (e, branch) =>
        {
            FolderView.SelectEntry(folders, branch, e.Id, e.Stats.Name + "###" + e.Id, false, false, false, true);
            if (CanEditBoard) SendBoardTool(new(room.Id, room.BoardVersion, BoardTool.EnemyPawn, e.Id), e.Stats.Name);
        });
        ImGui.EndTable();
    }

}
