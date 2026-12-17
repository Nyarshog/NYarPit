using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Inspector > "Window recorder": writes every piece of some open game windows to a file, once, a few seconds after the button
// (so there is time to open a menu in that window). Only reads.
public sealed unsafe class WindowRecorder
{
    private const int WaitSeconds = 8;
    private const int DeepestLevel = 8;
    private static readonly string[] Names = ["ShopExchangeCurrency", "ShopExchangeItem", "ShopExchangeCoin", "InclusionShop", "Shop", "SelectIconString", "SelectString"];

    private long writeAt;
    private string result = "";

    private static string FilePath => Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "window-record.txt");

    public void Draw()
    {
        ImGui.TextWrapped($"For the job icons in shop menus. Open the shop, press the button, then open the menu with the job icons and leave it open until it says done ({WaitSeconds} seconds).");
        if (writeAt == 0)
        {
            if (ImGui.Button("Record shop window"))
            {
                writeAt = Environment.TickCount64 + WaitSeconds * 1000;
                result = "";
            }
        }
        else
        {
            var left = writeAt - Environment.TickCount64;
            ImGui.Text($"Open the menu now and leave it open: {Math.Max(0, left / 1000 + 1)}");
            if (left <= 0)
            {
                writeAt = 0;
                result = Write();
            }
        }
        if (result != "")
            ImGui.TextWrapped(result);
    }

    private static string Write()
    {
        try
        {
            var sb = new StringBuilder();
            var found = new List<string>();
            foreach (var name in Names)
            {
                var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
                if (addon == null || !addon->IsReady || !addon->IsVisible)
                    continue;
                found.Add(name);
                sb.AppendLine($"==== {name}");
                WriteValues(addon, sb);
                WritePieces(&addon->UldManager, sb, 1);
            }

            // In case it is another window: the names of all open ones.
            var units = &RaptureAtkUnitManager.Instance()->AllLoadedUnitsList;
            sb.Append("==== open windows:");
            for (var i = 0; i < units->Count; i++)
            {
                var unit = units->Entries[i].Value;
                if (unit != null && unit->IsVisible)
                    sb.Append(' ').Append(unit->NameString);
            }
            sb.AppendLine();

            File.WriteAllText(FilePath, sb.ToString());
            return found.Count > 0 ? $"Done, recorded: {string.Join(", ", found)}." : "Done, but none of the known shop windows was open. The names of all open windows are recorded.";
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Window recorder failed.");
            return "Failed, see /xllog.";
        }
    }

    // The numbers and texts the game gave the window.
    private static void WriteValues(AtkUnitBase* addon, StringBuilder sb)
    {
        for (var i = 0; i < addon->AtkValuesCount && addon->AtkValues != null; i++)
        {
            ref var value = ref addon->AtkValues[i];
            if (value.Type is AtkValueType.Int or AtkValueType.UInt && value.Int != 0)
                sb.AppendLine($"  value {i} = {value.Int}");
            else if (value.Type == AtkValueType.ManagedString && value.String.HasValue)
                sb.AppendLine($"  value {i} = \"{Readable(value.String.AsSpan())}\"");
            else if (value.Type is AtkValueType.String or AtkValueType.ConstString)
                sb.AppendLine($"  value {i} = a text"); // not the window's own copy, so it may be gone: not read
        }
    }

    private static void WritePieces(AtkUldManager* uld, StringBuilder sb, int depth)
    {
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null)
                continue;
            sb.Append(' ', depth * 2).Append($"#{node->NodeId} {node->Type} at {node->X},{node->Y} {node->Width}x{node->Height} {(node->IsVisible() ? "" : "HIDDEN ")}alpha={node->Color.A}");
            if (node->Type == NodeType.Image)
                sb.Append(' ').Append(HotbarInspector.TextureInfo((AtkImageNode*)node, false)); // never its file: that crashed the game
            else if (node->Type == NodeType.Text)
                sb.Append($" \"{Readable(((AtkTextNode*)node)->NodeText.AsSpan())}\"");
            sb.AppendLine();

            var inside = (ushort)node->Type >= 1000 ? ((AtkComponentNode*)node)->Component : null;
            if (inside != null && depth < DeepestLevel)
                WritePieces(&inside->UldManager, sb, depth + 1);
        }
    }

    // Icons and colors inside a text are special bytes: shown as numbers.
    private static string Readable(ReadOnlySpan<byte> text)
    {
        var sb = new StringBuilder();
        foreach (var b in text)
            sb.Append(b is >= 0x20 and < 0x7F ? ((char)b).ToString() : $"[{b:X2}]");
        return sb.ToString();
    }
}
