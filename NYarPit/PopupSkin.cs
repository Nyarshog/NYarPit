using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;

namespace NYarPit;

// Reskin > Misc. > Popups. Border in screen pixels.
[Serializable]
public class PopupLook
{
    public bool Enabled { get; set; } = true;
    public int Border { get; set; } = 1;
    public Vector4 LineColor { get; set; } = new(0f, 0f, 0f, 1f);
    public NameplateFont Font { get; set; } = NameplateFont.Overpass;
    public bool Bold { get; set; } = false;
    public int TextSize { get; set; } = 10; // both sizes: the owner's, 2026-12-19
    public int NumberSize { get; set; } = 16;
}

// The small messages with a countdown (achievements, portraits after a duty...): a flat box in the game's own color, our border and font.
//
// Every kind is a window of its own, "_Notification" and its kind ("_NotificationAchieveZoneIn"), all with the layout
// NotificationItem.uld: two parts that mirror each other, one of them visible, in it the texts #2, #3, #4, the countdown #5 and the
// background #8 in the group #7. That picture is plain grey, the game tints it. "_Notification" itself only holds their place.
//
// What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those ours replace (SkinBoxes).
public sealed unsafe class PopupSkin : IDisposable
{
    private const string Holder = "_Notification";
    private const int NewTextsPerFrame = 6;
    private const uint Number = 5, Group = 7, Back = 8;
    private static readonly uint[] Lines = [2, 3, 4];

    // The visible part of the background in its picture of 208x44, without the shadow (measured), and its grey.
    private const float Left = 1.5f, Top = 0f, Right = 201.5f, Bottom = 37f;
    private static readonly Vector4 Grey = new(0.52f, 0.52f, 0.52f, 0.8f);

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly Dictionary<string, SkinBoxes> windows = [];
    private readonly HashSet<string> logged = [];

    public PopupSkin(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        foreach (var (name, boxes) in windows)
            PutBack(boxes, Window(name));
        texts.Dispose();
    }

