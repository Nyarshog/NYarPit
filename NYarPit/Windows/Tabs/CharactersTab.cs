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
        ImGui.TextDisabled(Lang.Of("These characters are in the game's System menu. Click one there to log out and log in with it."));
        ImGui.TextDisabled(Lang.Of("The game first asks if you want to log out. After that, you can stop it with Escape."));
        var list = plugin.CharacterList;
        var changed = Dropdown("Sort by", CharacterSortNames, () => look.Sort, v =>
        {
            if (v == CharacterSort.Custom) // starts as the list is now
                list.Keep(list.InOrder(look.Sort));
            look.Sort = v;
        }, ImGuiHelpers.GlobalScale);
        changed |= SliderInt("Text size", () => look.TextSize, v => look.TextSize = Math.Clamp(v, CharacterMenu.MinSize, CharacterMenu.MaxSize), CharacterMenu.MinSize, CharacterMenu.MaxSize, ImGuiHelpers.GlobalScale);
        Tip("Of your characters in the System menu. The game's own lines are 14.");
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
                ImGui.TextDisabled(character.Account < 0 ? Lang.Of("(account not known yet)") : Lang.With($"(account {character.Account + 1})"));
            }
        }
        ImGui.Spacing();
        ImGui.TextDisabled(Lang.Of("Is a character missing? Log in with it once, or open the character selection of its data center."));
        ImGui.TextDisabled(Lang.Of("Do you have more than one service account? The first time, the game asks you which one. After that it is remembered."));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextUnformatted(Lang.Of("Title screen"));
        changed |= Checkbox("Show these characters as cards on the title screen", () => look.TitleCards, v => look.TitleCards = v);
        Tip("With the portrait of their adventurer plate. Click a card to log in. With more than five characters, use the arrows or the mouse wheel.");
        using (ImRaii.Disabled(!look.TitleCards))
            changed |= SliderInt("Card size (%)", () => look.CardPercent, v => look.CardPercent = Math.Clamp(v, TitleCards.MinPercent, TitleCards.MaxPercent), TitleCards.MinPercent, TitleCards.MaxPercent, ImGuiHelpers.GlobalScale);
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
        ImGui.TextUnformatted(Lang.Of("Portrait of your adventurer plate"));
        ImGui.TextDisabled(Lang.Of("For the cards on the title screen. Open your own adventurer plate, then click the button here or choose Update plate in the plate's menu."));
        var changed = Checkbox("Remind me on characters without a portrait", () => look.AskForPlate, v => look.AskForPlate = v);
        Tip("Shows a message at the top of the screen after logging in. Right click the message to close it.");
        using (ImRaii.Disabled(!plates.CanCopy))
            if (ImGui.Button(Lang.Label("Save my portrait")))
                plates.Copy();
        ImGui.SameLine();
        ImGui.TextDisabled(plates.Said != "" ? plates.Said : PlatePictures.OwnPlateOpen ? Lang.Of("Your plate is open.") : Lang.Of("Your plate is not open."));
        if (CharacterList.Current == 0 || plates.Of(CharacterList.Current) is not { } picture)
            return changed;
        var wide = Math.Min(picture.Width, ImGui.GetContentRegionAvail().X);
        if (wide > 0f)
            ImGui.Image(picture.Handle, new Vector2(wide, wide * picture.Height / picture.Width));
        return changed;
    }
}
