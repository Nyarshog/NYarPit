using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Dalamud.Interface.Textures;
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
    // The icon's middle is 1 above the holder's middle (HotbarBars.IconMiddle).
    private const float IconNudge = -1f;

    private class Entry
    {
        public OwnPiece Node = null!;
        public nint Holder;
        public long Stamp;
        public string Source = "";
        public AntSheet.Sheet? Sheet; // only for built-in ants

        // A changed setting (path, thickness...) only rebuilds the piece once it has stopped changing for a moment.
        public string PendingSource = "";
        public DateTime PendingSince;
    }

    private static readonly TimeSpan RebuildDelay = TimeSpan.FromSeconds(0.3);

    private readonly Dictionary<(int Hotbar, int Slot), Entry> pieces = new();
    private readonly HashSet<string> loggedErrors = new();
    private long stamps;

    // Counts up with each new piece; 0 = no glow there. HotbarBars uses it to stay in front of a glow added later.
    public long StampOf(int hotbar, uint slotNodeId) => pieces.TryGetValue((hotbar, (int)slotNodeId), out var entry) ? entry.Stamp : 0;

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
                    // Rebuilt by the game or moved: start over right away with a fresh piece.
                    if (entry.Node.Gone || entry.Holder != (nint)holder)
                    {
                        Remove(key);
                        entry = null;
                    }
                    // A different image or ants shape: rebuild once the setting has stopped changing.
                    else if (entry.Source != source)
                    {
                        if (entry.PendingSource != source)
                        {
                            entry.PendingSource = source;
                            entry.PendingSince = DateTime.UtcNow;
                        }
                        else if (DateTime.UtcNow - entry.PendingSince >= RebuildDelay)
                        {
                            Remove(key);
                            entry = null;
                        }
                    }
                }
                else
                {
                    entry = null;
                }

                entry ??= Create(key, holder, preset, source);
                if (entry != null)
                    ApplyLook(entry.Node, entry.Sheet, preset, new Vector2(HolderSize / 2f, HolderSize / 2f + IconNudge), 1f);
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
        if (MakeNode(preset) is not { } made)
            return null;
        try
        {
            var entry = new Entry { Node = made.Node, Holder = (nint)holder, Source = source, Sheet = made.Sheet, Stamp = ++stamps };
            ApplyLook(made.Node, made.Sheet, preset, new Vector2(HolderSize / 2f, HolderSize / 2f + IconNudge), 1f);
            made.Node.AttachNode(holder);

            pieces[key] = entry;
            Plugin.Log.Verbose($"GlowPieces: added on hotbar {key.Hotbar} slot node {key.Slot} ({source}).");
            return entry;
        }
        catch
        {
            made.Node.Dispose();
            throw;
        }
    }

    // A new piece with the preset's image, not attached yet. Null: no such image. Also used by Trackers.
    public static (OwnPiece Node, AntSheet.Sheet? Sheet)? MakeNode(AppearancePreset preset)
    {
        var path = preset.ImagePath.Trim();
        // Not logged (it would spam while typing a path): the Presets tab shows "found / not found" instead.
        if (preset.ImageMode != GlowImageMode.BuiltInAnts && !ImageExists(path))
            return null;

        var node = new OwnPiece();
        try
        {
            if (preset.ImageMode == GlowImageMode.BuiltInAnts)
            {
                // Draw the frame sheet (cached) and hand it to our node as a texture.
                var sheet = AntSheet.Get(AntSheet.KeyOf(preset));
                var texture = Plugin.TextureProvider.CreateFromRaw(
                    RawImageSpecification.Rgba32(sheet.SheetWidth, sheet.SheetHeight), sheet.Pixels, "N'yar'pit ants");

                // Stretch ONE frame (the part) to the piece size. "FitTexture" would squeeze the whole sheet in.
                node.WrapMode = KamiToolKit.Core.Enums.WrapMode.Stretch;
                node.LoadTexture(texture);
                node.TextureSize = new Vector2(sheet.FrameW, sheet.FrameH);
                node.TextureCoordinates = Vector2.Zero;
                return (node, sheet);
            }

            if (Path.IsPathRooted(path))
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
            return (node, null);
        }
        catch
        {
            node.Dispose();
            throw;
        }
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

    // Only ever changes OUR piece. middle: the middle of the icon. scale: 1 = a hotbar icon (40x40).
    public static void ApplyLook(OwnPiece node, AntSheet.Sheet? sheet, AppearancePreset preset, Vector2 middle, float scale)
    {
        // Built-in ants: show the frame for this moment (flicking through frames makes them march).
        if (sheet != null)
        {
            var frame = AntSheet.CurrentFrame(preset.AntSpeed, preset.AntClockwise);
            var (u, v) = AntSheet.FrameOrigin(sheet, frame);
            if ((int)node.U != u || (int)node.V != v)
                node.TextureCoordinates = new Vector2(u, v);
        }

        var c = preset.Color;
        node.MultiplyColor = Vector3.Zero;
        node.AddColor = new Vector3(Math.Clamp(c.X, 0f, 1f), Math.Clamp(c.Y, 0f, 1f), Math.Clamp(c.Z, 0f, 1f));
        node.Alpha = Math.Clamp(preset.Intensity, 0f, 1f);

        var size = new Vector2(Math.Clamp(preset.PieceWidth, 4, AntSheet.MostSize), Math.Clamp(preset.PieceHeight, 4, AntSheet.MostSize));
        if (node.Size != size)
            node.Size = size;

        if (node.Scale != new Vector2(scale))
            node.Scale = new Vector2(scale);

        var position = middle + new Vector2(preset.OffsetX - size.X / 2f, preset.OffsetY - IconNudge - size.Y / 2f) * scale;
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
    public static string SourceOf(AppearancePreset p)
        => p.ImageMode == GlowImageMode.BuiltInAnts
            ? $"ants|{AntSheet.KeyOf(p)}"
            : $"image|{p.ImagePath.Trim()}|{p.U},{p.V},{p.TexWidth},{p.TexHeight}";

    public static AtkResNode* FindHolder(int hotbar, uint slotNodeId)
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
