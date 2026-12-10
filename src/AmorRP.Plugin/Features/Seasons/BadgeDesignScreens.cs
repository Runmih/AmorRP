using System.Numerics;
using System.Text.Json;
using AmorRP.Contracts.Common;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Api;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly List<BadgeDraft> badgeDrafts = [];
    private BadgeDraft? savingBadgeDraft;

    private sealed class BadgeDraft
    {
        public readonly string Slot = Guid.NewGuid().ToString("N");
        public BadgeDesign? Saved, Remote;
        public string Title = "", Text = "", File = "";
        public byte[]? Image;
        public int FocusFrame = -1;
        public bool PickingImage, Retry;
        public string? Error;
        public bool Dirty => Title.Trim() != (Saved?.Title ?? "") || Text.Trim() != (Saved?.Text ?? "") || Image != null;
        public string? ValidationError => Title.Length > BadgeCreate.MaximumTitle ? "Shorten the badge title."
            : Text.Length > BadgeCreate.MaximumText ? "Shorten the badge description."
            : PlainText.Error(Title, BadgeCreate.MaximumTitle)
                ?? PlainText.Error(Text, BadgeCreate.MaximumText, multiline: true, required: false)
                ?? (Saved == null && Image == null ? "Upload an image to finish this design." : null);

        public void Load(BadgeDesign design)
        {
            Saved = design;
            Remote = null;
            Title = design.Title;
            Text = design.Text;
            File = "";
            Image = null;
            Error = null;
            Retry = false;
        }
    }

    private void DrawBadgeDesignSlots(BadgeSettings settings)
    {
        foreach (var design in badgeDesigns)
        {
            var draft = badgeDrafts.Find(slot => slot.Saved?.Id == design.Id);
            if (draft == null)
            {
                draft = new BadgeDraft();
                draft.Load(design);
                badgeDrafts.Add(draft);
            }
            else if (draft != savingBadgeDraft && design.Version > draft.Saved!.Version)
            {
                if (draft.Dirty) draft.Remote = design;
                else draft.Load(design);
            }
        }

        var free = Math.Max(0, settings.Limit - badgeDesigns.Length);
        while (badgeDrafts.Count(slot => slot.Saved == null) < free) badgeDrafts.Add(new BadgeDraft());
        var empty = badgeDrafts.Where(slot => slot.Saved == null).Take(free).ToHashSet();
        var slots = badgeDrafts.Where(slot => slot.Saved != null || empty.Contains(slot)).ToArray();
        ImGui.TextDisabled($"{badgeDesigns.Length} / {settings.Limit} lifetime designs");
        if (slots.Length == 0) return;
        if (!SeasonReadOnly) ImGui.TextDisabled("Changes save when you leave a card. New designs need a title and image.");

        var font = ImGui.GetFontSize();
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var available = ImGui.GetContentRegionAvail().X;
        var columns = Math.Clamp((int)((available + gap) / (font * 16 + gap)), 1, Math.Min(4, slots.Length));
        var width = Math.Min(font * 20, (available - gap * (columns - 1)) / columns);
        var height = ImGui.GetFrameHeightWithSpacing() * 12 + font * 2;
        for (var i = 0; i < slots.Length; i++)
        {
            if (i % columns != 0) ImGui.SameLine();
            DrawBadgeEditor(slots[i], new Vector2(width, height));
        }
    }

    private void DrawBadgeEditor(BadgeDraft draft, Vector2 size)
    {
        ImGui.PushID(draft.Slot);
        PushBadgeCardStyle(ImGui.GetFontSize() * .65f);
        if (ImGui.BeginChild("BadgeDesignCard", size, true))
        {
            DrawBadgeArtwork(draft.Saved, ImGui.GetFontSize() * 5);
            var saving = draft == savingBadgeDraft;
            ImGui.BeginDisabled(SeasonReadOnly || saving);
            ImGui.SetNextItemWidth(-1);
            var changed = ImGui.InputTextWithHint("##BadgeTitle", "Title", ref draft.Title, BadgeCreate.MaximumTitle * 4 + 1);
            FieldLabel("Description (optional)");
            changed |= ImGui.InputTextMultiline("##BadgeText", ref draft.Text, BadgeCreate.MaximumText * 4 + 1,
                new(-1, ImGui.GetTextLineHeightWithSpacing() * 3));
            if (changed && draft.Remote == null) draft.Error = null;
            ImGui.BeginDisabled(badgeDrafts.Any(slot => slot.PickingImage));
            var hasArtwork = draft.Saved != null || draft.Image != null;
            if (ImGui.Button(hasArtwork ? "Replace image…" : "Upload image…")) PickBadgeImage(draft);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Static PNG, JPG or WebP up to 256 KiB. Stored at up to 256 × 256 px.");
            if (draft.Image != null)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Undo image"))
                {
                    draft.Image = null;
                    draft.File = "";
                    draft.Error = null;
                }
            }
            ImGui.EndDisabled();
            ImGui.EndDisabled();

            if (draft.Image != null) Wrapped(draft.File);
            if (draft.Remote is { } remote)
            {
                Wrapped("This design changed elsewhere.");
                if (ImGui.SmallButton("Load latest")) draft.Load(remote);
            }
            else if (draft.Error is { } error)
            {
                Wrapped(error);
                if (!saving && !WriteBlocked && !SeasonReadOnly && draft.Dirty && draft.ValidationError == null && ImGui.SmallButton("Retry save"))
                { draft.Error = null; draft.Retry = true; }
            }
            else if (saving) ImGui.TextDisabled("Saving…");
            else if (draft.Dirty && draft.ValidationError is { } validation) Wrapped(validation);
            else if (draft.Dirty) ImGui.TextDisabled("Unsaved changes");
            else if (draft.Saved != null) ImGui.TextDisabled("Saved");
            if (ImGui.IsWindowFocused(ImGuiFocusedFlags.ChildWindows)) draft.FocusFrame = ImGui.GetFrameCount();
        }
        ImGui.EndChild();
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(2);
        ImGui.PopID();
    }

    private void PickBadgeImage(BadgeDraft draft)
    {
        draft.PickingImage = true;
        files.OpenFileDialog("Badge image", ".png,.jpg,.jpeg,.webp", (ok, path) =>
        {
            if (!ok || !badgeDrafts.Contains(draft)) { draft.PickingImage = false; return; }
            Start(async ct =>
            {
                try
                {
                    await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true);
                    if (file.Length is <= 0 or > BadgeCreate.MaximumImageBytes)
                        return () => { draft.PickingImage = false; draft.Error = "Choose an image up to 256 KiB."; };
                    var bytes = new byte[(int)file.Length];
                    await file.ReadExactlyAsync(bytes, ct);
                    return () =>
                    {
                        draft.PickingImage = false;
                        draft.Image = bytes;
                        draft.File = Path.GetFileName(path);
                        draft.Error = null;
                    };
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    return () => { draft.PickingImage = false; draft.Error = "The selected image couldn’t be read."; };
                }
            }, "Reading badge image…");
        });
    }

    public void SaveUnfocusedBadgeDesigns()
    {
        if (Busy || WriteBlocked || SeasonReadOnly || session == null || community == null || badgeSettings == null) return;
        if (savingBadgeDraft is { Error: not null }) savingBadgeDraft = null;
        var frame = ImGui.GetFrameCount();
        var free = badgeDesigns.Length < badgeSettings.Limit;
        var draft = badgeDrafts.Find(slot => (slot.Saved != null || free) && !slot.PickingImage && slot.Remote == null && slot.Error == null
            && (slot.FocusFrame != frame || slot.Retry) && slot.Dirty && slot.ValidationError == null);
        if (draft == null) return;

        savingBadgeDraft = draft;
        draft.Retry = false;
        if (draft.Saved is { } existing)
            Mutate("PUT", BadgePath + $"/designs/{existing.Id}", new BadgeEdit(draft.Title, draft.Text, existing.Version, draft.Image), activity: "Save badge design");
        else
            Mutate("POST", BadgePath + "/designs", new BadgeCreate(draft.Title, draft.Text, draft.Image!), activity: "Create badge design");
    }

    private void AcceptBadgeSave(CommandRequest request, CommandResponse response)
    {
        if (request.Operation.Kind is not (CommandKind.CreateBadge or CommandKind.EditBadge)) return;
        var draft = savingBadgeDraft;
        savingBadgeDraft = null;
        if (!request.AppliesToSeason(community?.Id) || session is not { } actor) return;
        var design = request.Operation.Kind == CommandKind.EditBadge
            ? JsonSerializer.Deserialize<CommandResult<BadgeDesign>>(response.Json, FoundationClient.Json)!.Result
            : CreatedBadge(request, response, actor.Character.Id, actor.Character.DisplayName);
        draft?.Load(design);
        badgeDesigns = [.. badgeDesigns.Where(row => row.Id != design.Id), design];
        badges = badges with { Items = badges.Items.Select(row => row.Id == design.Id ? design : row).ToArray() };
    }

    private static BadgeDesign CreatedBadge(CommandRequest request, CommandResponse response, Guid creator, string name)
    {
        var id = JsonSerializer.Deserialize<CommandResult<Guid>>(response.Json, FoundationClient.Json)!.Result;
        var body = JsonSerializer.Deserialize<BadgeCreate>(request.Json!, FoundationClient.Json)!;
        return new BadgeDesign(id, body.Title.Trim(), body.Text.Trim(), creator, name);
    }

    private void NoteBadgeSaveFailure(CommandRequest request, Exception? error)
    {
        if (request.Operation.Kind is not (CommandKind.CreateBadge or CommandKind.EditBadge) || savingBadgeDraft is not { } draft) return;
        draft.Error = error is FoundationApiException api ? api.Message : "Save outcome unknown. Check the action result in Activity Log.";
        if (error is FoundationApiException { Code: "badge_design_changed" }) badgeDesignRefresh.Invalidate();
        if (error is FoundationApiException { OutcomeUncertain: false } rejection && (int)rejection.Status is >= 400 and < 500
            && rejection.Status != System.Net.HttpStatusCode.TooManyRequests && rejection.Code != "operation_replay_expired")
            savingBadgeDraft = null;
    }
}
