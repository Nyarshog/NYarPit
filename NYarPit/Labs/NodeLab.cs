using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// Lab: force-show and tint the spare image pieces inside one hotbar slot, to see what they look like.
// Session only (never saved). Every change is restored on untick, slot change, "Restore all" and Dispose.
public unsafe class NodeLab : IDisposable
{
    // The marching ants (slot -> #3 -> #2 -> #13) belong to presets, so the lab leaves them alone.
    private const string AntsPath = "3/2/13";
    private const int MaxDepth = 4;

    private class Choice
    {
        public bool Show;
        public bool Tint;
        public Vector3 Color = new(1f, 0.85f, 0.1f);
        public float Strength = 1f;

        public bool Active => Show || Tint;
    }

    private struct Saved
    {
        public bool Visible;
        public byte Alpha, MulR, MulG, MulB;
        public short AddR, AddG, AddB;
    }

    private struct Found
    {
        public string Path;
        public nint Node;
        public bool AncestorHidden;
    }

    private readonly Plugin plugin;
    private readonly Dictionary<string, Choice> choices = new();
    // The game's own values, saved just before drawing and put back right after. Empty between frames.
    private readonly Dictionary<string, Saved> saved = new();

    private int hotbar = 1;
    private int slot = 1;

    // The slot whose pieces are currently changed (what "saved" belongs to).
    private int appliedHotbar;
    private uint appliedSlotNode;

