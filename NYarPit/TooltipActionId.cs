using System;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Hotbars > Misc. "Show action ID in tooltips": adds " [ID:24'393]" (color 86/236/236) after the action's name in the game's action
// tooltip (addon "ActionDetail", name = Text #5, seen with the read-only TooltipInspector, 2026-12-14).
//
// What it writes: the TEXT of that one text piece (name + tag). The game writes the name again every time a
// tooltip opens, so nothing stays changed. Safety:
// - only when the hovered action is a normal action and its name (from the game data) is exactly the text shown,
//   so the tag can never land on the wrong tooltip or be added twice;
// - done in the tooltip's PreDraw (right before it is drawn);
// - switching the option off, or unloading, takes the tag off a tooltip that is open right then.
public unsafe class TooltipActionId : IDisposable
{
    private const string AddonName = "ActionDetail";
    private const uint NameNodeId = 5;

    private readonly Plugin plugin;
    private bool loggedError;

    public TooltipActionId(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, AddonName, OnPreDraw);
    }

    // Owner's format: [ID:24'393] in color 86/236/236, after a space.
    private static readonly System.Globalization.NumberFormatInfo Thousands =
        new() { NumberGroupSeparator = "'", NumberDecimalDigits = 0 };

    private static string TagText(uint id) => $"[ID:{id.ToString("N0", Thousands)}]";

    // The name we last tagged, so the tag can be taken off exactly.
    private string taggedName = "";

    private void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("TooltipActionId.OnPreDraw");
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon == null)
                return;

            var node = NodeLab.FindNode(&addon->UldManager, NameNodeId);
            if (node == null || node->Type != NodeType.Text)
                return;
            var text = (AtkTextNode*)node;

            var hovered = Plugin.GameGui.HoveredAction;
            var shown = text->NodeText.ToString();

            if (!plugin.Configuration.ShowActionIdInTooltip || !plugin.Configuration.HotbarsEnabled)
            {
                RemoveTag(text, shown);
                return;
            }

            if (hovered.DetailKind.ToString() != "Action" || hovered.ActionId is 0 or PitAction.Id)
                return;

            var tagText = TagText(hovered.ActionId);
            if (shown.Contains(tagText))
                return; // already there

            // Only on the right tooltip: the name shown must be exactly this action's name (no tag yet).
            var name = RuleEngine.ActionNameOf(hovered.ActionId);
            // An action that another plugin made (Wrath Combo) is not in the game's data: its name is what the tooltip says.
            if (name == "" && !shown.Contains("[ID:"))
                name = shown;
            if (name == "" || shown != name)
                return;

            var built = new Lumina.Text.SeStringBuilder()
                .Append(name)
                .Append(" ")
                .PushColorRgba(86, 236, 236, 255)
                .Append(tagText)
                .PopColor()
                .ToReadOnlySeString();

            text->SetText(built.Data.Span);
            taggedName = name;
        }
        catch (Exception ex)
        {
            if (!loggedError)
            {
                loggedError = true;
                Plugin.Log.Error(ex, "TooltipActionId failed.");
            }
        }
    }

    // Puts the plain name back, if the shown text is a name we tagged.
    private void RemoveTag(AtkTextNode* text, string shown)
    {
        if (taggedName != "" && shown != taggedName && shown.StartsWith(taggedName, StringComparison.Ordinal) && shown.Contains("[ID:"))
            text->SetText(taggedName);
    }

    // Called on the main thread by Plugin.Dispose.
    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(OnPreDraw);
        try
        {
            var address = Plugin.GameGui.GetAddonByName(AddonName).Address;
            if (address == nint.Zero)
                return;

            var addon = (AtkUnitBase*)address;
            var node = NodeLab.FindNode(&addon->UldManager, NameNodeId);
            if (node != null && node->Type == NodeType.Text)
                RemoveTag((AtkTextNode*)node, ((AtkTextNode*)node)->NodeText.ToString());
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "TooltipActionId: could not clean up the open tooltip.");
        }
    }
}