    private static AtkUnitBase* Window(string name) => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("PopupSkin.OnUpdate");
        try
        {
            var look = plugin.Configuration.ReskinPopups;
            if (!Plugin.KamiReady || !plugin.Configuration.ReskinEnabled || !look.Enabled)
            {
                foreach (var (name, boxes) in windows)
                    PutBack(boxes, Window(name));
                return;
            }
            texts.NewFrame(NewTextsPerFrame);
            // Found first, changed after: the game's list is not touched while going through it.
            foreach (var address in Open())
                Update((AtkUnitBase*)address, look);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "PopupSkin: update failed.");
        }
    }

    private static List<nint> Open()
    {
        var found = new List<nint>();
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null)
            return found;
        var units = manager->AllLoadedUnitsList.Entries;
        var count = Math.Min((int)manager->AllLoadedUnitsList.Count, units.Length);
        for (var i = 0; i < count; i++)
        {
            var addon = units[i].Value;
            // The first letters without making a text of every window's name.
            if (addon != null && addon->IsVisible && addon->IsReady && addon->Name[0] == '_' && addon->Name[1] == 'N' && addon->Name[2] == 'o'
                && addon->NameString is var name && name.StartsWith(Holder, StringComparison.Ordinal) && name != Holder)
                found.Add((nint)addon);
        }
        return found;
    }

    private void Update(AtkUnitBase* addon, PopupLook look)
    {
        var name = addon->NameString;
        if (!windows.TryGetValue(name, out var boxes))
        {
            windows[name] = boxes = new SkinBoxes(texts);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, name, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, name, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnClosing);
            Plugin.Log.Information($"PopupSkin: pieces of {name}: {SkinBoxes.PiecesOf(&addon->UldManager)}");
        }
        try
        {
            if (CopiedLines.Unsafe(addon) || !Draw(addon, boxes, look))
                PutBack(boxes, addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, $"PopupSkin: {name} failed.");
            PutBack(boxes, addon);
        }
    }

    // False: the game's look stays.
    private static bool Draw(AtkUnitBase* addon, SkinBoxes boxes, PopupLook look)
    {
        // Everything is looked up before anything of ours is added.
        AtkUldManager* inside = null;
        AtkResNode* back = null;
        for (var i = 0; i < addon->UldManager.NodeListCount && back == null; i++)
        {
            var node = addon->UldManager.NodeList[i];
            var part = node == null || !node->IsVisible() ? null : NodeLab.ComponentOf(node);
            if (part == null)
                continue;
            inside = &part->UldManager;
            back = NodeLab.FindNode(inside, Back);
        }
        if (back == null || back->Type != NodeType.Image || back->ParentNode == null || back->ParentNode->NodeId != Group
            || back->ParentNode->ParentNode is var around && around == null || PixelSpace.Of(around) is not { } at)
            return false;
        var group = back->ParentNode;
        var shown = new List<(uint Id, nint Text)>();
        foreach (var id in Lines.Append(Number))
            if (NodeLab.FindNode(inside, id) is var text && text != null && text->Type == NodeType.Text)
                shown.Add((id, (nint)text));

        float x = group->X + back->X, y = group->Y + back->Y;
        var box = new PixelBox(at.X(x + Left), at.Y(y + Top), at.X(x + Right), at.Y(y + Bottom));
        if (box.W < 20 || box.H < 10)
            return false;

        boxes.Begin(group, false);
        boxes.Replaced.Add((nint)back);
        var line = Math.Clamp(look.Border, 0, 4);
        // The border apart: it does not get the tint.
        var tint = PixelTint.Of(back, around) with { Add = AddOf(back) + AddOf(group) };
        var fill = new PixelBox(box.Left + line, box.Top + line, box.Right - line, box.Bottom - line);
        boxes.Picture(at, "back", fill, (fill.W, fill.H), () => HotbarReskin.DrawSlot(fill.W, fill.H, 0, Grey, Grey), tint, false);
        if (line > 0)
            boxes.Picture(at, "border", box, (box.W, box.H, line, look.LineColor), () => HotbarReskin.DrawSlot(box.W, box.H, line, look.LineColor, Vector4.Zero), PixelTint.None with { Alpha = tint.Alpha }, false);

        foreach (var (id, address) in shown)
        {
            var text = (AtkTextNode*)address;
            var node = &text->AtkResNode;
            var words = ClickMenuSkin.PlainWords(text->NodeText.AsSpan().ToArray());
            if (!node->IsVisible() || words == "")
                continue;
            var place = new PixelBox((int)MathF.Round(node->ScreenX), (int)MathF.Round(node->ScreenY),
                (int)MathF.Round(node->ScreenX + node->Width * at.Scale.X), (int)MathF.Round(node->ScreenY + node->Height * at.Scale.Y));
            // Left, middle or right, like the game's.
            var side = id == Number ? AlignmentType.Center : ((int)text->AlignmentType % 3) switch { 1 => AlignmentType.Center, 2 => AlignmentType.Right, _ => AlignmentType.Left };
            if (boxes.Label(at, $"text {id}", words, place, id == Number ? look.NumberSize : look.TextSize, look.Font, look.Bold, SkinBoxes.ColorOf(text), PixelTint.Of(node, around), 0f, side) > 0f)
                boxes.Replaced.Add(address);
        }
        boxes.End();
        return true;
    }

    private static Vector3 AddOf(AtkResNode* node) => new Vector3(node->AddRed, node->AddGreen, node->AddBlue) / 255f;

    // After the game's update and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("PopupSkin.OnWindow");
        try
        {
            if (windows.TryGetValue(args.AddonName, out var boxes))
                boxes.HideGamePieces((AtkUnitBase*)args.Addon.Address);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "PopupSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        if (windows.TryGetValue(args.AddonName, out var boxes))
            PutBack(boxes, null);
    }

    private void PutBack(SkinBoxes boxes, AtkUnitBase* addon)
    {
        try
        {
            boxes.PutBack(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "PopupSkin: putting the game's pieces back failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (logged.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
