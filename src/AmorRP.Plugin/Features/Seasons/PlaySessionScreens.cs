using AmorRP.Plugin.Features.Terrain;
using System.Globalization;
using System.Numerics;
using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using AmorRP.Plugin.Services.Game;
using AmorRP.Plugin.Services.Ui;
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
    private string joinCode = "";
    private string playSessionTitle = "", boardText = "";
    private int boardIndex, boardDraftVersion;
    private Guid? boardDraftRoom;
    private string playSessionError = "";
    public Func<PlaySessionView?, bool, AmorRP.Contracts.Auth.Character, PlaySessionPresence?>? ObserveSessionProximity { private get; set; }
    private Guid? layoutDraftRoom;
    private PlaySessionBoardLayout? layoutSaved, layoutDraft;
    private PlaySessionBoardLayout? boardDraftLayout;
    public bool HasPlaySessionInvites => playSession.Invites.Length > 0;
    private string PlaySessionPath => $"api/v2/seasons/{playSessionSeason}/play-session";

    private void ResetPlaySession()
    {
        playSessionRefresh.Reset();
        playSession = new(null, [], []);
        ResetSpawnLibrary();
        playSessionSeason = null;
        joinCode = playSessionTitle = boardText = playSessionError = "";
        boardIndex = boardDraftVersion = 0;
        boardDraftRoom = layoutDraftRoom = null;
        layoutSaved = layoutDraft = boardDraftLayout = null;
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
        playSessionRefresh.Start(now, dataGeneration, requests.Token, ct =>
        {
            var sample = ObserveSessionProximity?.Invoke(playSession.Current, playSession.WorldProximityEnabled, actor.Character);
            return client.PostPresenceAsync<PlaySessionState>(uri, endpoint, actor.AccessToken, ct, sample);
        });
    }

    private void ChangePlaySession(PlaySessionEdit change, string activity)
    {
        if (!playSessionSeason.HasValue || Busy || WriteBlocked || SeasonGameplayUnavailable) return;
        playSessionError = "";
        Mutate("POST", PlaySessionPath + "/commands", change, activity: activity);
    }

    private void DrawPlaySession()
    {
        if (!playSessionSeason.HasValue) { Wrapped("An active season is required."); return; }
        DrawRefreshState(playSessionRefresh, "Session");
        if (playSessionError.Length > 0) Wrapped(playSessionError);
        if (!playSessionRefresh.HasLoaded) return;
        if (playSession.Current is not { } room)
        {
            DrawSectionHeading("Sessions");
            DrawSessionList();
            return;
        }

        PrepareSessionPanels(room);
        var host = room.HostId == session?.Character.Id;
        var inviteCount = playSession.Invites.Length;
        var label = inviteCount == 0 ? "Sessions" : $"Sessions ({inviteCount})";
        var padding = ImGui.GetStyle().FramePadding.X * 2;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var buttonWidth = ImGui.CalcTextSize(label).X + padding;
        var start = ImGui.GetCursorPosX();
        var buttonX = Math.Max(start, start + ImGui.GetContentRegionAvail().X - buttonWidth);
        var actionsWidth = ImGui.CalcTextSize("Leave session").X + padding;
        if (host && room.Encounter != null)
            actionsWidth += spacing + ImGui.CalcTextSize("End combat").X + padding;
        var wrapActions = start + ImGui.CalcTextSize(room.Title).X + actionsWidth + spacing * 2 > buttonX;

        ImGui.AlignTextToFramePadding();
        ImGui.PushTextWrapPos(Math.Max(start + ImGui.GetFontSize(), buttonX - spacing));
        ImGui.TextColored(InventoryGold, room.Title);
        ImGui.PopTextWrapPos();
        if (!wrapActions) DrawSessionActions(room, host);
        if (UiPanels.FitsOnLine(buttonWidth)) ImGui.SameLine(buttonX);
        else ImGui.SetCursorPosX(buttonX);
        if (sessionDrawer.Open) ImGui.PushStyleColor(ImGuiCol.Button, PluginTheme.SelectedButton);
        var toggle = ImGui.Button(label + "###DrawerTab");
        if (sessionDrawer.Open) ImGui.PopStyleColor();
        if (toggle) sessionDrawer.Open = !sessionDrawer.Open;
        if (wrapActions) DrawSessionActions(room, host);

        sessionDrawer.Draw("SessionDrawer", () => DrawSessionWorkspace(room, host), DrawSessionDrawer);
    }

    private void DrawSessionActions(PlaySessionView room, bool host)
    {
        ImGui.BeginDisabled(!CanEditBoard);
        if (host && room.Encounter is { } battle)
        {
            UiPanels.ContinueLine(ImGui.CalcTextSize("End combat").X + ImGui.GetStyle().FramePadding.X * 2);
            if (ImGui.Button("End combat")) ChangePlaySession(new("end_combat", room.Id, TurnId: battle.TurnId), "End combat");
        }
        UiPanels.ContinueLine(ImGui.CalcTextSize("Leave session").X + ImGui.GetStyle().FramePadding.X * 2);
        if (ImGui.Button("Leave session")) ChangePlaySession(new("leave", room.Id), "Leave session");
        ImGui.EndDisabled();
    }

    private void DrawSessionWorkspace(PlaySessionView room, bool host)
    {
        var enemy = host && room.Encounter is { Current.Player: null } encounter
            ? room.Figurines?.FirstOrDefault(f => f.Id == encounter.Current.Pawn && f.Enemy != null) : null;
        if (enemy == null) controlledEnemyId = null;
        else if (controlledEnemyId != enemy.Id) OpenEnemyControls(enemy);
        DrawInitiative(room, host);
        var available = ImGui.GetContentRegionAvail();
        var height = Math.Max(ImGui.GetFrameHeight() * 6, available.Y - ImGui.GetStyle().ItemSpacing.Y);
        if (available.X < ImGui.GetFontSize() * 33)
        {
            DrawSessionBoardPanel(room, host, height * .66f);
            if (!BeginFormColumns("SessionCompactLayout", 19, 1, 1)) return;
            ImGui.TableNextColumn();
            DrawSessionRollPanel(room, height * .42f);
            ImGui.TableNextColumn();
            DrawSessionRosterPanel(room, host, height * .42f);
        }
        else
        {
            if (!BeginFormColumns("PlaySessionLayout", 0, .95f, 2.1f, 1.03f)) return;
            ImGui.TableNextColumn();
            DrawSessionRollPanel(room, height);
            ImGui.TableNextColumn();
            DrawSessionBoardPanel(room, host, height);
            ImGui.TableNextColumn();
            DrawSessionRosterPanel(room, host, height);
        }
        ImGui.EndTable();
    }

    private float sessionActionShare = .64f;
    private int sessionHpDraft;

    private void DrawSessionRollPanel(PlaySessionView room, float height)
    {
        var reveal = enemySlide.Advance(.2f);
        if (reveal > 0 && room.HostId == session?.Character.Id)
        {
            var width = ImGui.GetContentRegionAvail().X;
            if (UiPanels.BeginSurface("EnemyDrawer", new(Math.Max(1, width * reveal), height), UiPanels.NoScroll))
            {
                if (ImGui.BeginChild("LibraryContents", new(Math.Max(1, width - 2 * ImGui.GetStyle().WindowPadding.X), 0)))
                    DrawSpawnLibrary(room);
                ImGui.EndChild();
            }
            UiPanels.EndSurface();
            return;
        }
        var frame = ImGui.GetFrameHeight();
        var divider = Math.Max(8f, frame * .4f);
        var panels = Math.Max(frame * 11, height - divider - 2 * ImGui.GetStyle().ItemSpacing.Y);
        var actionHeight = Math.Clamp(panels * sessionActionShare, frame * 5, Math.Max(frame * 5, panels - frame * 4));
        var top = ImGui.GetCursorScreenPos().Y;
        if (UiPanels.BeginSurface("SessionActionPanel", new(0, actionHeight), UiPanels.NoScroll))
        {
            ImGui.PushID(room.Id.ToString());
            var me = room.Players.FirstOrDefault(p => p.Id == session?.Character.Id);
            var enemy = room.Figurines?.FirstOrDefault(f => f.Id == controlledEnemyId);
            var mine = room.Encounter?.Current.Player == me?.Id || enemy != null;
            var showTurn = room.Encounter != null && (mine || room.HostId == session?.Character.Id);
            var contentHeight = showTurn ? -ImGui.GetFrameHeightWithSpacing() : 0;
            if (ImGui.BeginChild("ActionContents", new(0, contentHeight)))
            {
                var showingTrap = DrawTrapControls(room);
                if (!showingTrap && enemy != null) DrawEnemyControls(room, enemy);
                else if (!showingTrap)
                {
                    if (me?.Vitals is { } vitals)
                    {
                        var pawn = room.Figurines?.FirstOrDefault(f => f.OwnerId == me.Id);
                        DrawSectionHeading(pawn == null ? me.Name : $"{pawn.Label} · {me.Name}");
                        DrawHealthBar(vitals.HitPoints, vitals.MaxHitPoints);
                        DrawAbilityPointsBar(vitals.AbilityPoints, vitals.MaxAbilityPoints);
                        DrawArmorBar(vitals.Protection);
                        if (room.Potions is { Length: > 0 } potions)
                        {
                            var turn = room.Encounter;
                            var used = turn?.PotionUsed == true && turn.Current.Player == me.Id;
                            DrawSectionHeading(used ? "Potions · Used this turn" : "Potions");
                            ImGui.BeginDisabled(used || vitals.HitPoints <= 0 || !CanEditBoard ||
                                turn != null && (turn.Current.Player != me.Id || turn.Current.Stun > 0));
                            DrawReadyPotionSlots(potions, room: room);
                            ImGui.EndDisabled();
                        }
                        Wrapped($"AC {me.ArmorClass}   ·   Movement {vitals.Movement}");
                    }
                    if (room.Figurines?.Any(f => f.OwnerId == me?.Id) == true) DrawSessionActions(room);
                    else DrawPawnPlacement(room);
                }
            }
            ImGui.EndChild();
            if (showTurn && room.Encounter is { } battle)
            {
                ImGui.BeginDisabled(!CanEditBoard);
                if (ImGui.Button(mine ? "End turn" : "Skip turn", new Vector2(-1, 0)))
                    ChangePlaySession(new("end_turn", room.Id, TurnId: battle.TurnId), "End turn");
                ImGui.EndDisabled();
            }
            ImGui.PopID();
        }
        UiPanels.EndSurface();
        var start = ImGui.GetCursorScreenPos();
        var dividerWidth = Math.Max(1, ImGui.GetContentRegionAvail().X);
        ImGui.InvisibleButton("##ActionLogDivider", new Vector2(dividerWidth, divider));
        var dragging = ImGui.IsItemActive();
        var hovered = ImGui.IsItemHovered();
        if (hovered || dragging) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNs);
        if (dragging)
            sessionActionShare = Math.Clamp((ImGui.GetMousePos().Y - top - divider / 2 - ImGui.GetStyle().ItemSpacing.Y) / panels,
                frame * 5 / panels, Math.Max(frame * 5 / panels, 1 - frame * 4 / panels));
        var color = ImGui.GetColorU32(hovered || dragging ? ImGuiCol.SeparatorActive : ImGuiCol.Separator);
        var mid = start + new Vector2(dividerWidth / 2, divider / 2);
        var handle = new Vector2(dividerWidth * .16f, 0);
        ImGui.GetWindowDrawList().AddLine(mid - handle, mid + handle, color, 3);
        var rollHeight = panels - actionHeight;
        if (UiPanels.BeginSurface("SessionRollPanel", new(0, rollHeight), UiPanels.NoScroll))
        {
            DrawSectionHeading("Action Log");
            if (ImGui.BeginChild("ActionLogEntries", new(0, 0))) DrawSessionRolls(room);
            ImGui.EndChild();
        }
        UiPanels.EndSurface();
    }

    private void DrawSessionBoardPanel(PlaySessionView room, bool host, float height)
    {
        if (UiPanels.BeginSurface("SessionBoardPanel", new(0, height)))
        {
            ImGui.PushID(room.Id.ToString());
            DrawPlayBoard(room, host);
            DrawSessionNotes(room, host);
            ImGui.PopID();
        }
        UiPanels.EndSurface();
    }

    private void DrawSessionRosterPanel(PlaySessionView room, bool host, float height)
    {
        if (UiPanels.BeginSurface("SessionRosterPanel", new(0, height)))
        {
            DrawSessionPlayers(room, host);
            ImGui.Spacing();
            DrawSessionEnemies(room);
            ImGui.Spacing();
            DrawSectionHeading("Private notes");
            DrawSessionNoteInput(room.Id, true, "##PrivateSessionNotes");
        }
        UiPanels.EndSurface();
    }

    private void DrawSessionDrawer()
    {
        DrawSectionHeading("Sessions");
        DrawSessionListings("Hosted", hosted: true);
        DrawSessionListings("Joined", hosted: false);
        DrawSessionInvites();
        DrawSessionStart(stacked: true);
        if (playSession.Current is { } active && active.HostId == session?.Character.Id)
        {
            if (ImGui.Button("Close session…")) ImGui.OpenPopup("Delete session");
            if (ImGui.BeginPopup("Delete session"))
            {
                ImGui.TextUnformatted("Delete this session for everyone?");
                if (ActionButton("Delete permanently"))
                {
                    ChangePlaySession(new("close", active.Id), "Close session");
                    ImGui.CloseCurrentPopup();
                }
                ImGui.EndPopup();
            }
        }
    }

    private void DrawSessionList()
    {
        DrawSessionStart();
        if (BeginFormColumns("SessionDrawerLists", 24, 1, 1))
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
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 7);
        ImGui.InputTextWithHint("##JoinCode", "Invite code", ref joinCode, 7);
        ImGui.SameLine();
        ImGui.BeginDisabled(joinCode.Length != 6);
        if (ActionButton("Join")) ChangePlaySession(new("join_code", Title: joinCode), "Join session");
        ImGui.EndDisabled();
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
            ImGui.BeginDisabled(Busy || WriteBlocked || SeasonGameplayUnavailable);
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
    }

    private void DrawSessionPlayers(PlaySessionView room, bool host)
    {
        if (host)
        {
            var target = ReadActionsTarget();
            if (UiPanels.HeadingButton("Players", "Invite target", target?.Name ?? "Select a player in game", disabled: target == null) && target != null)
                InviteTarget(room.Id, target);
            if (room.InviteCode is { } code)
            {
                if (ImGui.Button("Copy " + code)) ImGui.SetClipboardText(code);
                ImGui.SameLine();
            }
            if (ActionButton(room.InviteCode == null ? "Create invite code" : "Disable code"))
                ChangePlaySession(new("code", room.Id), "Toggle invite code");
        }
        else DrawSectionHeading("Players");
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
                if (CanEdit("combat.health"))
                {
                    ImGui.SameLine();
                    if (ImGui.SmallButton("Edit HP"))
                    {
                        sessionHpDraft = vitals.HitPoints;
                        ImGui.OpenPopup("SessionHealth");
                    }
                    if (ImGui.BeginPopup("SessionHealth"))
                    {
                        ImGui.TextColored(InventoryGold, person.Name);
                        ImGui.TextUnformatted($"Current HP {vitals.HitPoints} / {vitals.MaxHitPoints}");
                        DrawHealthEditor(person.Id, ref sessionHpDraft, vitals.MaxHitPoints);
                        ImGui.EndPopup();
                    }
                }
                DrawSessionUnitVitals(vitals);
                DrawSessionMoodles(room, person.Id);
                if (person.Scores is { Length: 6 } scores)
                {
                    ImGui.TextColored(InventoryGold, $"AC {person.ArmorClass} · Hover for stats");
                    if (ImGui.IsItemHovered())
                    {
                        using (UiTooltip.Begin())
                        {
                            ImGui.TextUnformatted($"STR {scores[0]}    DEX {scores[1]}    CON {scores[2]}");
                            ImGui.TextUnformatted($"INT {scores[3]}    WIS {scores[4]}    CHA {scores[5]}");
                        }
                    }
                }
            }
            if (!person.Invited && (person.Id != session?.Character.Id || host && controlledEnemyId != null))
                DrawSessionTargetButton(new(person.Id, null));
            EndContentCard(SessionPlayerOutline);
            ImGui.PopID();
        }
    }

    private static void DrawSessionUnitVitals(CharacterVitals vitals, int? armorClass = null)
    {
        DrawHealthBar(vitals.HitPoints, vitals.MaxHitPoints);
        if (armorClass == null) DrawAbilityPointsBar(vitals.AbilityPoints, vitals.MaxAbilityPoints);
        DrawArmorBar(vitals.Protection);
        Wrapped(armorClass is { } ac ? $"Movement {vitals.Movement} · AC {ac}" : $"Movement {vitals.Movement}");
    }

    private void InviteTarget(Guid room, CharacterTarget target)
    {
        if (origin is not { } uri || session is not { } actor || playSessionSeason is not { } season) return;
        var generation = dataGeneration;
        Start(async ct =>
        {
            var match = await FindSeasonCharacterAsync(uri, actor.AccessToken, season, target, ct)
                ?? throw new InvalidOperationException("This character needs to sign into Amor RP first.");
            return () =>
            {
                if (generation == dataGeneration && playSession.Current?.Id == room && ReadActionsTarget() == target)
                    ChangePlaySession(new("invite", room, match.Character.Id), "Invite " + target.Name);
            };
        }, "Finding " + target.Name + "…");
    }

    private void DrawSessionRolls(PlaySessionView room)
    {
        if (room.Rolls.Length == 0) { ImGui.TextDisabled("Actions and skipped turns appear here."); return; }
        foreach (var entry in room.Rolls)
        {
            ImGui.PushID(entry.Id.ToString());
            BeginContentCard("SessionRoll", entry.Roller);
            Wrapped(entry.Action);
            if (entry.Roll is { } roll && entry.Detail.Length == 0)
            {
                var modifier = roll.Modifier + roll.Proficiency + roll.StatusModifier;
                ImGui.TextColored(InventoryGold, $"{roll.Die} {Signed(modifier)} = {roll.Total}");
            }
            if (entry.Detail.Length > 0)
            {
                Wrapped(entry.Detail);
                if (ImGui.IsItemHovered() && entry.Roll is { } hit && SkillAbilities.Contains(hit.Ability)
                    && entry.Detail.StartsWith("Hit roll:", StringComparison.Ordinal))
                    UiTooltip.Show($"Accuracy {Signed(hit.Total - hit.Die)}\n" +
                        RollBonuses(hit.Ability, hit.Modifier, hit.Proficiency, hit.StatusModifier));
            }
            EndContentCard();
            ImGui.PopID();
        }
    }

    private void DrawPlayBoard(PlaySessionView room, bool host)
    {
        if (host)
        {
            if (UiPanels.HeadingButton("Board", "Board settings", "Board settings")) boardSettingsSlide.Open = !boardSettingsSlide.Open;
            for (var mode = 0; mode < 2; mode++)
            {
                if (mode > 0) ImGui.SameLine();
                if (UiPanels.TintedButton(mode switch { 1 => "Terrain", _ => "Play" }, Vector2.Zero,
                    boardMode == mode ? PluginTheme.SelectedButton : ImGui.GetStyle().Colors[(int)ImGuiCol.Button])) { boardMode = mode; enemySlide.Open = false; }
            }
            UiPanels.ContinueLine(ImGui.CalcTextSize("Enemies").X + ImGui.GetStyle().FramePadding.X * 2);
            if (UiPanels.TintedButton("Enemies", Vector2.Zero, enemySlide.Open ? PluginTheme.SelectedButton : ImGui.GetStyle().Colors[(int)ImGuiCol.Button]))
            {
                boardMode = 0;
                enemySlide.Open = !enemySlide.Open;
            }
            DrawBoardLayout(room);
            if (boardSettingsSlide.Open) DrawBoardTransfer(room);
        }
        else DrawSectionHeading("Board");

        var layout = room.Layout;
        var cellSize = layout.CellSize * ImGuiHelpers.GlobalScale;
        var gap = 3 * ImGuiHelpers.GlobalScale;
        var padding = 6 * ImGuiHelpers.GlobalScale;
        var boardHeight = layout.RowCount * cellSize + (layout.RowCount - 1) * gap;
        var boardWidth = layout.Columns * cellSize + (layout.Columns - 1) * gap;
        var maxHeight = Math.Max(ImGui.GetFrameHeight() * 6, ImGui.GetWindowHeight() * .66f);
        var scrollbar = boardWidth + padding * 2 > ImGui.GetContentRegionAvail().X ? ImGui.GetStyle().ScrollbarSize : 0;
        var cells = room.Cells.ToDictionary(cell => cell.Index);
        var figurines = (room.Figurines ?? []).ToDictionary(figure => figure.Index);
        var openCell = false;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(padding));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(gap));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg]);
        if (ImGui.BeginChild("SessionGrid", new Vector2(0, Math.Min(maxHeight, boardHeight + scrollbar + padding * 2)),
                false, ImGuiWindowFlags.HorizontalScrollbar | ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            var boardLeft = ImGui.GetCursorPosX() + Math.Max(0, (ImGui.GetContentRegionAvail().X - boardWidth) / 2);
            openCell = DrawBoardCells(room, layout, host, cellSize, boardLeft, cells, figurines);
        }
        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(2);
        if (openCell) ImGui.OpenPopup("Session cell");
        ImGui.Separator();
        if (host && boardMode == 1) DrawBrush(room);
        else
        {
            DrawTerrainLegend(room);
        }
        if (boardDraftRoom != room.Id || !ImGui.BeginPopupModal("Session cell", ImGuiWindowFlags.AlwaysAutoResize)) return;
        if (layout.Columns != boardDraftLayout?.Columns || layout.RowCount != boardDraftLayout?.RowCount)
        {
            Wrapped("The grid was resized. Reopen the square to edit it.");
            if (ImGui.Button("Close")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }
        ImGui.TextUnformatted($"{(char)('A' + boardIndex % layout.Columns)}{1 + boardIndex / layout.Columns}");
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
        var progress = boardSettingsSlide.Advance(.16f);
        if (progress <= 0) return;
        const float minimumRowWidth = 15;
        var fieldsOnOneRow = ImGui.GetContentRegionAvail().X >= ImGui.GetFontSize() * minimumRowWidth;
        var fieldsHeight = ImGui.GetTextLineHeightWithSpacing() + ImGui.GetFrameHeightWithSpacing()
            + ImGui.GetStyle().CellPadding.Y * 2;
        var height = fieldsHeight * (fieldsOnOneRow ? 1 : 3) + ImGui.GetFrameHeightWithSpacing();
        if (ImGui.BeginChild("SessionBoardSettingsSlide", new(0, Math.Max(1, height * progress)), false, UiPanels.NoScroll))
        {
            var saved = room.Layout;
            if (layoutDraftRoom != room.Id || layoutSaved != saved)
            {
                layoutDraftRoom = room.Id;
                layoutSaved = layoutDraft = saved;
            }
            var columns = layoutDraft!.Columns;
            var rows = layoutDraft.RowCount;
            var size = layoutDraft.CellSize;
            ImGui.BeginDisabled(!CanEditBoard || !boardSettingsSlide.Open);
            if (BeginFormColumns("SessionBoardFields", minimumRowWidth, 1, 1, 1.45f))
            {
                ImGui.TableNextColumn();
                FieldLabel("Columns");
                ImGui.InputInt("##BoardColumns", ref columns, 0);
                ImGui.TableNextColumn();
                FieldLabel("Rows");
                ImGui.InputInt("##BoardRows", ref rows, 0);
                ImGui.TableNextColumn();
                FieldLabel("Cell size");
                ImGui.SliderInt("##BoardCellSize", ref size, PlaySessionEdit.MinimumCellSize, PlaySessionEdit.MaximumCellSize, "%d px");
                ImGui.EndTable();
            }
            layoutDraft = new(columns, size, rows);
            var valid = columns is >= PlaySessionEdit.MinimumGridSize and <= PlaySessionEdit.MaximumGridSize
                && rows is >= PlaySessionEdit.MinimumGridSize and <= PlaySessionEdit.MaximumGridSize;
            ImGui.BeginDisabled(!valid || layoutDraft == saved);
            if (ActionButton("Apply board settings"))
                ChangePlaySession(new("layout", room.Id, BoardVersion: room.BoardVersion, Layout: layoutDraft), "Resize session board");
            ImGui.EndDisabled();
            if (!valid && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip($"Use {PlaySessionEdit.MinimumGridSize}–{PlaySessionEdit.MaximumGridSize} rows and columns.");
            ImGui.EndDisabled();
        }
        ImGui.EndChild();
    }

    private bool DrawBoardCells(PlaySessionView room, PlaySessionBoardLayout layout, bool host, float cellSize, float boardLeft,
        Dictionary<int, PlaySessionCell> cells, Dictionary<int, PlaySessionFigurine> figurines)
    {
        var openCell = false;
        var caster = CasterIndex(room);
        var area = AreaSkill(room);
        for (var index = 0; index < layout.CellCount; index++)
        {
            if (index % layout.Columns == 0) ImGui.SetCursorPosX(boardLeft);
            else ImGui.SameLine();
            ImGui.PushID(index);
            cells.TryGetValue(index, out var cell);
            figurines.TryGetValue(index, out var figure);
            var painting = host && boardMode == 1;
            var tile = painting ? stroke.GetValueOrDefault(index, cell?.Color ?? 0) : cell?.Color ?? 0;
            var color = TileColor(room, tile);
            if (area != null && areaCenter is { } center && (area.Pattern != null
                ? AttackPattern.Covers(area.Pattern, SessionGrid.Origin(area, caster, center), index, layout.Columns, AttackPattern.Facing(caster, center, layout.Columns), area.PatternSize)
                : SessionGrid.Distance(center, index, layout.Columns) <= area.Radius))
                color = index == center ? new Vector4(.85f, .6f, .2f, 1) : new Vector4(.18f, .54f, .65f, 1);
            var label = figure == null ? CellLabel(cell?.Text, cellSize) : "";
            var selected = UiPanels.TintedButton(label + "###BoardCell", new Vector2(cellSize), color);
            if (figure == null && tile > 0 && label.Length == 0 && room.Palette?.ElementAtOrDefault(tile) is { } terrain)
                TerrainAppearance.DrawTileIcon(terrain.Icon);
            if (painting)
            {
                if (CanEditBoard && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) &&
                    ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    if (stroke.Count == 0) strokeVersion = room.BoardVersion;
                    stroke[index] = brush;
                }
                selected = false;
            }
            if (host && !painting && cell != null && room.Palette?.ElementAtOrDefault(tile) is { Mode: "trap" } trap)
            {
                if (!(cell.Revealed ?? !trap.Hidden))
                    ImGui.GetWindowDrawList().AddCircleFilled(ImGui.GetItemRectMin() + new Vector2(6), 4, 0xff54c4ff);
                if (selected && area == null)
                {
                    selectedTrap = (room.Id, index, tile);
                    trapTarget = figure?.Id;
                    attachTrapEffects = trap.Manual is { Length: > 0 };
                    selected = false;
                }
            }
            if (selected && area != null) { areaCenter = index; selected = false; }
            if (figure != null)
            {
                var target = FigurineTarget(figure);
                DrawFigurine(figure, cellSize, sessionTarget == target);
                if (selected) sessionTarget = sessionTarget == target ? null : target;
            }
            var edit = ImGui.IsItemClicked(ImGuiMouseButton.Right);
            if (ImGui.IsItemHovered() && (figure != null || cell?.Text.Length > 0 || cell?.Color > 0))
            {
                using (UiTooltip.Begin())
                {
                    if (figure != null)
                    {
                        var owner = room.Players.FirstOrDefault(player => player.Id == figure.OwnerId)?.Name;
                        ImGui.TextUnformatted(figure.Enemy is { } enemy ? $"{enemy.Name} · AC {enemy.ArmorClass}" : $"{figure.Label} · {owner}");
                        if (CanControlFigurine(figure, host)) ImGui.TextDisabled("Right-click to edit pawn");
                    }
                    if (host && cell != null && room.Palette?.ElementAtOrDefault(cell.Color) is { Mode: "trap" } hazard)
                            ImGui.TextUnformatted((cell.Revealed ?? !hazard.Hidden ? "Visible" : "Hidden") + " · Click for trap controls");
                        if (cell?.Color > 0) ImGui.TextUnformatted(TerrainName(room, cell.Color) + " · " + room.Palette?.ElementAtOrDefault(cell.Color)?.Description);
                    if (cell?.Text.Length > 0) ImGui.TextUnformatted(cell.Text);
                }
            }
            if (!painting && figure != null) DrawFigurineDrag(room, figure, host);
            if (!painting) AcceptBoardDrop(room, index, cell, figure, host);
            ImGui.PopID();
            if (!(edit || selected && figure == null && host) || !host && (figure == null || !CanControlFigurine(figure, host))) continue;
            boardIndex = index;
            boardDraftRoom = room.Id;
            boardDraftLayout = layout;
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
