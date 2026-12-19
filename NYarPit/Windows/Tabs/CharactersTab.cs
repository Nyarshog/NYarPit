using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Misc. > Characters (CharacterList, CharacterMenu, CharacterSwitcher).
public partial class MainWindow
{
    private static readonly string[] CharacterSortNames = ["Server", "Alphabetical (name)", "Gender", "Race", "Custom"]; // CharacterSort

    private bool DrawCharacters(CharacterListLook look)
    {
        ImGui.TextDisabled("A list of your characters in the game's System menu. Click one to log out and log in with it.");
        ImGui.TextDisabled("The game asks first whether you want to log out. After that, Escape stops it.");
        var list = plugin.CharacterList;
        var changed = Dropdown("Sort by", CharacterSortNames, () => look.Sort, v =>
        {
            if (v == CharacterSort.Custom) // starts as the list is now
                list.Keep(list.InOrder(look.Sort));
            look.Sort = v;
        }, ImGuiHelpers.GlobalScale);
        changed |= SliderInt("Text size", () => look.TextSize, v => look.TextSize = Math.Clamp(v, CharacterMenu.MinSize, CharacterMenu.MaxSize), CharacterMenu.MinSize, CharacterMenu.MaxSize, ImGuiHelpers.GlobalScale);
        Tip("Of the characters in the list. The game's own lines are 14.");
        ImGui.Spacing();

        var characters = list.InOrder(look.Sort);
        var custom = look.Sort == CharacterSort.Custom;
        for (var i = 0; i < characters.Length; i++)
        {
            using var id = ImRaii.PushId(i);
            var character = characters[i];
            if (Checkbox("##show", () => character.Show, v => character.Show = v))
                list.Save();
            if (custom)
            {
                ImGui.SameLine();
                if (MoveButton(FontAwesomeIcon.ArrowUp, i > 0))
                    list.Keep(Swapped(characters, i - 1));
                ImGui.SameLine();
                if (MoveButton(FontAwesomeIcon.ArrowDown, i < characters.Length - 1))
                    list.Keep(Swapped(characters, i));
            }
            ImGui.SameLine();
            if (RemoveButton("Remove"))
                list.Keep(characters.Where(c => c != character).ToArray());
            ImGui.SameLine();
            ImGui.TextUnformatted(CharacterList.Line(character));
            if (list.ManyAccounts)
            {
                ImGui.SameLine();
                ImGui.TextDisabled(character.Account < 0 ? "(account not known yet)" : $"(account {character.Account + 1})");
            }
        }
        ImGui.Spacing();
        ImGui.TextDisabled("Someone missing? Characters are added when you are on the character selection screen of their data center, or play them.");
        ImGui.TextDisabled("More than one service account? Its number is learned on that screen too. Until then the game asks which one, and you pick it.");
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextUnformatted("Title screen");
        changed |= Checkbox("Cards of these characters on the title screen", () => look.TitleCards, v => look.TitleCards = v);
        Tip("With the portrait of their adventurer plate. Click one to log in with it. Five at once, arrows or the mouse wheel for more.");
        using (ImRaii.Disabled(!look.TitleCards))
            changed |= SliderInt("Card size in %", () => look.CardPercent, v => look.CardPercent = Math.Clamp(v, TitleCards.MinPercent, TitleCards.MaxPercent), TitleCards.MinPercent, TitleCards.MaxPercent, ImGuiHelpers.GlobalScale);
        ImGui.Spacing();
        changed |= DrawPlate(look);
        return changed;

        // A new array each time, never changed while it is being drawn.
        static KnownCharacter[] Swapped(KnownCharacter[] from, int at)
        {
            var moved = from.ToArray();
            (moved[at], moved[at + 1]) = (moved[at + 1], moved[at]);
            return moved;
        }
    }

    private bool DrawPlate(CharacterListLook look)
    {
        var plates = plugin.PlatePictures;
        ImGui.Separator();
        ImGui.TextUnformatted("Portrait of your adventurer plate");
        ImGui.TextDisabled("For the cards on the title screen. Open your own plate and choose Update plate in its menu, or click the button.");
        var changed = Checkbox("Ask for it on characters that have none", () => look.AskForPlate, v => look.AskForPlate = v);
        Tip("In the upper middle of the screen, after logging in. Right click it: not now.");
        using (ImRaii.Disabled(!plates.CanCopy))
            if (ImGui.Button("Save my portrait"))
                plates.Copy();
        ImGui.SameLine();
        ImGui.TextDisabled(plates.Said != "" ? plates.Said : PlatePictures.OwnPlateOpen ? "Your plate is open." : "Your plate is not open.");
        if (CharacterList.Current == 0 || plates.Of(CharacterList.Current) is not { } picture)
            return changed;
        var wide = Math.Min(picture.Width, ImGui.GetContentRegionAvail().X);
        if (wide > 0f)
            ImGui.Image(picture.Handle, new Vector2(wide, wide * picture.Height / picture.Width));
        return changed;
    }
}
