using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;

namespace NYarPit;

// "Characters" in the game's System menu, below our own line (SystemMenuLine): a click unfolds the list of your characters, a click on one
// of them switches to it (CharacterSwitcher). At most 5 at once, more scroll. The game's menu has room for 20 lines, so these are no
// lines of the game: they are ours, the game's lines below go down, and the window gets that much taller and wider.
//
// What it writes to the game: X, Y, Width and Height of the pieces found by Find, the same kind of write as TeleportShortcuts. What the
// game gave is remembered; a value that is not the one we wrote is a new one of the game. Put back when off and in Dispose.
public sealed unsafe class CharacterMenu : IDisposable
{
    private const string Name = "SystemMenu";
    private const uint List = 3, Words = 2; // recorded 2026-12-18
    // A hidden text directly in the window. Ours go beside it: "beside" the list puts them INSIDE the list, 22 and 44 further (seen in game, 2026-12-19).
    private const uint Beside = 2;
    private const uint MostNodeId = 1_000_000; // higher ones are other plugins' pieces, and ours
    private const int Most = 5, HeadZone = 0, BarZone = Most + 1;
    private const float LineHeight = 22f, Large = 300f;
    private const float BarWide = 8f, EyeGap = 5f, Gap = 8f;
    private const int MostExtra = 400;
    private const float Indent = 10f, AccountSide = 15f; // Indent: of the characters, from the word "Characters"
    public const int MinSize = 8, MaxSize = 18; // of their texts

    private record struct Box4(float X, float Y, ushort W, ushort H);

    private struct Saved
    {
        public Box4 Game, Ours;
    }

    private enum Kind { Both, Wide, Right, Line }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes;
    private readonly Dictionary<nint, Saved> pieces = [];
    private readonly List<(nint Node, Kind Kind)> found = [];
    private readonly CollisionNode?[] zones = new CollisionNode?[BarZone + 1];
    private readonly Dictionary<(string, NameplateFont, bool, int), float> widths = [];
    private readonly HashSet<string> logged = [];
    private KnownCharacter[] shown = [];
    private nint window;
    private bool moved, dragging;
    private bool unfolded, closed; // every time the menu opens it starts folded
    private float top;      // of our first line, in the window
    private int first, rows, extra; // extra: how much wider the window is
    private int clicked = -1; // a zone, done in our next update

    public CharacterMenu(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, Name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Name, OnClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        RemoveOurs();
        PutLayoutBack(Addon());
        texts.Dispose();
    }

    private CharacterListLook Look => plugin.Configuration.MiscCharacters;

    private bool IsOn => Plugin.KamiReady && plugin.Configuration.MiscEnabled && Look.Enabled;