    public NodeLab(Plugin plugin)
    {
        this.plugin = plugin;
        for (var i = 1; i <= 10; i++)
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, HotbarGlow.AddonName(i), OnPreDraw);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostDraw, HotbarGlow.AddonName(i), OnPostDraw);
        }
    }

    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(OnPreDraw);
        Plugin.AddonLifecycle.UnregisterListener(OnPostDraw);
        RestoreAll();
    }

    // ---------- Game side ----------
    // Changes are made just BEFORE the hotbar draws and undone right AFTER it draws,
    // so the game's own values are back in place for the rest of the frame and never go stale.

    private void OnPostDraw(AddonEvent type, AddonArgs args)
    {
        if (saved.Count > 0 && args.AddonName == HotbarGlow.AddonName(appliedHotbar))
            RestoreAll();
    }

    private void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        try
        {
            if (args.AddonName != HotbarGlow.AddonName(hotbar))
                return;

            // Safety: if last frame's undo did not run, do it now before changing anything.
            if (saved.Count > 0)
                RestoreAll();

            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon == null)
                return;

            var slotNode = CurrentSlotNodeId();
            if (slotNode == 0)
                return;

            var slotComponent = ComponentOf(FindNode(&addon->UldManager, slotNode));
            if (slotComponent == null)
                return;

            foreach (var (path, choice) in choices)
            {
                if (!choice.Active)
                    continue;

                var node = FindByPath(slotComponent, path);
                if (node == null)
                    continue;

                // Remember the game's values from THIS frame, so the undo after drawing is always current.
                {
                    saved[path] = new Saved
                    {
                        Visible = node->IsVisible(),
                        Alpha = node->Color.A,
                        MulR = node->MultiplyRed,
                        MulG = node->MultiplyGreen,
                        MulB = node->MultiplyBlue,
                        AddR = node->AddRed,
                        AddG = node->AddGreen,
                        AddB = node->AddBlue,
                    };
                    appliedHotbar = hotbar;
                    appliedSlotNode = slotNode;
                }

                if (choice.Show && !node->IsVisible())
                    node->ToggleVisibility(true);

                if (choice.Tint)
                {
                    node->MultiplyRed = 0;
                    node->MultiplyGreen = 0;
                    node->MultiplyBlue = 0;
                    node->AddRed = ToByte(choice.Color.X);
                    node->AddGreen = ToByte(choice.Color.Y);
                    node->AddBlue = ToByte(choice.Color.Z);
                }

                node->Color.A = (byte)ToByte(choice.Strength);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "NodeLab failed while applying.");
        }
    }

    // Puts every changed piece back. Safe to call at any time.
    public void RestoreAll()
    {
        try
        {
            if (saved.Count > 0 && appliedHotbar > 0)
            {
                var address = Plugin.GameGui.GetAddonByName(HotbarGlow.AddonName(appliedHotbar)).Address;
                if (address != nint.Zero)
                {
                    var addon = (AtkUnitBase*)address;
                    var slotComponent = ComponentOf(FindNode(&addon->UldManager, appliedSlotNode));
                    if (slotComponent != null)
                    {
                        foreach (var path in new List<string>(saved.Keys))
                            RestoreOne(slotComponent, path);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "NodeLab failed while restoring.");
        }

        if (saved.Count > 0)
            Plugin.Log.Warning($"NodeLab: {saved.Count} piece(s) could not be restored (hotbar not found).");

        saved.Clear();
        appliedHotbar = 0;
        appliedSlotNode = 0;
    }

    private void RestoreOne(AtkComponentBase* slotComponent, string path)
    {
        if (!saved.TryGetValue(path, out var s))
            return;

        var node = FindByPath(slotComponent, path);
        if (node != null)
        {
            if (node->IsVisible() != s.Visible)
                node->ToggleVisibility(s.Visible);
            node->Color.A = s.Alpha;
            node->MultiplyRed = s.MulR;
            node->MultiplyGreen = s.MulG;
            node->MultiplyBlue = s.MulB;
            node->AddRed = s.AddR;
            node->AddGreen = s.AddG;
            node->AddBlue = s.AddB;
        }

        saved.Remove(path);
    }

    // ---------- Window side ----------

    public void Draw()
    {
        ImGui.TextWrapped("Lab: shows the hidden image pieces inside one hotbar slot so you can see what they look like. " +
                          "Nothing here is saved. Everything goes back to normal when you untick, change slot, press Restore all, or unload the plugin.");
        ImGui.Spacing();

        var newHotbar = hotbar;
        var newSlot = slot;
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        ImGui.InputInt("Hotbar (1-10)##lab", ref newHotbar);
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        ImGui.InputInt("Slot (1-12)##lab", ref newSlot);
        newHotbar = Math.Clamp(newHotbar, 1, 10);
        newSlot = Math.Clamp(newSlot, 1, 12);

        if (newHotbar != hotbar || newSlot != slot)
        {
            RestoreAll();
            choices.Clear();
            hotbar = newHotbar;
            slot = newSlot;
        }

        if (ImGui.Button("Restore all"))
        {
            RestoreAll();
            choices.Clear();
        }

        ImGui.SameLine();
        ImGui.TextDisabled($"{CountActive()} piece(s) being changed (only while drawing; the values listed below are the game's own)");

        var address = Plugin.GameGui.GetAddonByName(HotbarGlow.AddonName(hotbar)).Address;
        if (address == nint.Zero || !((AtkUnitBase*)address)->IsVisible)
        {
            ImGui.TextDisabled("This hotbar is not visible or was not found.");
            return;
        }

        var addon = (AtkUnitBase*)address;
        var slotNode = CurrentSlotNodeId();
        var slotComponent = slotNode == 0 ? null : ComponentOf(FindNode(&addon->UldManager, slotNode));
        if (slotComponent == null)
        {
            ImGui.TextDisabled("Slot not found on this hotbar.");
            return;
        }

        DrawRepair(slotComponent, slotNode);

        ImGui.Text($"Slot {slot} = node {slotNode}. Image pieces inside it (ants #13 left out):");
        ImGui.Separator();

        var found = new List<Found>();
        Collect(slotComponent, "", false, 0, found);

        if (found.Count == 0)
            ImGui.TextDisabled("No image pieces found.");

        foreach (var f in found)
            DrawPiece(f);
    }

    private void DrawPiece(Found f)
    {
        var node = (AtkResNode*)f.Node;
        var image = (AtkImageNode*)node;
        var isChanged = choices.TryGetValue(f.Path, out var existing) && existing.Active;

        using var id = ImRaii.PushId(f.Path);

        if (!choices.TryGetValue(f.Path, out var choice))
        {
            choice = new Choice();
            choices[f.Path] = choice;
        }

        var title = $"#{f.Path.Replace("/", " > #")}   {(node->IsVisible() ? "visible" : "hidden")}   " +
                    $"part={image->PartId}  {node->Width}x{node->Height}  alpha={node->Color.A}";
        var color = isChanged ? new Vector4(1f, 0.6f, 0.15f, 1f)
                  : node->IsVisible() ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(0.6f, 0.6f, 0.6f, 1f);
        ImGui.TextColored(color, title);


        if (f.AncestorHidden)
            ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), "    Inside a hidden piece: may stay invisible even when forced.");

        ImGui.Indent();

        // Force show is switched off: hiding/showing pieces left slots broken (notes/glow-and-lab.md).
        choice.Show = false;
        ImGui.Checkbox("Tint", ref choice.Tint);

        if (choice.Tint)
        {
            ImGui.SameLine();
            ImGui.ColorEdit3("Color", ref choice.Color, ImGuiColorEditFlags.NoInputs);
        }

        if (choice.Active)
        {
            ImGui.SetNextItemWidth(180 * ImGuiHelpers.GlobalScale);
            ImGui.SliderFloat("Strength (alpha)", ref choice.Strength, 0f, 1f, "%.2f");
        }

        ImGui.Unindent();
        ImGui.Separator();
    }

    // ---------- Helpers ----------

    // Pieces that are always "visible" on a healthy slot. NOT #17: the game itself hides it when off cooldown.
    private static readonly string[] RepairPaths = { "3/2/19", "3/2/11" };

    private string repairMessage = "";

    // One-time fix: switches #19 and #11 back on for this slot. Changes nothing else, does not repeat.
    private void DrawRepair(AtkComponentBase* slotComponent, uint slotNode)
    {
        var hidden = new List<string>();
        foreach (var path in RepairPaths)
        {
            var node = FindByPath(slotComponent, path);
            if (node != null && !node->IsVisible())
                hidden.Add("#" + path.Substring(path.LastIndexOf('/') + 1));
        }

        if (hidden.Count == 0)
            ImGui.TextColored(new Vector4(0.4f, 1f, 0.4f, 1f), "Slot looks healthy: #19 and #11 are switched on.");
        else
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f), $"Slot looks broken: {string.Join(", ", hidden)} switched off.");

        if (ImGui.Button("Repair slot (switch #19, #11 back on)"))
        {
            var fixedPieces = new List<string>();
            try
            {
                foreach (var path in RepairPaths)
                {
                    var node = FindByPath(slotComponent, path);
                    if (node != null && !node->IsVisible())
                    {
                        node->ToggleVisibility(true);
                        fixedPieces.Add("#" + path.Substring(path.LastIndexOf('/') + 1));
                    }
                }

                repairMessage = fixedPieces.Count == 0
                    ? "Nothing to repair."
                    : $"Switched back on: {string.Join(", ", fixedPieces)}.";
                Plugin.Log.Information($"NodeLab repair: hotbar {hotbar} slot {slot} (node {slotNode}): {repairMessage}");
            }
            catch (Exception ex)
            {
                repairMessage = "Repair failed, see /xllog.";
                Plugin.Log.Error(ex, "NodeLab repair failed.");
            }
        }

        if (repairMessage != "")
        {
            ImGui.SameLine();
            ImGui.TextDisabled(repairMessage);
        }

        ImGui.Separator();
    }

    private int CountActive()
    {
        var n = 0;
        foreach (var c in choices.Values)
        {
            if (c.Active)
                n++;
        }
        return n;
    }

    private uint CurrentSlotNodeId()
    {
        var ids = plugin.SlotLocator.SlotNodeIds(hotbar);
        return slot - 1 < ids.Count ? ids[slot - 1] : 0;
    }

    // Walks every piece inside the slot and keeps the image pieces.
    private static void Collect(AtkComponentBase* component, string prefix, bool ancestorHidden, int depth, List<Found> found)
    {
        var uld = &component->UldManager;
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null)
                continue;

            var path = prefix == "" ? $"{node->NodeId}" : $"{prefix}/{node->NodeId}";

            if (node->Type == NodeType.Image && path != AntsPath)
                found.Add(new Found { Path = path, Node = (nint)node, AncestorHidden = ancestorHidden });

            var inner = ComponentOf(node);
            if (inner != null && depth < MaxDepth)
                Collect(inner, path, ancestorHidden || !node->IsVisible(), depth + 1, found);
        }
    }

    internal static AtkResNode* FindByPath(AtkComponentBase* slotComponent, string path)
    {
        var parts = path.Split('/');
        var component = slotComponent;
        AtkResNode* node = null;

        for (var i = 0; i < parts.Length; i++)
        {
            if (component == null || !uint.TryParse(parts[i], out var nodeId))
                return null;

            node = FindNode(&component->UldManager, nodeId);
            if (node == null)
                return null;

            if (i < parts.Length - 1)
                component = ComponentOf(node);
        }

        return node;
    }

    private static short ToByte(float v) => (short)Math.Round(Math.Clamp(v, 0f, 1f) * 255f);

    internal static AtkComponentBase* ComponentOf(AtkResNode* node)
    {
        if (node == null || (ushort)node->Type < 1000)
            return null;
        return ((AtkComponentNode*)node)->Component;
    }

    internal static AtkResNode* FindNode(AtkUldManager* uld, uint id)
    {
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node != null && node->NodeId == id)
                return node;
        }

        return null;
    }
}
