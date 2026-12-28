using AmorRP.Contracts.Inventory;
using AmorRP.Contracts.Roleplay;
using AmorRP.Plugin.Services.Ui;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using static AmorRP.Plugin.Features.Terrain.TerrainAppearance;

namespace AmorRP.Plugin.Features.Terrain;

internal enum TerrainAction { None, Save, Reload }

// Drawn inside the creator's existing ID and permission scope. The host owns the library and drag target.
internal readonly ref struct TerrainEditor(
    IReadOnlyList<StatusEffect> statusEffects,
    Func<string, Func<StatusEffect, bool>, StatusEffect?> pickEffect,
    Func<StatusEffect, bool, string> summary,
    Action<Guid?> focusName)
{
    public TerrainAction Draw(TerrainDraft draft)
    {
        ImGui.PushID(draft.Index);
        var current = draft.Current;
        var name = current.Name;
        var description = current.Description;
        var color = TileRgb(current);
        var icon = current.Icon;
        var card = UiPanels.BeginCard("EditTerrain", "Terrain details");
        if (UiPanels.BeginColumns("Appearance", 28, .55f, 2, 1.25f, .8f))
        {
            ImGui.TableNextColumn();
            UiPanels.TintedButton("###Sample", new(ImGui.GetFrameHeight() * 1.6f), new(color, 1));
            DrawTileIcon(icon);
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("Name");
            focusName(draft.SelectedId);
            ImGui.InputText("##Name", ref name, 129);
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("Icon");
            if (ImGui.BeginCombo("##Icon", icon))
            {
                foreach (var option in TerrainLibrary.Icons)
                {
                    UiIcons.Draw(TileIcon(option));
                    ImGui.SameLine();
                    if (ImGui.Selectable(option, option == icon)) icon = option;
                }
                ImGui.EndCombo();
            }
            ImGui.TableNextColumn();
            UiPanels.FieldLabel("Colour");
            ImGui.ColorEdit3("##Color", ref color, ImGuiColorEditFlags.NoInputs);
            ImGui.EndTable();
        }
        UiPanels.FieldLabel("Description");
        ImGui.InputText("##Description", ref description, 641);
        var hex = $"{(int)Math.Round(color.X * 255):X2}{(int)Math.Round(color.Y * 255):X2}{(int)Math.Round(color.Z * 255):X2}";
        UiPanels.Heading("Tile behaviour");
        var mode = current.Mode;
        foreach (var (value, title) in new[] { ("normal", "Normal"), ("automatic", "Automatic"), ("trap", "Trap") })
        {
            if (value != "normal") UiPanels.ContinueLine(ImGui.CalcTextSize(title).X + ImGui.GetFrameHeight() + 12);
            if (ImGui.RadioButton(title, mode == value)) mode = value;
        }
        var always = current.Always;
        var start = current.TurnStart;
        var manual = current.Manual;
        var hidden = current.Hidden;
        var dice = current.Damage;
        if (mode == "automatic")
        {
            always = TileEffects("Always on", "Active while standing here. Removed on leaving.", always, EffectUse.TerrainAlways);
            start = TileEffects("Trigger at turn start", "Applies once each time a player starts their turn here.", start, EffectUse.TerrainTurnStart);
        }
        else if (mode == "trap")
        {
            Wrapped("The host controls this trap. Movement never triggers it.");
            ImGui.Checkbox("Hidden when placed", ref hidden);
            var damage = dice != null;
            ImGui.Checkbox("Enable damage roll", ref damage);
            dice = damage ? DiceInput.Draw("Trap damage", dice ?? new(2, 6, 0)) : null;
            manual = TileEffects("Trap effects", "Apply with damage or separately.", manual, EffectUse.TerrainTrap);
        }
        draft.Update(new(name, icon, hex, description, mode, always, start, manual, hidden, dice));
        ImGui.BeginDisabled(!draft.CanSave);
        var save = ImGui.Button("Save terrain");
        ImGui.EndDisabled();
        ImGui.SameLine();
        var reload = ImGui.Button("Reload");
        UiPanels.EndCard(card);
        ImGui.PopID();
        return save ? TerrainAction.Save : reload ? TerrainAction.Reload : TerrainAction.None;
    }

    private StatusEffectReference[] TileEffects(string label, string help, StatusEffectReference[]? saved, EffectUse use)
    {
        var links = saved ?? [];
        ImGui.PushID(label);
        var card = UiPanels.BeginCard("TerrainTrigger", label);
        Wrapped(help);
        foreach (var link in links)
        {
            ImGui.PushID(link.Id.ToString());
            if (UiListRows.RowAction(FontAwesomeIcon.Trash, "Remove effect", false, true, null))
                links = links.Where(x => x != link).ToArray();
            ImGui.SameLine();
            var match = statusEffects.FirstOrDefault(e => e.Id == link.Id);
            Wrapped(match == null ? $"Saved effect · revision {link.Revision}" : match.Name +
                (match.Revision == link.Revision ? " · " + summary(match, use == EffectUse.TerrainAlways) : $" · revision {link.Revision}"));
            ImGui.PopID();
        }
        if (links.Length < 12 && pickEffect("+ Add effect", e => TerrainEffectPicker.CanAdd(e, use, links)) is { } added)
            links = [.. links, added.Reference()];
        UiPanels.EndCard(card);
        ImGui.PopID();
        return links;
    }

    private static void Wrapped(string text)
    {
        ImGui.PushTextWrapPos();
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }
}
