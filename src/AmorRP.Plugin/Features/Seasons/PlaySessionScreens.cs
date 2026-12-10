using System.Globalization;
using System.Numerics;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private static readonly Vector4[] BoardColors =
    [
        new(.18f, .20f, .24f, 1), new(.33f, .20f, .15f, 1), new(.53f, .29f, .15f, 1),
        new(.46f, .40f, .15f, 1), new(.20f, .36f, .25f, 1), new(.17f, .32f, .43f, 1),
        new(.34f, .26f, .45f, 1), new(.49f, .20f, .25f, 1)
    ];
    private static readonly string[] BoardColorNames = ["Default", "Brown", "Orange", "Gold", "Green", "Blue", "Purple", "Red"];
    private readonly BackgroundRefresh<PlaySessionState> playSessionRefresh = new(TimeSpan.FromSeconds(5));
    private PlaySessionState playSession = new(null, []);
    private Guid? playSessionSeason;
    private string playSessionTitle = "", boardText = "";
    private int boardIndex, boardColor, boardDraftVersion;
    public bool HasPlaySessionInvites => playSession.Invites.Length > 0;
    private string PlaySessionPath => $"api/v2/seasons/{playSessionSeason}/play-session";

    private void ResetPlaySession()
    {
        playSessionRefresh.Reset();
        playSession = new(null, []);
        playSessionSeason = null;
        playSessionTitle = boardText = "";
        boardIndex = boardColor = boardDraftVersion = 0;
        boardFigurineDraft = null; figurineLabel = "";
    }

    private void TickPlaySession()
    {
        var active = communities.FirstOrDefault(season => season.SeasonState == "active")?.Id;
        if (active != playSessionSeason) { ResetPlaySession(); playSessionSeason = active; }
        var now = DateTimeOffset.UtcNow;
        if (!active.HasValue || session is not { } actor || actor.AccessExpiresAt <= now || origin is not { } uri || !serviceCompatible) return;
        if (playSessionRefresh.TryCollect(now, dataGeneration, out var result)) playSession = result;
        var endpoint = PlaySessionPath + "/presence";
        playSessionRefresh.Start(now, dataGeneration, requests.Token, ct => client.PostPresenceAsync<PlaySessionState>(uri, endpoint, actor.AccessToken, ct));
    }

    private void ChangePlaySession(PlaySessionEdit change, string activity)
    {
        if (playSessionSeason.HasValue)
            Mutate("POST", PlaySessionPath + "/commands", change, activity: activity);
    }

    private void DrawPlaySession()
    {
        DrawSectionHeading("Session");
        if (!playSessionSeason.HasValue) { Wrapped("An active season is required."); return; }
        DrawRefreshState(playSessionRefresh, "Session");
        if (!playSessionRefresh.HasLoaded) return;
        if (playSession.Current is not { } room)
        {
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 19);
            ImGui.InputTextWithHint("##PlaySessionTitle", "Session name", ref playSessionTitle, 321);
            ImGui.SameLine();
            ImGui.BeginDisabled(playSessionTitle.Length > 80 || PlainText.Error(playSessionTitle, 80) != null);
            if (ActionButton("Start session")) ChangePlaySession(new("start", Title: playSessionTitle), "Start session");
            ImGui.EndDisabled();
            if (playSession.Invites.Length == 0) return;
            DrawSectionHeading("Invitations");
            foreach (var invite in playSession.Invites)
            {
                ImGui.PushID(invite.Id.ToString());
                Wrapped(invite.Host.Length == 0 ? invite.Title : $"{invite.Title} · {invite.Host}");
                if (ActionButton("Join")) ChangePlaySession(new("accept", invite.Id), "Join session");
                ImGui.SameLine();
                if (ActionButton("Decline")) ChangePlaySession(new("decline", invite.Id), "Decline session invitation");
                ImGui.PopID();
            }
            return;
        }

        var host = room.HostId == session?.Character.Id;
        ImGui.TextColored(InventoryGold, room.Title);
        ImGui.SameLine();
        if (ActionButton("Leave session")) ChangePlaySession(new("leave", room.Id), "Leave session");
        var narrow = ImGui.GetContentRegionAvail().X < ImGui.GetFontSize() * 42;
        if (!ImGui.BeginTable("PlaySessionLayout", narrow ? 1 : 2, ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("Board", ImGuiTableColumnFlags.WidthStretch, .52f);
        if (!narrow) ImGui.TableSetupColumn("Activity", ImGuiTableColumnFlags.WidthStretch, .48f);
        ImGui.TableNextColumn();
        DrawPlayBoard(room, host);
        ImGui.TableNextColumn();
        DrawSessionPlayers(room, host);
        ImGui.Spacing();
        DrawSessionRolls(room);
        ImGui.EndTable();
    }

    private void DrawSessionPlayers(PlaySessionView room, bool host)
    {
        DrawSectionHeading("Players");
        if (ImGui.BeginTable("SessionRoster", host ? 3 : 2, ListRows))
        {
            ImGui.TableSetupColumn("Character", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed);
            if (host) ListActionsColumn(2);
            foreach (var person in room.Players)
            {
                ImGui.PushID(person.Id.ToString());
                ImGui.TableNextRow(); ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(person.Name);
                ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled(person.Invited ? "Invited" : person.Id == room.HostId ? "Host" : person.Online ? "Online" : "Offline");
                if (host)
                {
                    ImGui.TableNextColumn();
                    if (person.Id != room.HostId)
                    {
                        ImGui.BeginDisabled(!person.Online);
                        if (RowAction(FontAwesomeIcon.Crown, "Make host"))
                            ChangePlaySession(new("host", room.Id, person.Id), "Transfer session host");
                        ImGui.EndDisabled();
                        ImGui.SameLine();
                        if (RowAction(FontAwesomeIcon.Times, person.Invited ? "Withdraw invitation" : "Remove player", destructive: true))
                            ChangePlaySession(new("kick", room.Id, person.Id), "Remove session player");
                    }
                }
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        if (!host || !ImGui.CollapsingHeader("Invite from party", ImGuiTreeNodeFlags.DefaultOpen)) return;
        var targets = PartySessionTargets();
        if (targets.Length == 0) ImGui.TextDisabled("No other characters in your in-game party.");
        foreach (var target in targets)
        {
            var worldId = target.HomeWorldId.ToString(CultureInfo.InvariantCulture);
            var alreadyAdded = room.Players.Any(row => row.Name == target.Name && row.WorldId == worldId);
            ImGui.PushID(target.Name + "@" + target.HomeWorldId);
            ImGui.BeginDisabled(alreadyAdded || Busy);
            if (ActionButton("Invite " + target.Name.Replace("##", "# #"))) InvitePartyMember(room.Id, target);
            ImGui.EndDisabled();
            ImGui.PopID();
        }
    }

    private CharacterTarget[] PartySessionTargets() => party
        .Select(member => new CharacterTarget(member.Name.TextValue, member.World.RowId))
        .Where(target => target.HomeWorldId != 0 && target.Name.Length > 0
            && !(target.Name == player.CharacterName && target.HomeWorldId == player.HomeWorld.RowId))
        .Distinct().ToArray();

    private void InvitePartyMember(Guid room, CharacterTarget target)
    {
        if (origin is not { } uri || session is not { } actor || playSessionSeason is not { } season) return;
        var generation = dataGeneration;
        Start(async ct =>
        {
            var match = await FindSeasonCharacterAsync(uri, actor.AccessToken, season, target, ct)
                ?? throw new InvalidOperationException("This party member needs to sign into Amor RP first.");
            return () =>
            {
                if (generation == dataGeneration && playSession.Current?.Id == room && PartySessionTargets().Contains(target))
                    ChangePlaySession(new("invite", room, match.Character.Id), "Invite " + target.Name);
            };
        }, "Finding " + target.Name + "…");
    }

    private void DrawSessionRolls(PlaySessionView room)
    {
        DrawSectionHeading("Rolls");
        if (room.Rolls.Length == 0) { ImGui.TextDisabled("Rolls from Actions appear here."); return; }
        ImGui.BeginChild("SessionRollList", new(0, ImGui.GetFrameHeightWithSpacing() * 9), true);
        foreach (var entry in room.Rolls)
        {
            ImGui.TextColored(InventoryGold, entry.Roller);
            Wrapped(entry.Action);
            if (entry.Roll is { } roll)
            {
                var modifier = roll.Modifier + roll.Proficiency + roll.StatusModifier;
                Wrapped($"{roll.Die} {Signed(modifier)} = {roll.Total}");
            }
            if (entry.Detail.Length > 0) ImGui.TextDisabled(entry.Detail);
            ImGui.Separator();
        }
        ImGui.EndChild();
    }

    private void DrawPlayBoard(PlaySessionView room, bool host)
    {
        DrawSectionHeading("Board");
        const int side = PlaySessionEdit.BoardSide;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var cellSize = Math.Clamp((ImGui.GetContentRegionAvail().X - (side - 1) * gap) / side, 1, ImGui.GetFrameHeight() * 2.05f);
        var cells = room.Cells.ToDictionary(cell => cell.Index);
        var figurines = (room.Figurines ?? []).ToDictionary(figure => figure.Index);
        for (var index = 0; index < side * side; index++)
        {
            if (index % side != 0) ImGui.SameLine();
            ImGui.PushID(index);
            cells.TryGetValue(index, out var cell);
            figurines.TryGetValue(index, out var figure);
            var color = BoardColors[cell?.Color ?? 0];
            ImGui.PushStyleColor(ImGuiCol.Button, color);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Vector4.Lerp(color, Vector4.One, .18f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, Vector4.Lerp(color, Vector4.One, .27f));
            var label = figure == null ? CellLabel(cell?.Text, cellSize) : "";
            var selected = ImGui.Button(label + "###BoardCell", new Vector2(cellSize));
            ImGui.PopStyleColor(3);
            if (figure != null) DrawFigurine(figure, cellSize);
            if (ImGui.IsItemHovered() && (figure != null || cell?.Text.Length > 0))
            {
                ImGui.BeginTooltip();
                if (figure != null)
                {
                    var owner = room.Players.FirstOrDefault(player => player.Id == figure.OwnerId)?.Name;
                    ImGui.TextUnformatted(owner == null ? $"Enemy · {figure.Label}" : $"{figure.Label} · {owner}");
                }
                if (cell?.Text.Length > 0) Wrapped(cell.Text);
                ImGui.EndTooltip();
            }
            DrawFigurineDrag(room, figure, index, host);
            ImGui.PopID();
            if (!selected) continue;
            boardIndex = index;
            boardColor = cell?.Color ?? 0;
            boardText = cell?.Text ?? "";
            boardDraftVersion = room.BoardVersion;
            boardFigurineDraft = figure;
            figurineLabel = figure?.Label ?? "";
            ImGui.OpenPopup("Session cell");
        }
        if (!ImGui.BeginPopupModal("Session cell", ImGuiWindowFlags.AlwaysAutoResize)) return;
        ImGui.TextUnformatted($"{(char)('A' + boardIndex % side)}{1 + boardIndex / side}");
        DrawFigurineOptions(room, figurines.GetValueOrDefault(boardIndex), host);
        if (host)
        {
            var changed = room.BoardVersion != boardDraftVersion;
            if (changed) Wrapped("The board changed. Reopen this cell to edit it.");
            ImGui.BeginDisabled(changed);
            ImGui.Combo("Color", ref boardColor, BoardColorNames, BoardColorNames.Length);
            ImGui.InputTextMultiline("Text", ref boardText, 401, new(ImGui.GetFontSize() * 21, ImGui.GetTextLineHeightWithSpacing() * 3));
            ImGui.BeginDisabled(boardText.Length > PlaySessionEdit.MaximumCellText
                || PlainText.Error(boardText, PlaySessionEdit.MaximumCellText, multiline: true, required: false) != null);
            if (ActionButton("Save cell"))
            {
                ChangePlaySession(new("cell", room.Id, Cell: new(boardIndex, boardColor, boardText), BoardVersion: boardDraftVersion), "Edit session board");
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            ImGui.SameLine();
        }
        else
        {
            var current = cells.GetValueOrDefault(boardIndex);
            Wrapped(current?.Text.Length > 0 ? current.Text : "Empty cell");
        }
        if (ImGui.Button("Close")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }
    private static string CellLabel(string? text, float size)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var line = text.Split('\n', 2)[0].Replace("##", "# #");
        if (ImGui.CalcTextSize(line).X < size - 6) return line;
        var elements = StringInfo.ParseCombiningCharacters(line);
        for (var i = Math.Min(6, elements.Length - 1); i > 0; i--)
        {
            var preview = line[..elements[i]] + "…";
            if (ImGui.CalcTextSize(preview).X < size - 6) return preview;
        }
        return "•";
    }

}
