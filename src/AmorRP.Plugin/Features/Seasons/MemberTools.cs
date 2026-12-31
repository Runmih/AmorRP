using System.Numerics;
using AmorRP.Contracts.Auth;
using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Seasons;
using AmorRP.Core.Items;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;

namespace AmorRP.Plugin.Features.Seasons;

public sealed partial class SeasonsPanel
{
    private readonly HashSet<string> permissionDraft = [], savedPermissions = [];
    private string memberTool = "";

    private void LoadPermissions(Member member)
    {
        savedPermissions.Clear();
        savedPermissions.UnionWith(member.Capabilities);
        if (savedPermissions.Remove("season.moderate"))
            savedPermissions.UnionWith(SeasonCapabilities.FormerModeration);
        if (savedPermissions.Remove("members.gameplay.manage"))
            savedPermissions.Add("crafting.bonuses");
        permissionDraft.Clear();
        permissionDraft.UnionWith(savedPermissions);
    }

    private void DrawMemberTools(Member target)
    {
        var active = target.Status == "active";
        var more = Owner && !target.IsOwner || CanNominatePermit && active;
        var tools = new List<(string Name, Action Draw)>();
        if (CanGiveItemRewards && active) tools.Add(("Give item", () => DrawItemReward(target)));
        if (CanEdit("inventory.remove")) tools.Add(("Inventory", () => DrawMemberInventory(target)));
        if (CanEdit("crafting.bonuses") && active && (!target.IsOwner || Owner))
            tools.Add(("Crafting bonuses", () => DrawMemberCraftingLimits(target)));
        if (CanEdit("combat.health") && active) tools.Add(("Health", () => DrawCombatHealthAdmin(target)));
        if (CanCoins && active) tools.Add(("Currency", () => { EnsureMemberBalance(target); DrawMemberCurrency(target); }));
        if (more) tools.Add(("More actions", () =>
        {
            if (permitShop?.Policy.Enabled == true && CanNominatePermit && active && ActionButton("List on Slave Shop")) NominatePermit(target);
            if (Owner && !target.IsOwner) DrawMemberOwnershipTransfer(target);
        }));

        BeginContentCard("MemberActions", null);
        ImGui.TextColored(InventoryGold, target.Character.DisplayName);
        var state = directory.FirstOrDefault(row => row.Id == target.Character.Id)?.State;
        if (state != null) { ImGui.SameLine(); ImGui.TextDisabled(state); }
        ImGui.Separator();
        var first = true;
        foreach (var tool in tools)
        {
            if (!first && UiPanels.FitsOnLine(ImGui.CalcTextSize(tool.Name).X + 2 * ImGui.GetStyle().FramePadding.X))
                ImGui.SameLine();
            if (ImGui.Button(tool.Name)) { memberTool = tool.Name; ImGui.OpenPopup("###MemberTool"); }
            first = false;
        }
        var selected = tools.FirstOrDefault(tool => tool.Name == memberTool);
        var available = ImGui.GetIO().DisplaySize * .9f;
        ImGui.SetNextWindowSize(Vector2.Min(available, new Vector2(38, memberTool == "Health" || memberTool == "More actions" ? 12 : 28) * ImGui.GetFontSize()));
        if (ImGui.BeginPopupModal(memberTool + " · " + target.Character.DisplayName + "###MemberTool", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize))
        {
            ImGui.BeginChild("ToolBody", new(0, -ImGui.GetFrameHeightWithSpacing()));
            selected.Draw?.Invoke();
            ImGui.EndChild();
            if (selected.Draw == null || ImGui.Button("Close")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        EndContentCard();
        if (Owner || IsSeasonAdministrator)
            DrawCommunityPermissions(target.Character, Owner && active && !target.IsOwner ? target : null);
    }

    private void DrawCommunityPermissions(Character character, Member? target)
    {
        if (target == null) { if (IsSeasonAdministrator) DrawCreationPermission(character); return; }
        DrawPermissionConflict(target);
        var granted = 0;
        DrawSectionHeading("Permissions");
        if (BeginFormColumns("MemberAccessCards", 36, 1, 1))
        {
            Card("Sessions");
            Toggle("Manage enemies", "enemies.edit", "Create, edit, disable or delete enemy designs.");
            Toggle("Manage terrain", "terrain.edit", "Edit tiles, icons and descriptions.");
            EndContentCard();
            Card("Game master");
            Toggle("Send item rewards", ItemReward.Permission);
            Toggle("Adjust member HP", "combat.health");
            Toggle("Set crafting bonuses", "crafting.bonuses");
            EndContentCard();
            Card("Character creation tools");
            Toggle("Create & edit classes", "classes.edit");
            Toggle("Create & edit effects", "effects.edit");
            Toggle("Create & edit skills", "skills.edit");
            Toggle("Create & edit spells", "spells.edit");
            EndContentCard();
            Card("Recipe & item creation");
            Toggle("Alchemy", "items.potion.define");
            Toggle("Cooking", "items.cooking.define");
            Toggle("Blacksmithing", CraftingTypes.BlacksmithRecipePermission);
            Toggle("Tomes", "tomes.edit");
            Toggle("Other items", "other.edit", "Includes supplies and private reward items.");
            EndContentCard();
            Card("Season");
            Toggle("Edit season profile & world guide", "season.profile");
            Toggle("Manage badges", "badges.manage");
            Toggle("Publish announcements", "announcements.manage");
            if (DraftPreview) Toggle("Preview draft season", SeasonCapabilities.PreviewDraft);
            if (IsSeasonAdministrator) DrawCreationPermission(character);
            EndContentCard();
            Card("Economy");
            Toggle("Edit currency name", "currency.settings");
            Toggle("Adjust member balances", "currency.manage");
            Toggle("Remove inventory items", "inventory.remove");
            Toggle("Manage slave listings", ManagePermitListings);
            EndContentCard();
            Card("Groups");
            Toggle("Create groups", "groups.create");
            Toggle("Manage groups", "groups.manage");
            EndContentCard();
            ImGui.EndTable();
        }
        ImGui.TextDisabled($"{granted} granted");
        var changes = permissionDraft.Except(savedPermissions).Count() + savedPermissions.Except(permissionDraft).Count();
        if (changes > 0) ImGui.TextDisabled($"{changes} unsaved change(s)");
        ImGui.BeginDisabled(changes == 0);
        if (ImGui.Button("Discard changes")) LoadPermissions(target);
        ImGui.SameLine();
        ImGui.BeginDisabled(memberDraftEtag != target.Etag);
        if (ActionButton("Save permissions")) SaveMemberPermissions(target, new(permissionDraft.Order().ToArray()));
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        DrawAuthorizationFeedback(target);

        void Card(string title)
        {
            ImGui.TableNextColumn();
            BeginContentCard("Permissions" + title, title);
        }
        void Toggle(string label, string action, string? note = null)
        {
            var enabled = permissionDraft.Contains(action);
            if (ImGui.Checkbox(label, ref enabled))
            {
                if (enabled) permissionDraft.Add(action);
                else permissionDraft.Remove(action);
            }
            if (enabled) granted++;
            if (note != null) Wrapped(note);
        }
    }
}