    private static AtkUnitBase* Addon() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Name).Address;

    // ---------- Room for our lines ----------

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("CharacterMenu.OnWindow");
        var addon = (AtkUnitBase*)args.Addon.Address;
        try
        {
            if (!IsOn || !Move(addon))
                PutLayoutBack(addon); // our lines go in OnUpdate: not while the window is being drawn
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterMenu: failed, the game's layout stays.");
            PutLayoutBack(addon);
        }
    }

    // The game is about to take the window apart: the next one is made from its layout file again.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        RemoveOurs();
        Forget();
    }

    private void Forget()
    {
        pieces.Clear();
        window = 0;
        moved = dragging = unfolded = false;
        clicked = -1;
        first = 0;
    }

    // False: pieces we do not know.
    private bool Move(AtkUnitBase* addon)
    {
        if (addon == null || !addon->IsReady)
            return false;
        if (window != (nint)addon)
        {
            Forget();
            window = (nint)addon;
        }
        Find(addon);
        foreach (var (piece, _) in found)
        {
            var now = Read((AtkResNode*)piece);
            if (!pieces.TryGetValue(piece, out var saved))
                saved = new Saved { Game = now, Ours = now };
            if (now.X != saved.Ours.X)
                saved.Game.X = now.X;
            if (now.Y != saved.Ours.Y)
                saved.Game.Y = now.Y;
            if (now.W != saved.Ours.W)
                saved.Game.W = now.W;
            if (now.H != saved.Ours.H)
                saved.Game.H = now.H;
            saved.Ours = now;
            pieces[piece] = saved;
        }

        var list = NodeLab.FindNode(&addon->UldManager, List);
        if (addon->RootNode == null || addon->WindowNode == null || list == null || list->ParentNode != addon->RootNode || found.All(f => f.Kind != Kind.Line))
        {
            if (logged.Add("pieces"))
                Plugin.Log.Information($"CharacterMenu: other pieces than we know, the game's layout stays: {SkinBoxes.PiecesOf(&addon->UldManager)}");
            return false;
        }

        if (closed && addon->IsVisible)
        {
            closed = unfolded = false;
            first = 0;
        }
        var above = plugin.SystemMenuLine.RowIn(addon);
        var from = above != null && pieces.TryGetValue((nint)above, out var row) ? row.Game.Y + LineHeight : 0f;
        top = pieces[(nint)list].Game.Y + from;
        shown = plugin.CharacterList.InOrder(Look.Sort).Where(c => c.Show).ToArray();
        rows = unfolded ? Math.Min(Math.Min(shown.Length, Most), RoomFor(addon)) : 0;
        var taller = (int)((1 + rows) * LineHeight);
        var wider = rows > 0 ? extra : 0;
        foreach (var (piece, kind) in found)
        {
            var saved = pieces[piece];
            var game = saved.Game;
            saved.Ours = kind switch
            {
                Kind.Both => game with { W = (ushort)(game.W + wider), H = (ushort)(game.H + taller) },
                Kind.Wide => game with { W = (ushort)(game.W + wider) },
                Kind.Right => game with { X = game.X + wider },
                _ => game with { Y = game.Y >= from ? game.Y + taller : game.Y, W = (ushort)(game.W + wider) },
            };
            pieces[piece] = saved; // first, so it is put back if something goes wrong
            Write((AtkResNode*)piece, saved.Ours);
        }
        moved = true;
        return true;
    }

    // How many lines fit on the screen below the menu as it is now.
    private int RoomFor(AtkUnitBase* addon)
    {
        var root = addon->RootNode;
        var scale = root->Transform.M22;
        if (!(scale > 0.1f && scale < 20f) || !pieces.TryGetValue((nint)root, out var saved))
            return Most;
        var left = (AtkStage.Instance()->ScreenSize.Height - root->ScreenY) / scale - saved.Game.H - LineHeight;
        return Math.Max(1, (int)(left / LineHeight));
    }

    // The root, the window part with its frame and buttons, the list with its lines and what lights up in them.
    private void Find(AtkUnitBase* addon)
    {
        found.Clear();
        if (addon->RootNode == null)
            return;
        found.Add(((nint)addon->RootNode, Kind.Both));
        var part = NodeLab.ComponentOf((AtkResNode*)addon->WindowNode);
        if (part == null)
            return;
        found.Add(((nint)addon->WindowNode, Kind.Both));
        for (var i = 0; i < part->UldManager.NodeListCount; i++)
        {
            var node = part->UldManager.NodeList[i];
            if (node == null || node->NodeId >= MostNodeId || node->Type == NodeType.Text)
                continue;
            var game = pieces.TryGetValue((nint)node, out var saved) ? saved.Game : Read(node);
            if (game.H > Large)
                found.Add(((nint)node, Kind.Both));
            else if (game.W > Large)
                found.Add(((nint)node, Kind.Wide));
            else if (game.X > Large)
                found.Add(((nint)node, Kind.Right));
        }
        var listNode = NodeLab.FindNode(&addon->UldManager, List);
        var list = NodeLab.ComponentOf(listNode);
        if (list == null)
            return;
        found.Add(((nint)listNode, Kind.Both));
        for (var i = 0; i < list->UldManager.NodeListCount; i++)
        {
            var node = list->UldManager.NodeList[i];
            if (node == null || node->NodeId >= MostNodeId)
                continue;
            if (node->Type == NodeType.Collision)
            {
                found.Add(((nint)node, Kind.Both));
                continue;
            }
            var line = NodeLab.ComponentOf(node);
            if (line == null || line->GetComponentType() != ComponentType.ListItemRenderer)
                continue;
            found.Add(((nint)node, Kind.Line));
            for (var j = 0; j < line->UldManager.NodeListCount; j++)
            {
                var inner = line->UldManager.NodeList[j];
                if (inner != null && inner->NodeId < MostNodeId && inner->Type is NodeType.Collision or NodeType.NineGrid)
                    found.Add(((nint)inner, Kind.Wide));
            }
        }
    }

    private static Box4 Read(AtkResNode* node) => new(node->X, node->Y, node->Width, node->Height);

    private static void Write(AtkResNode* node, Box4 box)
    {
        if (node->X != box.X || node->Y != box.Y)
            node->SetPositionFloat(box.X, box.Y);
        if (node->Width != box.W)
            node->SetWidth(box.W);
        if (node->Height != box.H)
            node->SetHeight(box.H);
    }

    // Only what is still there, and still as we wrote it: anything else is the game's.
    private void PutLayoutBack(AtkUnitBase* addon)
    {
        try
        {
            if (addon == null || window != (nint)addon)
                return;
            Find(addon);
            foreach (var (piece, _) in found)
            {
                if (!pieces.TryGetValue(piece, out var saved))
                    continue;
                var now = Read((AtkResNode*)piece);
                Write((AtkResNode*)piece, new Box4(now.X == saved.Ours.X ? saved.Game.X : now.X, now.Y == saved.Ours.Y ? saved.Game.Y : now.Y,
                    now.W == saved.Ours.W ? saved.Game.W : now.W, now.H == saved.Ours.H ? saved.Game.H : now.H));
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterMenu: putting the game's layout back failed.");
        }
        finally
        {
            Forget();
        }
    }

    // ---------- Our lines ----------

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("CharacterMenu.OnUpdate");
        if (!moved)
        {
            RemoveOurs();
            return;
        }
        var addon = Addon();
        if (addon == null || (nint)addon != window || !addon->IsReady || !addon->IsVisible)
        {
            closed = true; // ours are in the window itself and hide with it
            return;
        }
        try
        {
            if (!IsOn || CopiedLines.Unsafe(addon))
            {
                RemoveOurs();
                PutLayoutBack(addon);
                return;
            }
            var zone = clicked;
            clicked = -1;
            if (zone == HeadZone)
                unfolded = !unfolded;
            else if (zone is > HeadZone and < BarZone && zone <= rows && first + zone - 1 < shown.Length && shown[first + zone - 1] is var picked && picked.Id != CharacterList.Current)
            {
                addon->Close(true);
                plugin.CharacterSwitcher.Start(picked);
                return;
            }
            Scroll(addon);
            texts.NewFrame(12);
            Draw(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterMenu: our lines failed.");
            RemoveOurs();
            PutLayoutBack(addon);
        }
    }

    private int MostFirst => Math.Max(0, shown.Length - rows);

    private float KnobHeight => Math.Max(16f, rows * LineHeight * rows / Math.Max(1, shown.Length));

    private void Scroll(AtkUnitBase* addon)
    {
        ref var cursor = ref UIInputData.Instance()->CursorInputs;
        if (cursor.MouseWheel != 0 && Enumerable.Range(1, BarZone).Any(i => zones[i] is { IsVisible: true } zone && SkinBoxes.IsOver((AtkResNode*)zone.Node)))
            first += cursor.MouseWheel > 0 ? -1 : 1;
        dragging &= (cursor.MouseButtonHeldFlags & MouseButtonFlags.LBUTTON) != 0;
        if (dragging && PixelSpace.Of(addon->RootNode) is { } at)
        {
            var part = (at.In(0f, cursor.PositionY).Y - top - LineHeight - KnobHeight / 2f) / Math.Max(1f, rows * LineHeight - KnobHeight);
            first = (int)MathF.Round(Math.Clamp(part, 0f, 1f) * MostFirst);
        }
        first = Math.Clamp(first, 0, MostFirst);
    }

    private void Draw(AtkUnitBase* addon)
    {
        var list = NodeLab.FindNode(&addon->UldManager, List);
        var sample = SampleText(list);
        var place = NodeLab.FindNode(&addon->UldManager, Beside);
        if (list == null || sample == null || place == null || place->ParentNode != addon->RootNode || NodeLab.ComponentOf(place) != null || PixelSpace.Of(addon->RootNode) is not { } at)
            return;
        var windows = plugin.Configuration.ReskinWindows;
        var look = windows.Inside;
        var ours = plugin.Configuration.ReskinEnabled && windows.Enabled && !windows.Skip.Contains(Name) && look.Lines;
        var (font, bold) = ours ? (look.Font, look.Bold) : (NameplateFont.Axis, false);
        var size = ours ? BagSkin.SizeOf(sample->FontSize, false, look.SizePercent) : sample->FontSize;
        var color = SkinBoxes.ColorOf(sample) with { W = 1f };
        var outline = (sample->TextFlags & TextFlags.Edge) != 0 ? new Vector4(sample->EdgeColor.R, sample->EdgeColor.G, sample->EdgeColor.B, sample->EdgeColor.A) / 255f : Vector4.Zero;

        var eye = TextJobIcons.StepOf(sample);
        var left = list->X + sample->AtkResNode.X;
        var right = list->X + list->Width;
        var inside = left + eye + EyeGap; // where the words of our own line begin

        // At the end of the window: other plugins count the game's pieces.
        boxes.Begin(place, NodePosition.AfterAllSiblings);

        var over = Put(place, HeadZone, list->X, top, right - list->X, LineHeight);
        if (over)
            Light(top, right);
        Eye("head", left, top, plugin.Configuration.MiscMinimapButton.Color);
        var wide = Text("head", Lang.Of("Characters"), inside, top, right - inside, size);
        if (wide > 0f)
        {
            var side = Math.Max(6, (int)MathF.Round(9f * at.Scale.Y));
            var (x, y) = (at.X(inside + wide + Gap), at.Y(top + LineHeight / 2f) - side / 2);
            boxes.Picture(at, "arrow", new PixelBox(x, y, x + side, y + side), (side, unfolded, color), () => ScenarioWindow.DrawArrow(side, unfolded, color), PixelTint.None);
        }

        var scrolls = rows > 0 && MostFirst > 0;
        var end = right - (scrolls ? BarWide + 4f : 0f);
        var begin = inside + Indent;
        var lineSize = Math.Clamp(Look.TextSize, MinSize, MaxSize);
        if (ours)
            lineSize = BagSkin.SizeOf((byte)lineSize, false, look.SizePercent);
        var accounts = plugin.CharacterList.ManyAccounts;
        var current = CharacterList.Current;
        for (var i = 0; i < Most; i++)
        {
            if (i >= rows || first + i >= shown.Length)
            {
                Hide(i + 1);
                continue;
            }
            var character = shown[first + i];
            var y = top + (i + 1) * LineHeight;
            var here = character.Id == current;
            if (Put(place, i + 1, list->X, y, end - list->X, LineHeight, !here) && !here)
                Light(y, end);
            if (here)
                Eye("here", left, y, PitButtonLook.Green);
            else if (accounts)
                Account(i, y, character.Account);
            Text("line " + i, CharacterList.Line(character), begin, y, end - begin, lineSize);
        }

        if (scrolls)
        {
            var (x, from, tall, knob) = (right - BarWide, top + LineHeight, rows * LineHeight, KnobHeight);
            var lit = Put(place, BarZone, x, from, BarWide, tall) || dragging;
            var at0 = from + (tall - knob) * first / MostFirst;
            var border = Math.Clamp(look.Border, 0, 2);
            boxes.Box(at, "rail", new PixelBox(at.X(x), at.Y(from), at.X(right), at.Y(from + tall)), border, look.Color, look.BorderColor);
            boxes.Box(at, "z knob", new PixelBox(at.X(x), at.Y(at0), at.X(right), at.Y(at0 + knob)), border, lit ? look.SignColor : look.LineColor, look.BorderColor);
        }
        else
            Hide(BarZone);

        if (rows > 0)
            Measure();
        boxes.End();

        void Light(float y, float to) => boxes.Fill(at, "light " + y, new PixelBox(at.X(list->X), at.Y(y), at.X(to), at.Y(y + LineHeight)), look.LineColor);

        void Eye(string id, float x, float y, Vector4 tone)
        {
            var (w, h) = (Math.Max(4, (int)MathF.Round(eye * at.Scale.X)), Math.Max(3, (int)MathF.Round(eye * 0.7f * at.Scale.Y)));
            var (px, py) = (at.X(x), at.Y(y + 1f + (LineHeight - 1f) / 2f) - h / 2);
            boxes.Picture(at, "eye " + id, new PixelBox(px, py, px + w, py + h), (w, h, tone), () => PluginIcon.DrawEyeAlone(w, h, tone), PixelTint.None);
        }

        // The number of the service account, where the eye would be. Not known yet: a question mark, then the game asks.
        void Account(int line, float y, int account)
        {
            var side = Math.Max(8, (int)MathF.Round(AccountSide * at.Scale.Y));
            var (px, py) = (at.X(left + eye / 2f) - side / 2, at.Y(y + 1f + (LineHeight - 1f) / 2f) - side / 2);
            var box = new PixelBox(px, py, px + side, py + side);
            boxes.Box(at, "y account " + line, box, Math.Clamp(look.Border, 1, 2), look.Color, look.BorderColor);
            boxes.Label(at, "account " + line, account < 0 ? "?" : $"{account + 1}", box, 11, font, true, color, PixelTint.None, 0f, AlignmentType.Center, outline);
        }

        float Text(string id, string words, float x, float y, float room, int textSize)
            => boxes.Label(at, id, words, new PixelBox(at.X(x), at.Y(y + 1f), at.X(x + room), at.Y(y + LineHeight)), textSize, font, bold, color, PixelTint.None, 0f, AlignmentType.Left, outline);

        // The window is as wide as the longest line needs. A text's width is only known once it was drawn: each is drawn once, invisible.
        void Measure()
        {
            var most = 0f;
            foreach (var character in shown)
            {
                var words = CharacterList.Line(character);
                var key = (words, font, bold, lineSize);
                if (!widths.TryGetValue(key, out var width))
                {
                    width = boxes.Label(at, "measure", words, new PixelBox(at.X(begin), at.Y(top), at.X(begin + 2000f), at.Y(top + LineHeight)), lineSize, font, bold, color with { W = 0f }, new PixelTint(Vector3.One, 0f), 0f);
                    if (width <= 0f)
                        break;
                    widths[key] = width;
                    break; // one label: the next in the next frame
                }
                most = Math.Max(most, width);
            }
            var full = pieces.TryGetValue((nint)list, out var saved) ? list->X + saved.Game.W : right;
            extra = Math.Clamp((int)MathF.Ceiling(begin + most + Gap + (scrolls ? BarWide + 4f : 0f) - full), 0, MostExtra);
        }
    }

    // A text of the game's menu: for its size and color. Not a line a plugin added in a color of its own.
    private static AtkTextNode* SampleText(AtkResNode* listNode)
    {
        var list = NodeLab.ComponentOf(listNode);
        AtkTextNode* sample = null;
        for (var i = 0; list != null && i < list->UldManager.NodeListCount; i++)
        {
            var line = NodeLab.ComponentOf(list->UldManager.NodeList[i]);
            var words = line == null || line->GetComponentType() != ComponentType.ListItemRenderer ? null : NodeLab.FindNode(&line->UldManager, Words);
            if (words != null && words->Type == NodeType.Text)
                sample = (AtkTextNode*)words;
        }
        return sample;
    }

    // ---------- Places to click ----------

    // True: the mouse is on it.
    private bool Put(AtkResNode* place, int index, float x, float y, float w, float h, bool hand = true)
    {
        var zone = zones[index];
        if (zone == null)
        {
            zone = zones[index] = new CollisionNode { Size = new Vector2(w, h), IsVisible = true, ShowClickableCursor = true };
            if (index == BarZone)
                zone.AddEvent(AtkEventType.MouseDown, () => dragging = true);
            else
                zone.AddEvent(AtkEventType.MouseClick, (_, _, _, _, data) =>
                {
                    if (data != null && data->MouseData.ButtonId == 0)
                        clicked = index;
                });
            zone.AttachNode(place, NodePosition.AfterAllSiblings);
        }
        var (position, size) = (new Vector2(x, y), new Vector2(w, h));
        if (zone.Position != position)
            zone.Position = position;
        if (zone.Size != size)
            zone.Size = size;
        if (!zone.IsVisible)
            zone.IsVisible = true;
        if (zone.ShowClickableCursor != hand)
            zone.ShowClickableCursor = hand;
        return SkinBoxes.IsOver((AtkResNode*)zone.Node);
    }

    private void Hide(int index)
    {
        if (zones[index] is { IsVisible: true } zone)
            zone.IsVisible = false;
    }

    private void RemoveOurs()
    {
        try
        {
            for (var i = 0; i < zones.Length; i++)
            {
                var zone = zones[i];
                zones[i] = null;
                zone?.Dispose();
            }
            boxes.PutBack(null); // hides no game pieces
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterMenu: removing our lines failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (logged.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
