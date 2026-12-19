using System.Globalization;
using System.Numerics;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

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
    private PlaySessionState playSession = new(null, [], []);
    private Guid? playSessionSeason;
    private string playSessionTitle = "", boardText = "";
    private int boardIndex, boardDraftVersion;
    private Guid? boardDraftRoom;
    private string playSessionError = "";
    private Guid? layoutDraftRoom;
    private PlaySessionBoardLayout? layoutSaved, layoutDraft;
    private int boardDraftGridSize;
    public bool HasPlaySessionInvites => playSession.Invites.Length > 0;
    private string PlaySessionPath => $"api/v2/seasons/{playSessionSeason}/play-session";

    private void ResetPlaySession()
    {
        playSessionRefresh.Reset();
        playSession = new(null, [], []);
        playSessionSeason = null;
        playSessionTitle = boardText = playSessionError = "";
        boardIndex = boardDraftVersion = 0;
        boardDraftRoom = layoutDraftRoom = null;
        layoutSaved = layoutDraft = null;
        boardFigurineDraft = null; figurineLabel = "";
        ResetSessionPanels();
    }

    private void TickPlaySession()
    {
        var active = communities.FirstOrDefault(season => season.SeasonState == "active")?.Id;
        if (active != playSessionSeason) { ResetPlaySession(); playSessionSeason = active; }
        var now = DateTimeOffset.UtcNow;
        if (!active.HasValue || session is not { } actor || actor.AccessExpiresAt <= now || origin is not { } uri || !serviceCompatible) return;
        if (playSessionRefresh.TryCollect(now, dataGeneration, out var result))
        {
            playSession = result;
            CollectSessionNotes();
        }
        SaveSessionNotes(now);
        var endpoint = PlaySessionPath + "/presence";
        playSessionRefresh.Start(now, dataGeneration, requests.Token, ct => client.PostPresenceAsync<PlaySessionState>(uri, endpoint, actor.AccessToken, ct));
    }

    private void ChangePlaySession(PlaySessionEdit change, string activity)
    {
        if (!playSessionSeason.HasValue || Busy || WriteBlocked || SeasonReadOnly) return;
        playSessionError = "";
        Mutate("POST", PlaySessionPath + "/commands", change, activity: activity);
    }

    private void DrawPlaySession()
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(InventoryGold, "SESSION");
        var room = playSession.Current;
        if (room != null)
        {
            ImGui.SameLine();
            if (ActionButton("Leave session")) ChangePlaySession(new("leave", room.Id), "Leave session");
            var label = playSession.Invites.Length > 0 ? $"Sessions ({playSession.Invites.Length} new)" : "Sessions";
            var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
            var buttonLeft = right - ImGui.CalcTextSize(label).X - ImGui.GetStyle().FramePadding.X * 2;
            if (buttonLeft > ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetStyle().ItemSpacing.X)
                ImGui.SameLine(buttonLeft);
            if (ImGui.Button(label + "###SessionDrawer"))
            {
                sessionDrawerOpen = !sessionDrawerOpen;
                if (sessionDrawerOpen) controlledEnemyId = null;
            }
        }
        if (!playSessionSeason.HasValue) { Wrapped("An active season is required."); return; }
        DrawRefreshState(playSessionRefresh, "Session");
        if (playSessionError.Length > 0) Wrapped(playSessionError);
        if (!playSessionRefresh.HasLoaded) return;
        if (room == null)
        {
            DrawSectionHeading("Sessions");
            DrawSessionList();
            return;
        }

        PrepareSessionPanels(room);

        ImGui.PushStyleColor(ImGuiCol.Text, InventoryGold);
        Wrapped(room.Title);
        ImGui.PopStyleColor();
        var host = room.HostId == session?.Character.Id;
        if (!ImGui.BeginTable("PlaySessionLayout", 3, ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("Rolls", ImGuiTableColumnFlags.WidthStretch, .24f);
        ImGui.TableSetupColumn("Board", ImGuiTableColumnFlags.WidthStretch, .52f);
        ImGui.TableSetupColumn("Players", ImGuiTableColumnFlags.WidthStretch, .24f);
        ImGui.TableNextColumn();
        DrawSessionRolls(room);
        ImGui.TableNextColumn();
        ImGui.PushID(room.Id.ToString());
        DrawPlayBoard(room, host);
        ImGui.PopID();
        ImGui.TableNextColumn();
        DrawSessionPlayers(room, host);
        ImGui.Spacing();
        DrawSessionEnemies(room, host);
        ImGui.Spacing();
        DrawSessionNotes(room, host);
        ImGui.EndTable();
        DrawSessionSideWindows(room, host);
    }

    private void DrawSessionList()
    {
        DrawSessionStart();
        if (BeginRecipeColumns("SessionDrawerLists", 24, 1, 1))
        {
            ImGui.TableNextColumn();
            DrawSessionListings("Hosted", hosted: true);
            ImGui.TableNextColumn();
            DrawSessionListings("Joined", hosted: false);
            ImGui.EndTable();
        }
        DrawSessionInvites();
    }

    private void DrawSessionStart(bool stacked = false)
    {
        if (playSession.Sessions.Length >= PlaySessionEdit.ActiveSessionLimit)
        {
            ImGui.TextDisabled("You’re in the maximum of five sessions.");
            return;
        }
        ImGui.SetNextItemWidth(stacked ? -1 : Math.Max(ImGui.GetFontSize() * 4,
            Math.Min(ImGui.GetFontSize() * 19, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize("Start session").X - ImGui.GetStyle().ItemSpacing.X * 3)));
        ImGui.InputTextWithHint("##PlaySessionTitle", "Session name", ref playSessionTitle, 321);
        if (!stacked) ImGui.SameLine();
        ImGui.BeginDisabled(playSessionTitle.Length > 80 || PlainText.Error(playSessionTitle, 80) != null);
        if (ActionButton("Start session")) ChangePlaySession(new("start", Title: playSessionTitle), "Start session");
        ImGui.EndDisabled();
    }

    private void DrawSessionListings(string label, bool hosted)
    {
        DrawSectionHeading(label);
        var listings = playSession.Sessions.Where(room => room.Hosted == hosted).ToArray();
        if (listings.Length == 0) ImGui.TextDisabled("None");
        foreach (var listing in listings)
        {
            ImGui.PushID(listing.Id.ToString());
            var selected = playSession.Current?.Id == listing.Id;
            ImGui.BeginDisabled(Busy || WriteBlocked || SeasonReadOnly);
            if (ImGui.Selectable(listing.Title.Replace("##", "# #") + "###SessionEntry", selected) && !selected)
                ChangePlaySession(new("select", listing.Id), "Open " + listing.Title);
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(listing.Title);
            ImGui.PopID();
        }
    }

    private void DrawSessionInvites()
    {
        if (playSession.Invites.Length == 0) return;
        DrawSectionHeading("Invitations");
        foreach (var invite in playSession.Invites)
        {
            ImGui.PushID(invite.Id.ToString());
            Wrapped(invite.Host.Length == 0 ? invite.Title : $"{invite.Title} · {invite.Host}");
            ImGui.BeginDisabled(playSession.Sessions.Length >= PlaySessionEdit.ActiveSessionLimit);
            if (ActionButton("Join")) ChangePlaySession(new("accept", invite.Id), "Join session");
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ActionButton("Decline")) ChangePlaySession(new("decline", invite.Id), "Decline session invitation");
            ImGui.PopID();
        }
    }

    private void DrawSessionNotes(PlaySessionView room, bool host)
    {
        DrawSectionHeading("Session notes");
        if (!host)
        {
            if (room.Notes.Length > 0) Wrapped(room.Notes);
            else ImGui.TextDisabled("No notes yet.");
            return;
        }

        DrawSessionNoteInput(room.Id, false, "##SharedSessionNotes");
        ImGui.Spacing();
        DrawSectionHeading("Private Host Notes");
        DrawSessionNoteInput(room.Id, true, "##PrivateSessionNotes");
    }

    private void DrawSessionPlayers(PlaySessionView room, bool host)
    {
        if (host) DrawSessionInvitesFromParty(room);
        DrawSectionHeading("Players");
        foreach (var person in room.Players)
        {
            ImGui.PushID(person.Id.ToString());
            BeginContentCard("SessionPlayer", person.Name);
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled(person.Invited ? "Invited" : person.Id == room.HostId ? "Host" : person.Online ? "Online" : "Offline");
            if (host && person.Id != room.HostId)
            {
                ImGui.SameLine();
                ImGui.BeginDisabled(!person.Online);
                if (RowAction(FontAwesomeIcon.Crown, "Make host"))
                    ChangePlaySession(new("host", room.Id, person.Id), "Transfer session host");
                ImGui.EndDisabled();
                ImGui.SameLine();
                if (RowAction(FontAwesomeIcon.Times, person.Invited ? "Withdraw invitation" : "Remove player", destructive: true))
                    ChangePlaySession(new("kick", room.Id, person.Id), "Remove session player");
            }
            if (person.Vitals is { } vitals)
            {
                DrawHealthBar(vitals.HitPoints, vitals.MaxHitPoints);
                ImGui.TextUnformatted($"Movement {vitals.Movement}");
            }
            if (!person.Invited && (person.Id != session?.Character.Id || host && controlledEnemyId != null))
                DrawSessionTargetButton(new(person.Id, null));
            EndContentCard(SessionPlayerOutline);
            ImGui.PopID();
        }
    }

    private void DrawSessionInvitesFromParty(PlaySessionView room)
    {
        if (!ImGui.CollapsingHeader("Invite from party", ImGuiTreeNodeFlags.DefaultOpen)) return;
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
            if (entry.Detail.Length > 0) Wrapped(entry.Detail);
            ImGui.Separator();
        }
        ImGui.EndChild();
    }

    private void DrawPlayBoard(PlaySessionView room, bool host)
    {
        DrawSectionHeading("Board");
        if (host) DrawBoardLayout(room);
        var side = room.GridSize;
        var cellSize = room.CellSize * ImGuiHelpers.GlobalScale;
        var spacing = ImGui.GetStyle().ItemSpacing;
        var boardHeight = side * cellSize + (side - 1) * spacing.Y;
        var boardWidth = side * cellSize + (side - 1) * spacing.X;
        var maxHeight = Math.Max(ImGui.GetFrameHeight() * 8, ImGui.GetWindowHeight() * .65f);
        var scrollbar = boardWidth > ImGui.GetContentRegionAvail().X ? ImGui.GetStyle().ScrollbarSize : 0;
        var cells = room.Cells.ToDictionary(cell => cell.Index);
        var figurines = (room.Figurines ?? []).ToDictionary(figure => figure.Index);
        var openCell = false;
        if (ImGui.BeginChild("SessionGrid", new Vector2(0, Math.Min(maxHeight, boardHeight + scrollbar + 2)),
                false, ImGuiWindowFlags.HorizontalScrollbar))
        {
            var boardLeft = ImGui.GetCursorPosX() + Math.Max(0, (ImGui.GetContentRegionAvail().X - boardWidth) / 2);
            openCell = DrawBoardCells(room, host, cellSize, boardLeft, cells, figurines);
        }
        ImGui.EndChild();
        if (openCell) ImGui.OpenPopup("Session cell");
        DrawSessionActions(room);
        DrawBoardTools(room, host);
        if (boardDraftRoom != room.Id || !ImGui.BeginPopupModal("Session cell", ImGuiWindowFlags.AlwaysAutoResize)) return;
        if (side != boardDraftGridSize)
        {
            Wrapped("The grid was resized. Reopen the square to edit it.");
            if (ImGui.Button("Close")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }
        ImGui.TextUnformatted($"{(char)('A' + boardIndex % side)}{1 + boardIndex / side}");
        DrawFigurineOptions(room, figurines.GetValueOrDefault(boardIndex), host);
        if (host)
        {
            var changed = room.BoardVersion != boardDraftVersion;
            if (changed) Wrapped("The board changed. Reopen this cell to edit it.");
            ImGui.BeginDisabled(changed);
            ImGui.InputTextMultiline("Text", ref boardText, 401, new(ImGui.GetFontSize() * 21, ImGui.GetTextLineHeightWithSpacing() * 3));
            ImGui.BeginDisabled(boardText.Length > PlaySessionEdit.MaximumCellText
                || PlainText.Error(boardText, PlaySessionEdit.MaximumCellText, multiline: true, required: false) != null);
            if (ActionButton("Save cell"))
            {
                ChangePlaySession(new("cell", room.Id, Cell: new(boardIndex, cells.GetValueOrDefault(boardIndex)?.Color ?? 0, boardText), BoardVersion: boardDraftVersion), "Edit session board");
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            ImGui.SameLine();
        }
        if (ImGui.Button("Close")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }
    private void DrawBoardLayout(PlaySessionView room)
    {
        if (ImGui.Button("Board settings")) boardSettingsOpen = !boardSettingsOpen;
        var progress = SlideProgress(ref boardSettingsProgress, boardSettingsOpen, .16f);
        if (progress <= 0) return;
        var style = ImGui.GetStyle();
        var height = ImGui.GetFrameHeight() * 3 + ImGui.GetTextLineHeight() + style.ItemSpacing.Y * 4;
        ImGui.BeginChild("SessionBoardSettingsSlide", new(0, Math.Max(1, height * progress)), false,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        var saved = new PlaySessionBoardLayout(room.GridSize, room.CellSize);
        if (layoutDraftRoom != room.Id || layoutSaved != saved)
        {
            layoutDraftRoom = room.Id;
            layoutSaved = layoutDraft = saved;
        }
        var side = layoutDraft!.GridSize;
        var size = layoutDraft.CellSize;
        ImGui.BeginDisabled(!CanEditBoard || !boardSettingsOpen);
        ImGui.SliderInt("Grid size", ref side, PlaySessionEdit.MinimumGridSize, PlaySessionEdit.MaximumGridSize);
        ImGui.TextDisabled($"{side} × {side} squares");
        ImGui.SliderInt("Cell size", ref size, PlaySessionEdit.MinimumCellSize, PlaySessionEdit.MaximumCellSize);
        layoutDraft = new(side, size);
        ImGui.BeginDisabled(layoutDraft == saved);
        if (ActionButton("Apply board settings"))
            ChangePlaySession(new("layout", room.Id, BoardVersion: room.BoardVersion, Layout: layoutDraft), "Resize session board");
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        ImGui.EndChild();
    }

    private bool DrawBoardCells(PlaySessionView room, bool host, float cellSize, float boardLeft,
        Dictionary<int, PlaySessionCell> cells, Dictionary<int, PlaySessionFigurine> figurines)
    {
        var side = room.GridSize;
        var openCell = false;
        for (var index = 0; index < side * side; index++)
        {
            if (index % side == 0) ImGui.SetCursorPosX(boardLeft);
            else ImGui.SameLine();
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
            if (figure != null)
            {
                var target = FigurineTarget(figure);
                DrawFigurine(figure, cellSize, sessionTarget == target);
                if (selected) sessionTarget = sessionTarget == target ? null : target;
            }
            var edit = ImGui.IsItemClicked(ImGuiMouseButton.Right);
            if (ImGui.IsItemHovered() && (figure != null || cell?.Text.Length > 0))
            {
                ImGui.BeginTooltip();
                if (figure != null)
                {
                    var owner = room.Players.FirstOrDefault(player => player.Id == figure.OwnerId)?.Name;
                    ImGui.TextUnformatted(figure.Enemy is { } enemy ? $"{enemy.Name} · AC {enemy.ArmorClass}" : $"{figure.Label} · {owner}");
                    if (CanControlFigurine(figure, host)) ImGui.TextDisabled("Right-click to edit pawn");
                }
                if (cell?.Text.Length > 0) Wrapped(cell.Text);
                ImGui.EndTooltip();
            }
            if (figure != null) DrawFigurineDrag(room, figure, host);
            AcceptBoardDrop(room, index, cell, figure, host);
            ImGui.PopID();
            if (!(edit || selected && figure == null && host) || !host && (figure == null || !CanControlFigurine(figure, host))) continue;
            boardIndex = index;
            boardDraftRoom = room.Id;
            boardDraftGridSize = side;
            boardText = cell?.Text ?? "";
            boardDraftVersion = room.BoardVersion;
            boardFigurineDraft = figure;
            figurineLabel = figure?.Label ?? "";
            openCell = true;
        }
        return openCell;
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
