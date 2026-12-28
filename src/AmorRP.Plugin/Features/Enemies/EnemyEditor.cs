using AmorRP.Contracts.Combat;
using AmorRP.Contracts.Roleplay;
using AmorRP.Core.Combat;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace AmorRP.Plugin.Features.Enemies;

internal static class EnemyEditor
{
    public static EnemyDesign? Draw(EnemyDraft state, CombatSkill[] options,
        Func<string, IEnumerable<Guid>, Guid?> pickAbility)
    {
        if (state.Current is not { } draft || state.Saved is not { } library) return null;
        EnemyDesign? request = null;
        ImGui.BeginDisabled(state.Stale);
        if (library.Entries.FirstOrDefault(x => x.Id == draft.Id) is { } entry &&
            ImGui.Button(entry.Enabled ? "Disable enemy" : "Enable enemy"))
            request = entry with { Enabled = !entry.Enabled };
        ImGui.EndDisabled();

        var card = UiPanels.BeginCard("EnemyDesign", "Enemy pawn");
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
        UiPanels.Heading("Skills & Spells");
        var ids = draft.SkillIds ?? [];
        foreach (var id in ids)
        {
            var ability = options.FirstOrDefault(s => s.Id == id);
            ImGui.PushID(id.ToString());
            if (UiListRows.RowAction(FontAwesomeIcon.Trash, "Unassign ability", false, true, null))
                ids = ids.Where(x => x != id).ToArray();
            ImGui.SameLine();
            UiPanels.Wrapped((ability?.Name ?? "Unavailable") + (ability?.Effects.Any(e => e.Kind == "weapon" &&
                !e.WeaponTypes!.Contains(types[type])) == true ? " · Requires another weapon" : ""));
            ImGui.PopID();
        }
        if (pickAbility("+ Add skill or spell", options.Where(s => !s.AlwaysActive && !ids.Contains(s.Id)).Select(s => s.Id)) is { } added)
            ids = [.. ids, added];
        UiPanels.Wrapped("One action per turn. Enemies use their own dice and spend no AP.");
        var edited = draft with { Stats = new(name.TrimStart(), hp, hp, movement, ac), Hit = hit, Damage = damage, SkillIds = ids, WeaponType = types[type] };
        if (state.Stale) UiPanels.Wrapped("Library changed. Select the enemy again.");
        ImGui.BeginDisabled(state.Stale || !hit.IsValid || !damage.IsValid || hp < 1 ||
            string.IsNullOrWhiteSpace(name));
        state.Edit(edited);
        if (ImGui.Button("Save enemy")) request = edited;
        ImGui.EndDisabled();
        UiPanels.EndCard(card);
        return request;
    }
}
