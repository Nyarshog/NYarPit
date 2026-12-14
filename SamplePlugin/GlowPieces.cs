using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.UI.Nodes;

namespace SamplePlugin;

// Our own image node, plus a way to know if the game destroyed it (for example when the hotbar is rebuilt).
public class OwnPiece : ImGuiImageNode
{
    public bool Gone => IsDisposed;
}

// Shows our own image piece on every slot whose rule uses a "My image" preset and is glowing right now.
// Only ever adds, changes and removes OUR pieces. The game's own pieces are never touched.
// Everything here runs on the game's main thread (called from NativeHighlight's Framework.Update).
public unsafe class GlowPieces : IDisposable
{
    // Inside a slot: slot -> #3 -> #2 -> Res #12 (48x48), which holds the ants (#13). Our piece goes in there too.
    private const string AntsHolderPath = "3/2/12";
    private const float HolderSize = 48f;

    private class Entry
    {
        public OwnPiece Node = null!;
        public nint Holder;
        public string Source = "";
    }

    private readonly Dictionary<(int Hotbar, int Slot), Entry> pieces = new();
    private readonly HashSet<string> loggedErrors = new();

    // Called every frame with the slots (hotbar, slot node ID) that should show an image, and their preset.
    public void Update(Dictionary<(int Hotbar, int Slot), AppearancePreset> requests)
    {
        if (!Plugin.KamiReady)
            return;

        // Remove pieces that are no longer wanted.
        List<(int Hotbar, int Slot)>? stale = null;
        foreach (var key in pieces.Keys)
        {
            if (!requests.ContainsKey(key))
                (stale ??= new()).Add(key);
        }

        if (stale != null)
        {
            foreach (var key in stale)
                Remove(key);
        }

        foreach (var (key, preset) in requests)
        {
            try
            {
                var holder = FindHolder(key.Hotbar, (uint)key.Slot);
                if (holder == null)
                {
                    Remove(key);
                    continue;
                }

                var source = SourceOf(preset);

                if (pieces.TryGetValue(key, out var entry))
                {
                    // Rebuilt by the game, moved, or a different image chosen: start over with a fresh piece.
                    if (entry.Node.Gone || entry.Holder != (nint)holder || entry.Source != source)
                    {
                        Remove(key);
                        entry = null;
                    }
                }
                else
                {
                    entry = null;
                }

                entry ??= Create(key, holder, preset, source);
                if (entry != null)
                    ApplyLook(entry.Node, preset);
            }
            catch (Exception ex)
            {
                if (loggedErrors.Add($"{key}:{ex.Message}"))
                    Plugin.Log.Error(ex, $"GlowPieces: failed on hotbar {key.Hotbar} slot node {key.Slot}.");
                Remove(key);
            }
        }
    }

    public void Dispose()
    {
        foreach (var key in new List<(int Hotbar, int Slot)>(pieces.Keys))
            Remove(key);
    }

    private Entry? Create((int Hotbar, int Slot) key, AtkResNode* holder, AppearancePreset preset, string source)
    {
        var path = preset.ImagePath.Trim();
        var isFile = Path.IsPathRooted(path);

        // Not logged (it would spam while typing a path): the Presets tab shows "found / not found" instead.
        if (!ImageExists(path))
            return null;

        var node = new OwnPiece();
        try
        {
            if (isFile)
            {
                node.FitTexture = true;
                node.TexturePath = path;
            }
            else
            {
                node.TexturePath = path;
                node.TextureCoordinates = new Vector2(preset.U, preset.V);
                node.TextureSize = new Vector2(preset.TexWidth, preset.TexHeight);
            }

            ApplyLook(node, preset);
            node.AttachNode(holder);
        }
        catch
        {
            node.Dispose();
            throw;
        }

        var entry = new Entry { Node = node, Holder = (nint)holder, Source = source };
        pieces[key] = entry;
        Plugin.Log.Verbose($"GlowPieces: added on hotbar {key.Hotbar} slot node {key.Slot} ({path}).");
        return entry;
    }

    private void Remove((int Hotbar, int Slot) key)
    {
        if (!pieces.Remove(key, out var entry))
            return;

        try
        {
            // If the game already destroyed it, there is nothing left to remove.
            if (!entry.Node.Gone)
                entry.Node.Dispose();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, $"GlowPieces: removing the piece on hotbar {key.Hotbar} slot node {key.Slot} failed.");
        }
    }

    // Only ever changes OUR piece.
    private static void ApplyLook(OwnPiece node, AppearancePreset preset)
    {
        var c = preset.Color;
        node.MultiplyColor = Vector3.Zero;
        node.AddColor = new Vector3(Math.Clamp(c.X, 0f, 1f), Math.Clamp(c.Y, 0f, 1f), Math.Clamp(c.Z, 0f, 1f));
        node.Alpha = Math.Clamp(preset.Intensity, 0f, 1f);

        var size = new Vector2(Math.Clamp(preset.PieceWidth, 4, 128), Math.Clamp(preset.PieceHeight, 4, 128));
        if (node.Size != size)
            node.Size = size;

        var position = new Vector2((HolderSize - size.X) / 2f + preset.OffsetX, (HolderSize - size.Y) / 2f + preset.OffsetY);
        if (node.Position != position)
            node.Position = position;
    }

    public static bool ImageExists(string path)
    {
        path = path.Trim();
        if (path == "")
            return false;

        try
        {
            return Path.IsPathRooted(path) ? File.Exists(path) : Plugin.DataManager.FileExists(path);
        }
        catch
        {
            return false;
        }
    }

    // What the piece is made from. If this changes, the piece is rebuilt.
    private static string SourceOf(AppearancePreset p)
        => $"{p.ImagePath.Trim()}|{p.U},{p.V},{p.TexWidth},{p.TexHeight}";

    private static AtkResNode* FindHolder(int hotbar, uint slotNodeId)
    {
        var address = Plugin.GameGui.GetAddonByName(HotbarGlow.AddonName(hotbar)).Address;
        if (address == nint.Zero)
            return null;

        var addon = (AtkUnitBase*)address;
        if (!addon->IsVisible)
            return null;

        var slotComponent = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, slotNodeId));
        if (slotComponent == null)
            return null;

        return NodeLab.FindByPath(slotComponent, AntsHolderPath);
    }
}
