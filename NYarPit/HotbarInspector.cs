using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Read-only: only looks at the game's UI, never changes it.
public unsafe class HotbarInspector
{
    private readonly Plugin plugin;
    private readonly Dictionary<string, string> snapshot = new();

    private int hotbar = 1;
    private int selectedNodeId;
    private bool captureRequested;
    private bool capturing;

    public HotbarInspector(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        ImGui.TextWrapped("Read-only. Shows the pieces inside one hotbar slot, to find which one draws the marching ants. Nothing here changes the game.");
        ImGui.Spacing();

        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt("Hotbar (1-10)", ref hotbar))
        {
            hotbar = Math.Clamp(hotbar, 1, 10);
            selectedNodeId = 0;
            snapshot.Clear();
        }

        var addon = GetAddon(HotbarGlow.AddonName(hotbar));
        if (addon == null)
        {
            ImGui.TextDisabled("This hotbar is not visible or was not found.");
            return;
        }

        ImGui.Text("Slots (click one):");
        var shown = 0;
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || (ushort)node->Type < 1000 || !node->IsVisible())
                continue;

            if (shown % 6 != 0)
                ImGui.SameLine();
            shown++;

            if (ImGui.Button($"{node->NodeId}##slot{node->NodeId}"))
            {
                selectedNodeId = (int)node->NodeId;
                snapshot.Clear();
            }
        }

        if (selectedNodeId <= 0)
        {
            ImGui.TextDisabled("Pick a slot above.");
            return;
        }

        AtkResNode* slot = null;
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node != null && node->NodeId == (uint)selectedNodeId)
            {
                slot = node;
                break;
            }
        }

        if (slot == null || (ushort)slot->Type < 1000)
        {
            ImGui.TextDisabled("Selected slot not found.");
            return;
        }

        ImGui.Separator();
        ImGui.Text($"Slot {selectedNodeId}");

        if (ImGui.Button("Take snapshot (now)"))
            captureRequested = true;
        ImGui.SameLine();
        if (ImGui.Button("Clear snapshot"))
            snapshot.Clear();
        ImGui.SameLine();
        if (ImGui.Button("Copy dump to clipboard"))
            ImGui.SetClipboardText(BuildDump(slot));

        ImGui.TextDisabled($"Snapshot holds {snapshot.Count} values. Rows that differ from it are shown in orange.");
        ImGui.Spacing();

        capturing = captureRequested;
        captureRequested = false;

        var component = ((AtkComponentNode*)slot)->Component;
        if (component == null)
        {
            ImGui.TextDisabled("This slot has no component.");
            return;
        }

        DrawNodes(&component->UldManager, "s", 0);
    }

    private void DrawNodes(AtkUldManager* uld, string path, int depth)
    {
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null)
                continue;

            var key = $"{path}/{node->NodeId}@{i}";
            var info = Describe(node);
            var changed = Track(key, info, out var old);

            var visible = node->IsVisible();
            var label = $"{node->Type} #{node->NodeId} {(visible ? "visible" : "hidden")}";
            var color = changed
                ? new Vector4(1f, 0.6f, 0.15f, 1f)
                : visible ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(0.6f, 0.6f, 0.6f, 1f);

            var isComponent = (ushort)node->Type >= 1000;
            var innerComponent = isComponent ? ((AtkComponentNode*)node)->Component : null;

            if (isComponent && innerComponent != null && depth < 3)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, color);
                var open = ImGui.TreeNodeEx($"{label}##{key}", ImGuiTreeNodeFlags.DefaultOpen);
                ImGui.PopStyleColor();

                if (open)
                {
                    ImGui.TextDisabled(info);
                    if (changed)
                        ImGui.TextColored(color, $"was: {old}");
                    DrawNodes(&innerComponent->UldManager, key, depth + 1);
                    ImGui.TreePop();
                }
            }
            else
            {
                ImGui.TextColored(color, $"{label}  {info}");
                if (changed)
                    ImGui.TextColored(color, $"    was: {old}");
                if (node->Type == NodeType.Image)
                    ImGui.TextDisabled($"    image: {TextureInfo((AtkImageNode*)node, false)} (file: in the copied dump)");
                if (node->Type == NodeType.Text)
                    ImGui.TextDisabled($"    text: \"{TextOf((AtkTextNode*)node)}\"");
            }
        }
    }

    private bool Track(string key, string info, out string? old)
    {
        old = null;

        if (capturing)
        {
            snapshot[key] = info;
            return false;
        }

        if (snapshot.TryGetValue(key, out var previous) && previous != info)
        {
            old = previous;
            return true;
        }

        return false;
    }

    private static string Describe(AtkResNode* n)
    {
        var s = $"vis={n->IsVisible()} rgba=({n->Color.R},{n->Color.G},{n->Color.B},{n->Color.A}) " +
                $"add=({n->AddRed},{n->AddGreen},{n->AddBlue}) mul=({n->MultiplyRed},{n->MultiplyGreen},{n->MultiplyBlue}) " +
                $"size={n->Width}x{n->Height}";

        if (n->Type == NodeType.Image)
            s += $" part={((AtkImageNode*)n)->PartId}";
        if (n->Type == NodeType.Text)
        {
            var t = (AtkTextNode*)n;
            s += $" textColor=({t->TextColor.R},{t->TextColor.G},{t->TextColor.B},{t->TextColor.A}) edge=({t->EdgeColor.R},{t->EdgeColor.G},{t->EdgeColor.B},{t->EdgeColor.A})";
        }

        return s;
    }

    // Read-only: the text a text piece shows (like the cost number in the bottom-left of a slot).
    private static string TextOf(AtkTextNode* text)
    {
        try
        {
            return text->NodeText.ToString();
        }
        catch (Exception ex)
        {
            return $"could not read ({ex.GetType().Name})";
        }
    }

    // Read-only: which image file this piece draws from, and where its current picture sits in that file.
    // withFile: also follow the picture to its file name. NOT safe every frame: when the game swaps an icon
    // (e.g. Blood Stalk changing form) the file can be freed while we read it, which crashed the game (2026-12-14).
    // So only the one-time dump reads files; the live view shows pictures only.
    public static string TextureInfo(AtkImageNode* image, bool withFile)
    {
        try
        {
            var list = image->PartsList;
            if (list == null)
                return "no picture list";

            if (image->PartId >= list->PartCount)
                return $"picture {image->PartId} is outside the list ({list->PartCount} pictures)";

            var part = &list->Parts[image->PartId];
            var s = $"picture {image->PartId} of {list->PartCount}, at ({part->U},{part->V}) size {part->Width}x{part->Height}";

            if (!withFile)
                return s;

            var asset = part->UldAsset;
            if (asset == null)
                return s + ", no file";

            // Only then is it a file. A picture made by a plugin (ours too) has a bare texture in the same place: reading that as
            // a file crashed the game (2026-12-17).
            if (asset->AtkTexture.TextureType != TextureType.Resource)
                return s + $", texture type {asset->AtkTexture.TextureType} (no file)";

            var resource = asset->AtkTexture.Resource;
            if (resource == null)
                return s + $", texture type {asset->AtkTexture.TextureType} (no file)";

            var handle = resource->TexFileResourceHandle;
            if (handle == null)
                return s + ", no file handle";

            return s + $", file {handle->ResourceHandle.FileName}";
        }
        catch (Exception ex)
        {
            return $"could not read ({ex.GetType().Name})";
        }
    }

    // Read-only: every picture in this piece's list as (U,V size), to see how frames are laid out.
    private static string AllParts(AtkImageNode* image)
    {
        var list = image->PartsList;
        if (list == null)
            return "none";

        var sb = new StringBuilder();
        for (var i = 0; i < list->PartCount; i++)
        {
            var p = &list->Parts[i];
            sb.Append($"[{i}] ({p->U},{p->V} {p->Width}x{p->Height}) ");
        }

        return sb.ToString();
    }

    private string BuildDump(AtkResNode* slot)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Hotbar {hotbar}, slot node {slot->NodeId}");

        var component = ((AtkComponentNode*)slot)->Component;
        if (component != null)
            DumpNodes(&component->UldManager, sb, 1);

        return sb.ToString();
    }

    private static void DumpNodes(AtkUldManager* uld, StringBuilder sb, int depth)
    {
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null)
                continue;

            sb.AppendLine($"{new string(' ', depth * 2)}{node->Type} #{node->NodeId} {Describe(node)}");

            if (node->Type == NodeType.Image)
            {
                var pad = new string(' ', depth * 2 + 4);
                sb.AppendLine($"{pad}image: {TextureInfo((AtkImageNode*)node, true)}");
                sb.AppendLine($"{pad}all pictures: {AllParts((AtkImageNode*)node)}");
            }

            if (node->Type == NodeType.Text)
                sb.AppendLine($"{new string(' ', depth * 2 + 4)}text: \"{TextOf((AtkTextNode*)node)}\"");

            if ((ushort)node->Type >= 1000 && depth < 3)
            {
                var inner = ((AtkComponentNode*)node)->Component;
                if (inner != null)
                    DumpNodes(&inner->UldManager, sb, depth + 1);
            }
        }
    }

    private static AtkUnitBase* GetAddon(string name)
    {
        var address = Plugin.GameGui.GetAddonByName(name).Address;
        if (address == nint.Zero)
            return null;

        var addon = (AtkUnitBase*)address;
        return addon->IsVisible ? addon : null;
    }
}
