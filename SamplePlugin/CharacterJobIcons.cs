using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;

namespace SamplePlugin;

// Reskin > Icons > Job 3: our icons in the class/job panel of the Character window (window "CharacterClass").
//
// The window has 34 rows, each a part of its own with the icon (28x28) and a dark square behind it. Which icon a row shows
// comes from the game's number list 65, from place 25 on: read in the window's own code (12E9EB0, 2026-12-16), so a class
// whose job you do not have yet is right too. Reading only.
// What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those two pictures, like HotbarReskin.
public sealed unsafe class CharacterJobIcons : IDisposable
{
    private const string Window = "CharacterClass";
    private const int NumberList = 65, FirstIcon = 25, Rows = 34;
    // The crafters' rows are another kind of part, with other numbers inside.
    private const int FirstCrafter = 23, LastCrafter = 30;

    private sealed class Entry
    {
        public nint Component;
        public required OwnPiece Piece;
        public JobPicture? Shown;
    }

    private readonly Plugin plugin;
    private readonly Dictionary<int, Entry> entries = [];
    private readonly HashSet<int> replaced = [];
    private readonly HashSet<nint> hidden = [];
    private bool logged;

    public CharacterJobIcons(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, Window, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Window, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Window, OnClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        replaced.Clear();
        try
        {
            HideGamePieces(Addon());
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
        RemoveAll();
    }

    private static AddonCharacterClass* Addon() => (AddonCharacterClass*)Plugin.GameGui.GetAddonByName(Window).Address;

    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        replaced.Clear();
        hidden.Clear();
        RemoveAll();
    }

    private void OnUpdate(IFramework framework)
    {
        replaced.Clear();
        var look = plugin.Configuration.ReskinIcons.Job3;
        var addon = Plugin.KamiReady && plugin.Configuration.ReskinEnabled && look.Enabled ? Addon() : null;
        if (addon == null || !addon->IsReady)
        {
            RemoveAll();
            return;
        }
        try
        {
            var stage = AtkStage.Instance();
            var numbers = stage == null ? null : stage->GetNumberArrayData((NumberArrayType)NumberList);
            if (numbers == null || numbers->IntArray == null || numbers->AtkArrayData.Size < FirstIcon + Rows)
            {
                RemoveAll();
                return;
            }
            for (var row = 0; row < Rows; row++)
            {
                if (UpdateRow(row, PartOf(addon, row), plugin.JobIcons.JobOf((uint)Math.Max(0, numbers->IntArray[FirstIcon + row])), look))
                    replaced.Add(row);
                else
                    Remove(row);
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex);
            replaced.Clear();
            RemoveAll();
        }
    }

    private static AtkComponentBase* PartOf(AddonCharacterClass* addon, int row) => addon->ClassComponents[row].Value;

    private static AtkImageNode* IconOf(AtkComponentBase* part, int row) => ImageOf(part, row is >= FirstCrafter and <= LastCrafter ? 6u : 4u);

    private static AtkImageNode* SquareOf(AtkComponentBase* part, int row) => ImageOf(part, row is >= FirstCrafter and <= LastCrafter ? 7u : 5u);

    private static AtkImageNode* ImageOf(AtkComponentBase* part, uint id)
    {
        var node = part == null ? null : NodeLab.FindNode(&part->UldManager, id);
        return node == null || node->Type != NodeType.Image ? null : (AtkImageNode*)node;
    }

    // False: the game's own stays.
    private bool UpdateRow(int row, AtkComponentBase* part, uint job, JobIconLook look)
    {
        var icon = job == 0 ? null : IconOf(part, row);
        if (icon == null || JobIcons.PixelsOf(&icon->AtkResNode, new Vector2(icon->AtkResNode.Width, icon->AtkResNode.Height)) is not { } place)
            return false;
        var wanted = new JobPicture(job, JobIconStyle.ColorSquare, place.Width, place.Height, 1, look.ColorOf(job));
        if (entries.TryGetValue(row, out var entry) && (entry.Piece.Gone || entry.Component != (nint)part))
        {
            Remove(row);
            entry = null;
        }
        if (entry == null)
        {
            if (plugin.JobIcons.Get(wanted) == null)
                return false; // still being drawn
            entries[row] = entry = new Entry { Component = (nint)part, Piece = OwnPieces.NewPiece() };
            entry.Piece.IsVisible = false;
            entry.Piece.AttachNode(&icon->AtkResNode, NodePosition.AfterTarget);
        }
        if (!plugin.JobIcons.Put(entry.Piece, ref entry.Shown, wanted))
            return false;
        entry.Piece.Position = new Vector2(icon->AtkResNode.X, icon->AtkResNode.Y) + place.Corner;
        entry.Piece.Size = place.Size;
        HotbarReskin.CopyColors(&icon->AtkResNode, entry.Piece);
        entry.Piece.IsVisible = icon->AtkResNode.IsVisible();
        return true;
    }

    // After the game's update (which works out Alpha_2 again) and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        if (replaced.Count == 0 && hidden.Count == 0)
            return;
        try
        {
            HideGamePieces((AddonCharacterClass*)args.Addon.Address);
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    // The pieces are looked up every time, never kept between frames.
    private void HideGamePieces(AddonCharacterClass* addon)
    {
        if (addon == null || !addon->IsReady)
        {
            hidden.Clear();
            return;
        }
        for (var row = 0; row < Rows; row++)
        {
            var part = PartOf(addon, row);
            HideOrRestore(IconOf(part, row), replaced.Contains(row));
            HideOrRestore(SquareOf(part, row), replaced.Contains(row));
        }
    }

    private void HideOrRestore(AtkImageNode* image, bool hide)
    {
        if (image == null)
            return;
        var node = &image->AtkResNode;
        if (hide)
        {
            hidden.Add((nint)node);
            node->Alpha_2 = 0;
        }
        else if (hidden.Remove((nint)node) && node->Alpha_2 == 0)
        {
            var around = node->ParentNode == null ? 255 : node->ParentNode->Alpha_2;
            node->Alpha_2 = (byte)(node->Color.A * around / 255);
        }
    }

    private void RemoveAll()
    {
        foreach (var row in new List<int>(entries.Keys))
            Remove(row);
    }

    private void Remove(int row)
    {
        if (!entries.Remove(row, out var entry))
            return;
        try
        {
            if (!entry.Piece.Gone)
                entry.Piece.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    private void LogOnce(Exception ex)
    {
        if (!logged)
            Plugin.Log.Error(ex, "Job icons in the Character window failed.");
        logged = true;
    }
}
