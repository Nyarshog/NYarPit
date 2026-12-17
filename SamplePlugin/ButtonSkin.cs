using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

// Reskin > Windows > Buttons: what is inside the windows. Borders in screen pixels.
[Serializable]
public class WindowButtonLook
{
    public bool Tabs { get; set; } = true;
    public bool Buttons { get; set; } = true;
    public bool Checks { get; set; } = true;
    public bool Menus { get; set; } = true;
    public bool Labels { get; set; } = true; // texts of the window, its tabs, buttons and menus
    public bool Lines { get; set; } = true;  // texts in lists

    public int Border { get; set; } = 1;
    public Vector4 Color { get; set; } = new(0.15f, 0.15f, 0.15f, 1f);
    public Vector4 BorderColor { get; set; } = new(0f, 0f, 0f, 1f);
    public Vector4 LineColor { get; set; } = new(0.3f, 0.3f, 0.3f, 1f); // the line of a list under the mouse, or picked
    public Vector4 SignColor { get; set; } = new(0.88f, 0.88f, 0.88f, 1f);
    public Vector4 CheckColor { get; set; } = new(1f, 0.7f, 0.2f, 1f);
    public NameplateCorners SelectedCorners { get; set; } = new() { Size = 8 };
    public NameplateCorners HoverCorners { get; set; } = new() { Size = 8 };

    public NameplateFont Font { get; set; } = NameplateFont.Overpass;
    public bool Bold { get; set; } = false;
    public int SizePercent { get; set; } = 100;
}

// Tabs, buttons, check boxes, drop down menus, amounts and texts inside some of the game's windows (Names). It goes
// by the kind of part, not by window: another window with the same kinds is one more name there.
//
// Every piece of ours sits right beside the one it replaces, in the same part of the window: it moves, scrolls, is cut off and
// hides with it. What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those ours replace, like BagSkin.
public sealed unsafe class ButtonSkin : IDisposable
{
    // The pages of a window are windows of their own: they follow the choice made for the one they are in.
    private static readonly Dictionary<string, string> PageOf = new()
    {
        ["FreeCompanyStatus"] = "FreeCompany", ["FreeCompanyActivity"] = "FreeCompany", ["FreeCompanyAction"] = "FreeCompany",
        ["FreeCompanyRank"] = "FreeCompany", ["FreeCompanyRights"] = "FreeCompany", ["FreeCompanyMember"] = "FreeCompany",
        ["CharacterRepute"] = "Character",
    };

    public static readonly string[] Names =
    [
        "ShopExchangeCurrency", "ShopExchangeItem", "ShopExchangeCoin", "InclusionShop", "Shop", "SkyIslandExchange2",
        "Repair", "MateriaAttach", "SalvageItemSelector", "CharacterTitle", "FreeCompany", .. PageOf.Keys,
    ];

    private const uint MostNodeId = 1_000_000; // higher ones are other plugins' pieces, and ours
    private const int NewTextsPerFrame = 4;
    private const int DeepestLevel = 5;

    // Field: the box of an amount to type in. Step: its + and -.
    private enum Kind { Tab, Button, Round, Check, Head, MenuBack, Highlight, Text, Field, Step }

    // Node: the piece ours goes in front of. Part: the component it is in. Other: the check box's check.
    private readonly record struct Found(Kind Kind, nint Node, nint Part, bool Line = false, nint Other = 0);

    private sealed class Entry
    {
        public nint Part;
        public Kind Kind;
        public bool Used;
        public OwnPiece? Plate, Sign;
        public object? PlateShown, SignShown;
        public CornerPieces? Corners;
        public OwnText? Text;
        public byte[]? Raw;
        public string Words = "";
        public Vector4? WordColor;  // a color inside the text
        public int EmptyIcons;      // at the start of the text: TextJobIcons shows ours there
        public float IconRoom;
        public (string Words, float Most, string Shown)? Cut;

        public bool AnyGone => Plate is { Gone: true } || Sign is { Gone: true } || Corners is { AnyGone: true } || Text is { AnyGone: true };
    }

