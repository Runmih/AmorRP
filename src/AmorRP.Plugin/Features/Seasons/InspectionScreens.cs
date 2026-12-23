using AmorRP.Contracts.Roleplay;
using AmorRP.Contracts.Seasons;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Game;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private sealed record Inspected(Member Member, Inspection Details);
    private readonly BackgroundRefresh<Inspected?> inspectionRefresh = new(TimeSpan.FromSeconds(30));
    private CharacterTarget? inspectionTarget;
    private Guid? inspectionSeason;
    private Inspected? inspected;

    public void CloseInspection()
    {
        inspectionRefresh.Reset();
        inspected = null;
        inspectionTarget = null;
    }

    public void InspectCharacter(CharacterTarget target)
    {
        CloseInspection();
        inspectionTarget = target;
        inspectionSeason = community?.Id;
    }

    public void DrawInspection()
    {
        if (inspectionTarget is not { } target || community is not { } season || season.Id != inspectionSeason ||
            session is not { } actor || origin is not { } uri || SeasonGameplayUnavailable) return;
        var now = DateTimeOffset.UtcNow;
        if (inspectionRefresh.TryCollect(now, dataGeneration, out var result)) inspected = result;
        inspectionRefresh.Start(now, dataGeneration, requests.Token, async ct =>
        {
            var member = await FindSeasonCharacterAsync(uri, actor.AccessToken, season.Id, target, ct);
            if (member == null) return null;
            var details = await client.GetAsync<Inspection>(uri, $"api/v2/seasons/{season.Id}/combat/inspect/{member.Character.Id}", actor.AccessToken, ct);
            return new Inspected(member, details);
        });
        DrawRefreshState(inspectionRefresh, "Character");
        if (inspected == null)
        {
            if (inspectionRefresh.HasLoaded) Wrapped("Character unavailable in this season.");
            return;
        }
        var m = inspected.Member;
        BeginContentCard("Identity", m.Nickname ?? m.Character.DisplayName);
        Wrapped($"{m.Character.DisplayName} @ {m.Character.HomeWorldName}");
        if (m.Description.Length > 0) Wrapped(m.Description);
        EndContentCard();
        DrawSectionHeading("Classes");
        Wrapped(inspected.Details.Classes.Length == 0 ? "None" : string.Join(", ", inspected.Details.Classes));
        DrawSectionHeading("Equipped gear");
        if (inspected.Details.Gear.Length == 0) Wrapped("Unarmed");
        foreach (var item in inspected.Details.Gear) Wrapped(item);
        DrawSectionHeading("Badges");
        DrawBadgeCollection(m.Character.Id);
    }

    private sealed class RankingSample(string name, string unit, int[] scores)
    {
        public string Name = name, Unit = unit;
        public bool Visible = true;
        public int[] Scores = scores;
    }
    private readonly RankingSample[] samples =
    [
        new("Tower ascent", "Floor", [8, 12, 8, 5]),
        new("Monster hunters", "Kills", [22, 16, 10, 24]),
        new("Master artisans", "Items", [4, 1, 14, 7])
    ];

    private void DrawRankingsDemo(bool configure)
    {
        string[] names = ["Miha", "Makura", "Lina", "Ren"];
        ImGui.TextDisabled("Preview · Sample characters only. Changes are temporary.");
        for (var i = 0; i < samples.Length; i++)
        {
            var board = samples[i];
            if (!configure && !board.Visible) continue;
            ImGui.PushID(i);
            BeginContentCard("Rank", configure ? $"Ranking {i + 1}" : board.Name);
            if (configure)
            {
                ImGui.Checkbox("Show to players", ref board.Visible);
                ImGui.InputText("Title", ref board.Name, 60);
                ImGui.InputText("Score label", ref board.Unit, 30);
                for (var j = 0; j < names.Length; j++) ImGui.InputInt(names[j], ref board.Scores[j]);
            }
            else if (ImGui.BeginTable("Scores", 3, ListRows))
            {
                ImGui.TableSetupColumn("Rank");
                ImGui.TableSetupColumn("Character");
                ImGui.TableSetupColumn(board.Unit);
                ImGui.TableHeadersRow();
                foreach (var j in Enumerable.Range(0, names.Length).OrderByDescending(k => board.Scores[k]))
                {
                    ImGui.TableNextColumn();
                    ImGui.TextColored(InventoryGold, $"#{1 + board.Scores.Count(score => score > board.Scores[j])}");
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(names[j]);
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(board.Scores[j].ToString());
                }
                ImGui.EndTable();
            }
            EndContentCard();
            ImGui.PopID();
        }
        if (!configure && samples.All(b => !b.Visible)) Wrapped("No rankings published.");
    }
}
