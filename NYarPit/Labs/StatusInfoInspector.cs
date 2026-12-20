using System;
using System.Text;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// READ-ONLY (Inspector tab): the game's status info (your own buffs and debuffs). Made for a reskin that was removed again (notes/auras-trackers.md).
// Known from the game's layout files (StatusCustom.uld): each status is a component with #3 = icon 24x32, #2 = time text,
// #4 = "release" mark. NOT known: which status each one shows, and the order. So this dump puts side by side:
// the pieces on screen, the game's own list of displayed statuses (HudStatus), and your character's real statuses.
// Only on a button press, and it never follows image/texture pointers (that crashed the hotbar Inspector, 2026-12-14).
public unsafe class StatusInfoInspector
{
    public static readonly string[] AddonNames = ["_Status", "_StatusCustom0", "_StatusCustom1", "_StatusCustom2", "_StatusCustom3", "_TargetInfo", "_TargetInfoBuffDebuff"];

    // Where AtkComponentIconText starts after the shared part, and its size (both from ClientStructs).
    private const int SharedSize = 0xC0;

    private string lastDump = "";

    public void Draw()
    {
        ImGui.TextWrapped("Have a few buffs and debuffs on you (food, Sprint, a job buff), then press the button and paste the result in the chat.");
        if (ImGui.Button("Copy status info dump"))
        {
            try
            {
                lastDump = Dump();
            }
            catch (Exception ex)
            {
                lastDump = "Failed: " + ex.Message;
                Plugin.Log.Error(ex, "StatusInfoInspector: dump failed.");
            }
            ImGui.SetClipboardText(lastDump);
        }

        if (lastDump != "")
        {
            ImGui.SameLine();
            ImGui.TextDisabled("Copied.");
            ImGui.TextUnformatted(lastDump);
        }
    }

    // The game's layer of a window, counted like KamiToolKit does (the game counts from 0). 0 = not found.
    public static int LayerOf(string addonName)
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(addonName).Address;
        return addon == null ? 0 : (int)addon->DepthLayer + 1;
    }

    private static string Dump()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Status info dump ===");

        var me = Plugin.ObjectTable.LocalPlayer;
        if (me != null)
        {
            sb.AppendLine("-- my statuses");
            var index = 0;
            foreach (var status in me.StatusList)
            {
                if (status.StatusId != 0 && status.GameData.ValueNullable is { } data)
                    sb.AppendLine($"[{index}] {status.StatusId} \"{data.Name.ExtractText()}\" icon={data.Icon} cat={data.StatusCategory} stacks={data.MaxStacks} param={status.Param} left={status.RemainingTime:0.0} mine={status.SourceId == me.EntityId} dispel={data.CanDispel} canOff={data.CanStatusOff} permanent={data.IsPermanent}");
                index++;
            }
        }

        sb.AppendLine("-- game's displayed list (HudStatus)");
        var agent = AgentHUD.Instance();
        if (agent == null || agent->Status == null)
        {
            sb.AppendLine("not found");
        }
        else
        {
            var shown = agent->Status->DisplayedStatus;
            var ids = agent->Status->StatusIds;
            for (var i = 0; i < shown.Length; i++)
            {
                if (shown[i].IconId != 0 || ids[i] != 0)
                    sb.AppendLine($"[{i}] id={ids[i]} icon={shown[i].IconId} left={shown[i].RemainingTime}");
            }
            var windows = agent->Status->StatusCustomAddonIds;
            for (var i = 0; i < windows.Length; i++)
                sb.AppendLine($"window {i}: id={windows[i]}");
        }

        foreach (var name in AddonNames)
            DumpAddon(sb, name);
        return sb.ToString();
    }

    private static void DumpAddon(StringBuilder sb, string name)
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
        if (addon == null)
        {
            sb.AppendLine($"-- {name}: does not exist");
            return;
        }

        sb.AppendLine($"-- {name}: id={addon->Id} visible={addon->IsVisible} layer={LayerOf(name)} pos=({addon->X},{addon->Y}) scale={addon->Scale:0.##} pieces={addon->UldManager.NodeListCount}");
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            var component = NodeLab.ComponentOf(node);
            // Only the statuses shown now, and what is not a status.
            if (node == null || (component != null && !node->IsVisible()))
                continue;

            sb.Append($"  #{node->NodeId} {node->Type} vis={node->IsVisible()} pos=({node->X:0.#},{node->Y:0.#}) size={node->Width}x{node->Height} alpha={node->Color.A}");
            if (component == null)
            {
                sb.AppendLine();
                continue;
            }

            var kind = component->GetComponentType();
            sb.Append($" {kind}");
            var icon = NodeLab.FindNode(&component->UldManager, 3);
            var text = NodeLab.FindNode(&component->UldManager, 2);
            var mark = NodeLab.FindNode(&component->UldManager, 4);
            if (icon != null)
                sb.Append($" icon(vis={icon->IsVisible()} alpha={icon->Color.A}/{icon->Alpha_2} {icon->Width}x{icon->Height} mul={icon->MultiplyRed})");
            if (text != null && text->Type == NodeType.Text)
                sb.Append($" time(\"{((AtkTextNode*)text)->NodeText}\" vis={text->IsVisible()} alpha={text->Color.A}/{text->Alpha_2} color={((AtkTextNode*)text)->TextColor.RGBA:X8})");
            if (mark != null)
                sb.Append($" mark(vis={mark->IsVisible()} alpha={mark->Color.A})");
            sb.AppendLine();

            // The component's own values: one of them should be the icon number.
            if (kind == ComponentType.IconText)
            {
                sb.Append("      values:");
                for (var at = SharedSize; at + 4 <= sizeof(AtkComponentIconText); at += 4)
                    sb.Append($" {at:X}={*(uint*)((byte*)component + at)}");
                sb.AppendLine();
            }
        }
    }
}