    private sealed class State
    {
        public readonly Dictionary<nint, Entry> Entries = [];
        public readonly HashSet<nint> Replaced = [], Hidden = [];
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly Dictionary<string, State> windows = Names.ToDictionary(n => n, _ => new State());
    private readonly Dictionary<(int U, int V), Task<JobSigns>> signs = [];
    private readonly List<Found> found = []; // filled anew at every use
    private readonly HashSet<string> loggedErrors = [];

    public ButtonSkin(Plugin plugin)
    {
        this.plugin = plugin;
        foreach (var name in Names)
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, name, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, name, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnClosing);
        }
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        foreach (var (name, state) in windows)
            PutBack(name, state);
        texts.Dispose();
    }

    private static AtkUnitBase* Window(string name) => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;

    private void OnUpdate(IFramework framework)
    {
        texts.NewFrame(NewTextsPerFrame);
        var windowLook = plugin.Configuration.ReskinWindows;
        var on = Plugin.KamiReady && plugin.Configuration.ReskinEnabled && windowLook.Enabled;
        foreach (var (name, state) in windows)
        {
            var addon = Window(name);
            if (addon == null)
                continue; // everything went in OnClosing
            if (!on || windowLook.Skip.Contains(name) || (PageOf.TryGetValue(name, out var whole) && windowLook.Skip.Contains(whole)) || CopiedLines.Unsafe(addon))
            {
                PutBack(name, state);
                continue;
            }
            if (!addon->IsVisible || !addon->IsReady)
                continue;
            try
            {
                Update(addon, state, windowLook.Inside);
            }
            catch (Exception ex)
            {
                LogOnce(ex, $"ButtonSkin: {name} failed.");
                PutBack(name, state);
            }
        }
    }

    private void Update(AtkUnitBase* addon, State state, WindowButtonLook look)
    {
        // All found before anything of ours is added: each new piece goes into the list we would be walking through.
        found.Clear();
        Collect(&addon->UldManager, (nint)addon, look, false, 0);
        state.Replaced.Clear();
        foreach (var entry in state.Entries.Values)
            entry.Used = false;

        foreach (var item in found)
        {
            if (state.Entries.TryGetValue(item.Node, out var entry) && (entry.AnyGone || entry.Part != item.Part || entry.Kind != item.Kind))
            {
                Remove(entry);
                state.Entries.Remove(item.Node);
                entry = null;
            }
            if (entry == null)
                state.Entries[item.Node] = entry = new Entry { Part = item.Part, Kind = item.Kind };

            var node = (AtkResNode*)item.Node;
            var ours = item.Kind switch
            {
                Kind.Text => UpdateText(entry, (AtkTextNode*)node, look),
                Kind.Highlight => UpdateHighlight(entry, node, look),
                _ => UpdatePlate(entry, item, look),
            };
            if (!ours)
                continue; // the game's stays
            entry.Used = true;
            state.Replaced.Add(item.Node);
            if (item.Kind is Kind.Tab or Kind.Check)
                state.Replaced.Add(item.Other);
        }
        foreach (var entry in state.Entries.Values)
            if (!entry.Used)
                Hide(entry);
    }

    // ---------- What is in a window ----------

    private void Collect(AtkUldManager* manager, nint owner, WindowButtonLook look, bool inList, int depth)
    {
        if (depth > DeepestLevel)
            return;
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || node->NodeId >= MostNodeId || !IsShownInPart(node))
                continue;
            if (node->Type == NodeType.Text)
            {
                if (inList ? look.Lines : look.Labels)
                    found.Add(new Found(Kind.Text, (nint)node, owner, inList));
                continue;
            }
            var part = NodeLab.ComponentOf(node);
            if (part == null)
                continue;
            switch (part->GetComponentType())
            {
                case ComponentType.RadioButton:
                    if (look.Tabs && Grids(part) is [var front, var back])
                        found.Add(new Found(Kind.Tab, back, (nint)part, false, front));
                    Collect(&part->UldManager, (nint)part, look, false, depth + 1);
                    break;
                case ComponentType.Button:
                    CollectButton(part, look);
                    Collect(&part->UldManager, (nint)part, look, inList, depth + 1);
                    break;
                case ComponentType.CheckBox:
                    if (look.Checks)
                        CollectCheck(part);
                    Collect(&part->UldManager, (nint)part, look, inList, depth + 1);
                    break;
                case ComponentType.DropDownList:
                    CollectMenu(part, look, depth);
                    break;
                case ComponentType.List or ComponentType.TreeList:
                    Collect(&part->UldManager, (nint)part, look, true, depth + 1);
                    break;
                case ComponentType.ListItemRenderer:
                    CollectLine(part, look);
                    Collect(&part->UldManager, (nint)part, look, true, depth + 1);
                    break;
                case ComponentType.NumericInput:
                    CollectAmount(part, look, inList);
                    break;
                case ComponentType.Base:
                    Collect(&part->UldManager, (nint)part, look, inList, depth + 1); // only a group
                    break;
                // Everything else (the frame, scroll bars, icons) stays as it is.
            }
        }
    }

    // Visible, and so are the groups around it in the same part: windows keep whole pages hidden that way.
    private static bool IsShownInPart(AtkResNode* node)
    {
        for (var depth = 0; node != null && depth < 8; depth++, node = node->ParentNode)
        {
            if (!node->IsVisible())
                return false;
            if (depth > 0 && node->Type != NodeType.Res)
                return true; // out of this part
        }
        return true;
    }

    // #8 = the box, #5 = the amount, #6 and #7 = less and more, #4 = the golden line around it while you type.
    private void CollectAmount(AtkComponentBase* part, WindowButtonLook look, bool inList)
    {
        var box = NodeLab.FindNode(&part->UldManager, 8);
        var amount = NodeLab.FindNode(&part->UldManager, 5);
        var typing = NodeLab.FindNode(&part->UldManager, 4);
        if (box == null || amount == null || typing == null || box->Type != NodeType.NineGrid || amount->Type != NodeType.Text)
            return;
        if (look.Buttons)
        {
            found.Add(new Found(Kind.Field, (nint)box, (nint)part));
            for (var id = 6u; id <= 7; id++)
            {
                var button = NodeLab.ComponentOf(NodeLab.FindNode(&part->UldManager, id));
                var picture = button == null ? null : NodeLab.FindNode(&button->UldManager, 2);
                if (picture != null && picture->Type == NodeType.Image && picture->Width == 28)
                    found.Add(new Found(Kind.Step, (nint)picture, (nint)button));
            }
        }
        // While you type it stays the game's: its typing mark goes by the game's letters.
        if ((inList ? look.Lines : look.Labels) && !typing->IsVisible())
            found.Add(new Found(Kind.Text, (nint)amount, (nint)part, inList));
    }

    // One of the round buttons' pictures, and nothing else in this part.
    private static bool IsRound(AtkComponentBase* part)
    {
        var picture = NodeLab.FindNode(&part->UldManager, 2);
        var next = NodeLab.FindNode(&part->UldManager, 3);
        return picture != null && picture->Type == NodeType.Image && picture->Width == 28 && picture->Height == 28
               && (next == null || next->Type == NodeType.Collision) && NodeLab.FindNode(&part->UldManager, 4) == null
               && ((AtkImageNode*)picture)->PartsList != null && ((AtkImageNode*)picture)->PartsList->PartCount >= 20;
    }

    // The backgrounds of a part, front to back: the lowest number is in front.
    private static List<nint> Grids(AtkComponentBase* part)
    {
        var grids = new List<(uint Id, nint Node)>();
        for (var i = 0; i < part->UldManager.NodeListCount; i++)
        {
            var node = part->UldManager.NodeList[i];
            if (node != null && node->NodeId < MostNodeId && node->Type == NodeType.NineGrid)
                grids.Add((node->NodeId, (nint)node));
        }
        return grids.OrderBy(g => g.Id).Select(g => g.Node).ToList();
    }

    private void CollectButton(AtkComponentBase* part, WindowButtonLook look)
    {
        if (!look.Buttons)
            return;
        var second = NodeLab.FindNode(&part->UldManager, 2);
        var back = NodeLab.FindNode(&part->UldManager, 3);
        if (second == null)
            return;
        // A long one: a background and a text. A round one: one picture out of the sheet of 24 and more.
        if (second->Type == NodeType.Text && back != null && back->Type == NodeType.NineGrid && back->Height == 28)
            found.Add(new Found(Kind.Button, (nint)back, (nint)part));
        else if (IsRound(part))
            found.Add(new Found(Kind.Round, (nint)second, (nint)part));
    }

    // The box #4 and the golden square #3 that fills it.
    private void CollectCheck(AtkComponentBase* part)
    {
        var box = NodeLab.FindNode(&part->UldManager, 4);
        var check = NodeLab.FindNode(&part->UldManager, 3);
        if (box != null && check != null && box->Type == NodeType.Image && check->Type == NodeType.Image && box->Width == 16 && check->Width == 16)
            found.Add(new Found(Kind.Check, (nint)box, (nint)part, false, (nint)check));
    }

    // #2 = the closed menu, #3 = the list that opens.
    private void CollectMenu(AtkComponentBase* part, WindowButtonLook look, int depth)
    {
        var head = NodeLab.ComponentOf(NodeLab.FindNode(&part->UldManager, 2));
        if (head != null)
        {
            if (look.Menus && Grids(head) is [var back])
                found.Add(new Found(Kind.Head, back, (nint)head));
            else if (look.Menus && IsRound(head)) // the small sort menu of the titles
                found.Add(new Found(Kind.Round, (nint)NodeLab.FindNode(&head->UldManager, 2), (nint)head));
            Collect(&head->UldManager, (nint)head, look, false, depth + 1);
        }
        var listNode = NodeLab.FindNode(&part->UldManager, 3);
        var list = NodeLab.ComponentOf(listNode);
        if (list == null || !listNode->IsVisible())
            return;
        if (look.Menus && Grids(list) is [var behind])
            found.Add(new Found(Kind.MenuBack, behind, (nint)list));
        Collect(&list->UldManager, (nint)list, look, true, depth + 1);
    }

    // A line has two highlights (picked, under the mouse); the lines of a shop also a background of their own behind those,
    // which stays the game's.
    private void CollectLine(AtkComponentBase* part, WindowButtonLook look)
    {
        if (!look.Menus)
            return;
        var grids = Grids(part);
        for (var i = 0; i < Math.Min(2, grids.Count); i++)
            if (grids.Count is 2 or 3 && ((AtkResNode*)grids[i])->IsVisible() && ((AtkResNode*)grids[i])->Height >= 16) // lower: a bar (Reputation)
                found.Add(new Found(Kind.Highlight, grids[i], (nint)part, true));
    }

    // ---------- Buttons ----------

    private static void Attach(OwnPiece piece, AtkResNode* target)
    {
        piece.IsVisible = false;
        piece.AttachNode(target, NodePosition.AfterTarget);
    }

    // The place of each kind inside the game's piece (some of those have a shadow or overlap), in its own units.
    private static (Vector2 Corner, Vector2 Size) PlaceOf(Found item, AtkResNode* node)
    {
        var part = ((AtkComponentBase*)item.Part)->OwnerNode;
        var whole = part == null ? new Vector2(node->Width, node->Height) : new Vector2(part->AtkResNode.Width, part->AtkResNode.Height);
        var corner = new Vector2(node->X, node->Y);
        return item.Kind switch
        {
            Kind.Tab when whole.Y >= 28f => (new Vector2(2f, 3f), whole - new Vector2(4f, 6f)),     // Free Company: on top of each other, 25 apart
            Kind.Tab => (new Vector2(6f, 1f), whole - new Vector2(12f, 2f)),                       // like the bags' tabs: room for the brackets
            Kind.Field => (corner + new Vector2(1f), new Vector2(node->Width - 2f, node->Height - 2f)),
            Kind.Step => (corner + new Vector2(4f, 2f), new Vector2(20f, 22f)),
            Kind.Button => (new Vector2(3f, 2f), new Vector2(whole.X - 6f, 22f)),
            Kind.Round => (corner + new Vector2(3f), new Vector2(22f)),
            Kind.Check => (corner + new Vector2(1f), new Vector2(14f)),
            Kind.Head => (corner + new Vector2(2f, 1f), new Vector2(node->Width - 4f, node->Height - 2f)),
            Kind.MenuBack => (corner + new Vector2(5f, 2f), new Vector2(node->Width - 10f, node->Height - 10f)), // ListB, as in ClickMenuSkin
            _ => (corner, new Vector2(node->Width, node->Height)),
        };
    }

    // False: the place on screen is not known yet, or the sign is not ready.
    private bool UpdatePlate(Entry entry, Found item, WindowButtonLook look)
    {
        var node = (AtkResNode*)item.Node;
        var parent = node->ParentNode;
        if (parent == null)
            return false;
        var scale = new Vector2(parent->Transform.M11, parent->Transform.M22);
        var (corner, size) = PlaceOf(item, node);
        if (!(scale.X > 0.1f && scale.X < 20f && scale.Y > 0.1f && scale.Y < 20f) || size.X < 6f || size.Y < 6f)
            return false;
        var screen = new Vector2(parent->ScreenX, parent->ScreenY);
        var (position, box, w, h) = BagSkin.Pixels(screen, scale, corner, size);

        JobSigns? round = null;
        var place = (U: 0, V: 0);
        if (item.Kind == Kind.Round)
        {
            // Which picture of the sheet it shows. Only numbers are read here, not the texture.
            var image = (AtkImageNode*)node;
            if (image->PartsList->Parts == null || image->PartId >= image->PartsList->PartCount)
                return false;
            var shown = image->PartsList->Parts[image->PartId];
            place = (shown.U, shown.V);
            if (!signs.TryGetValue(place, out var task))
                signs[place] = task = Task.Run(() => ChatSkin.ReadSign(place));
            if (!task.IsCompletedSuccessfully)
            {
                if (task.IsFaulted)
                    LogOnce(task.Exception!, "ButtonSkin: a button's sign could not be made.");
                return false;
            }
            round = task.Result;
        }

        if (entry.Plate == null)
        {
            entry.Plate = NewPiece(); // first, so it is cleaned up if attaching fails
            Attach(entry.Plate, node);
        }
        var border = Math.Clamp(look.Border, 0, 6);
        var wanted = (w, h, border, look.Color, look.BorderColor);
        if (!wanted.Equals(entry.PlateShown))
        {
            entry.Plate.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(w, h), HotbarReskin.DrawSlot(w, h, border, look.BorderColor, look.Color), "N'yar'pit button"));
            entry.Plate.TextureSize = new Vector2(w, h);
            entry.PlateShown = wanted;
        }
        Fit(entry.Plate, position, box, w, h);
        if (item.Kind is Kind.Tab or Kind.Button or Kind.Round or Kind.Check or Kind.Step)
            HotbarReskin.CopyColors(node, entry.Plate); // darker while it cannot be used
        entry.Plate.Alpha = 1f;
        entry.Plate.IsVisible = true;

        if (item.Kind is Kind.Round or Kind.Check or Kind.Step)
            UpdateSign(entry, item, look, round, place, node, position, scale, w, h);

        var selected = item.Kind == Kind.Tab && ((AtkComponentRadioButton*)item.Part)->IsSelected;
        var owner = ((AtkComponentBase*)item.Part)->OwnerNode;
        var hovered = item.Kind is Kind.Tab or Kind.Button or Kind.Round or Kind.Check or Kind.Step or Kind.Head && owner != null && SkinBoxes.IsOver((AtkResNode*)owner);
        var corners = selected ? look.SelectedCorners : look.HoverCorners;
        if (corners.Show && (selected || hovered))
        {
            entry.Corners ??= new CornerPieces(node);
            entry.Corners.Layout(position, box.X / w, Vector2.Zero, new Vector2(w, h), selected, corners);
        }
        else
        {
            entry.Corners?.Hide();
        }
        return true;
    }

    // The sign of a round button, + or -, or the check in a box.
    private static void UpdateSign(Entry entry, Found item, WindowButtonLook look, JobSigns? round, (int U, int V) place, AtkResNode* node, Vector2 position, Vector2 scale, int w, int h)
    {
        if (entry.Sign == null)
        {
            entry.Sign = NewPiece();
            Attach(entry.Sign, (AtkResNode*)entry.Plate!.Node);
        }
        if (item.Kind == Kind.Check && !((AtkComponentCheckBox*)item.Part)->IsChecked)
        {
            entry.Sign.IsVisible = false;
            return;
        }
        var side = Math.Max(6, (int)MathF.Round(Math.Min(w, h) * 0.8f));
        if (side % 2 != h % 2)
            side++; // exactly in the middle
        var color = item.Kind == Kind.Check ? look.CheckColor : look.SignColor;
        var image = (AtkImageNode*)node;
        var mirrored = item.Kind == Kind.Round && (image->Flags & ImageNodeFlags.FlipH) != 0; // the arrow to the left is the one to the right
        var step = image->PartId == 1 ? MinimapButton.ZoomIn : MinimapButton.ZoomOut;          // picture 1 of the game's two is +
        var wanted = (place, side, color, mirrored, item.Kind == Kind.Step ? step : default);
        if (!wanted.Equals(entry.SignShown))
        {
            var drawn = item.Kind == Kind.Step ? MinimapIcons.DrawButton(step, side, 0, 0, color, Vector4.Zero, Vector4.Zero)
                : round == null ? MenuSigns.Draw(MenuSigns.Check, side, color) : round.Draw(JobIconStyle.Sign, side, side, 0, color);
            if (mirrored)
            {
                var dots = MemoryMarshal.Cast<byte, uint>(drawn.AsSpan());
                for (var row = 0; row < side; row++)
                    dots.Slice(row * side, side).Reverse();
            }
            entry.Sign.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(side, side), drawn, "N'yar'pit sign"));
            entry.Sign.TextureSize = new Vector2(side, side);
            entry.SignShown = wanted;
        }
        Fit(entry.Sign, position + new Vector2((w - side) / 2, (h - side) / 2) / scale, new Vector2(side, side) / scale, side, side);
        HotbarReskin.CopyColors(node, entry.Sign);
        entry.Sign.Alpha = 1f;
        entry.Sign.IsVisible = true;
    }

    // A flat line, shown exactly as much as the game shows its own.
    private static bool UpdateHighlight(Entry entry, AtkResNode* node, WindowButtonLook look)
    {
        if (entry.Plate == null)
        {
            entry.Plate = NewPiece();
            Attach(entry.Plate, node);
        }
        Look(entry.Plate, new Vector2(node->X, node->Y), new Vector2(node->Width, node->Height), 1f, look.LineColor with { W = look.LineColor.W * node->Color.A / 255f });
        entry.Plate.IsVisible = true;
        return true;
    }

    // ---------- Texts ----------

    // False: the game's text stays.
    private bool UpdateText(Entry entry, AtkTextNode* text, WindowButtonLook look)
    {
        var node = &text->AtkResNode;
        var raw = text->NodeText.AsSpan();
        if (entry.Raw == null || !raw.SequenceEqual(entry.Raw))
        {
            entry.Raw = raw.ToArray();
            (entry.Words, entry.WordColor, entry.EmptyIcons) = Read(entry.Raw);
            entry.Cut = null;
            entry.IconRoom = entry.EmptyIcons > 0 ? entry.EmptyIcons * TextJobIcons.StepOf(text) : 0f;
        }
        if (entry.Words == "" || look.Font == NameplateFont.Axis || node->ScaleX != 1f || node->ScaleY != 1f)
            return false;

        if (entry.Text == null)
        {
            entry.Text = NewText(); // first, so it is cleaned up if attaching fails
            entry.Text.AttachNode(node, NodePosition.AfterTarget);
        }
        var size = BagSkin.SizeOf(text->FontSize, text->FontType is FontType.TrumpGothic or FontType.Jupiter or FontType.JupiterLarge, look.SizePercent);
        var (position, box, alignment) = BagSkin.BoxOf(new Vector2(node->X, node->Y), new Vector2(node->Width, node->Height), (int)text->AlignmentType, text->FontSize);
        position.X += entry.IconRoom;
        box.X -= entry.IconRoom;
        var outlined = (text->TextFlags & (TextFlags.Edge | TextFlags.Emboss | TextFlags.Glare)) != 0;
        var outline = outlined ? new Vector4(text->EdgeColor.R, text->EdgeColor.G, text->EdgeColor.B, text->EdgeColor.A) / 255f : Vector4.Zero;
        var color = entry.WordColor ?? SkinBoxes.ColorOf(text);
        var shown = entry.Cut is { } cut && cut.Words == entry.Words && cut.Most == box.X ? cut.Shown : entry.Words;
        var width = texts.Update(entry.Text, position, box, 1f, alignment, shown, size, look.Font, look.Bold, color, outline);
        // Still waiting for its turn to be drawn, or not in our font.
        if (width <= 0f || entry.Text.Picture is not { Gone: false, IsVisible: true } picture)
            return false;
        if (width > box.X + 2f)
        {
            // The game breaks some into several lines: those stay its own. Others are cut off, like the game does.
            if ((text->TextFlags & (TextFlags.MultiLine | TextFlags.WordWrap)) != 0 || shown.Length <= 4 || box.X < 20f)
            {
                entry.Text.Hide();
                return false;
            }
            entry.Cut = (entry.Words, box.X, shown[..Math.Max(3, (int)(shown.Length * box.X / width) - 2)].TrimEnd('.', ' ') + "...");
        }
        HotbarReskin.CopyColors(node, picture);
        return true;
    }

    // Nothing for what our fonts cannot show: icons and the game's own symbols, several colors or lines.
    private static (string Words, Vector4? Color, int EmptyIcons) Read(byte[] raw)
    {
        var icons = 0;
        while (TextJobIcons.IsEmptyIcon(raw.AsSpan(icons * TextJobIcons.IconBytes)))
            icons++;
        var rest = raw[(icons * TextJobIcons.IconBytes)..];
        if (rest.Length == 0)
            return ("", null, 0);
        var text = SeString.Parse(rest);
        Vector4? color = null;
        var started = false;
        foreach (var payload in text.Payloads)
        {
            switch (payload)
            {
                case TextPayload words:
                    started |= !string.IsNullOrEmpty(words.Text);
                    break;
                case UIForegroundPayload { IsEnabled: true } fore:
                    if (started || color != null)
                        return ("", null, 0); // another color further on
                    var abgr = fore.ABGR;
                    color = new Vector4(abgr & 0xFF, abgr >> 8 & 0xFF, abgr >> 16 & 0xFF, 255f) / 255f;
                    break;
                case UIForegroundPayload or UIGlowPayload:
                    break;
                default:
                    return ("", null, 0);
            }
        }
        var all = text.TextValue;
        return all.All(c => c < '⺀' && !char.IsControl(c)) ? (all.Trim(), color, icons) : ("", null, 0);
    }

    // ---------- The game's pieces ----------

    // After the game's update (which works out Alpha_2 again) and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        if (!windows.TryGetValue(args.AddonName, out var state) || (state.Replaced.Count == 0 && state.Hidden.Count == 0))
            return;
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon == null || !addon->IsReady || !addon->IsVisible)
                return;
            BagSkin.HideGamePieces(&addon->UldManager, state.Replaced, state.Hidden, 0);
            state.Hidden.IntersectWith(state.Replaced); // forget those that no longer exist
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ButtonSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        if (!windows.TryGetValue(args.AddonName, out var state))
            return;
        state.Replaced.Clear();
        state.Hidden.Clear();
        RemoveAll(state);
    }

    private void PutBack(string name, State state)
    {
        state.Replaced.Clear();
        try
        {
            var addon = state.Hidden.Count == 0 ? null : Window(name);
            if (addon != null)
                BagSkin.HideGamePieces(&addon->UldManager, state.Replaced, state.Hidden, 0);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ButtonSkin: putting the game's pieces back failed.");
        }
        state.Hidden.Clear();
        RemoveAll(state);
    }

    private static void Hide(Entry entry)
    {
        if (entry.Plate is { Gone: false })
            entry.Plate.IsVisible = false;
        if (entry.Sign is { Gone: false })
            entry.Sign.IsVisible = false;
        entry.Corners?.Hide();
        entry.Text?.Hide();
    }

    private void RemoveAll(State state)
    {
        foreach (var entry in state.Entries.Values)
            Remove(entry);
        state.Entries.Clear();
    }

    private void Remove(Entry entry)
    {
        try
        {
            entry.Corners?.DisposeAll();
            entry.Text?.DisposeAll();
            if (entry.Sign is { Gone: false })
                entry.Sign.Dispose();
            if (entry.Plate is { Gone: false })
                entry.Plate.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ButtonSkin: removing pieces failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
