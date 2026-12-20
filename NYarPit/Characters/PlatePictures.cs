using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// The portrait of the player's own adventurer plate per character, for a list on the title screen (not built yet).
// Saved by "Update plate" in the plate's menu (PlateMenu), by the popup for characters without one (PlatePopup) and in the settings.
// The game has no picture of it, it draws it while the window is open: we copy that part of the screen, before Dalamud's windows are drawn
// on it. Messages and other things of the game in front of it would be in the picture: it waits until they are gone (InFront).
//
// What it writes to the game: Alpha_2 of the pieces in front of the portrait (the server, the X, decorations of the plate), for the few frames
// the copy takes. Put back after it, after a second at the latest, and when we stop.
public sealed class PlatePictures : IDisposable
{
    private const string Plate = "CharaCard";
    private const uint Portrait = 20, FirstInFront = 3; // pieces of the window: 3 to 19 are drawn in front of the portrait
    private const int FramesHidden = 3;                 // before the copy: by then the screen shows it
    private const int MostMs = 1000;
    private const string PlateMenu = "CharaCardEditMenu";
    private const int MostWaitMs = 10_000; // for what is in front to go away. After that it is copied anyway
    private const int SettleMs = 2000, OpenMs = 20_000; // after opening the plate: the portrait is there, but may still be drawn

    private readonly ConcurrentQueue<(string Text, bool Error)> toSay = new(); // chat only from the main thread
    private readonly ConcurrentDictionary<ulong, bool> saved = new();
    private long openedAt, portraitAt; // 0: not opened by us

    private readonly HashSet<nint> covering = [], hidden = [];
    private (ulong Id, ImGuiViewportTextureArgs Part)? wanted;
    private int frames;
    private long since;
    private volatile bool copied;
    private long waitingSince;     // 0: not waiting for something in front of the portrait
    private bool somethingInFront; // copied although it did not go away

    // Parts of the screen that are always there (begin of their names): never a message, also when they lie over or behind the plate.
    private static readonly string[] AlwaysThere =
    [
        "_NaviMap", "_ActionBar", "_ActionCross", "_ActionDoubleCross", "_MainCross", "_ToDoList", "_Exp", "_TargetInfo", "_TargetCursor", "_FocusTargetInfo", "_Status", "_ParameterWidget",
        "_Money", "_MainCommand", "_EnemyList", "_PartyList", "_AllianceList", "_LimitBreak", "_CastBar", "_BagWidget", "_Notification", "_DTR",
    ];
    private readonly HashSet<string> stayed = []; // others that were still there after the longest wait: no messages either
    private bool logged;

    private readonly string folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "plates");
    private readonly Dictionary<ulong, IDalamudTextureWrap?> pictures = []; // null: none, or still being read
    private readonly ConcurrentQueue<(ulong Id, IDalamudTextureWrap? Picture)> read = new();
    private readonly CancellationTokenSource stopping = new();
    private volatile bool busy;

    public string Said { get; private set; } = ""; // how the last copy went

    public PlatePictures()
    {
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Plate, OnDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Plate, OnClosing);
        Plugin.PluginInterface.UiBuilder.Draw += OnScreen;
    }

    // Must run on the game's main thread (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.PluginInterface.UiBuilder.Draw -= OnScreen;
        Plugin.AddonLifecycle.UnregisterListener(OnDraw, OnClosing);
        covering.Clear();
        HidePieces();
        stopping.Cancel();
        while (read.TryDequeue(out var late))
            late.Picture?.Dispose();
        foreach (var picture in pictures.Values)
            picture?.Dispose();
        pictures.Clear();
    }

    public string FileOf(ulong id) => Path.Combine(folder, $"{id:X16}.png");

    private static unsafe AtkUnitBase* Window()
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Plate).Address;
        return addon != null && addon->IsReady && addon->IsVisible && addon->RootNode != null ? addon : null;
    }

    // The plate that is open is the one of the character that is logged in.
    public static unsafe bool OwnPlateOpen
    {
        get
        {
            var agent = AgentCharaCard.Instance();
            return CharacterList.Current != 0 && Window() != null && agent != null && agent->Data != null && agent->Data->ContentId == CharacterList.Current;
        }
    }

    public bool CanCopy => !busy && waitingSince == 0 && OwnPlateOpen;

    public bool IsWorking => busy || openedAt != 0 || waitingSince != 0;

    // There is a picture of this character.
    public bool Has(ulong id) => saved.GetOrAdd(id, i => File.Exists(FileOf(i)));

    // Opens the player's own plate and saves the portrait once it is there.
    public unsafe void OpenAndCopy()
    {
        var agent = AgentCharaCard.Instance();
        if (CharacterList.Current == 0 || agent == null || IsWorking)
            return;
        openedAt = Environment.TickCount64;
        portraitAt = 0;
        if (!OwnPlateOpen)
            agent->OpenCharaCard(CharacterList.Current);
    }

    private unsafe void WaitForPortrait()
    {
        var now = Environment.TickCount64;
        if (now - openedAt > OpenMs || CharacterList.Current == 0)
        {
            openedAt = 0;
            Say("Your plate could not be saved. Open it yourself and choose Update plate in its menu.", true);
            return;
        }
        if (!OwnPlateOpen || AgentCharaCard.Instance()->Data->PortraitTexture == null)
        {
            portraitAt = 0;
            return;
        }
        if (portraitAt == 0)
            portraitAt = now;
        if (now - portraitAt < SettleMs)
            return;
        Plugin.Log.Information($"PlatePictures: opened by us, portrait there after {portraitAt - openedAt} ms, character loaded {AgentCharaCard.Instance()->Data->CharaView.CharacterLoaded}.");
        openedAt = 0;
        Copy();
    }

    private void Say(string text, bool error = false)
    {
        text = Lang.Of(text);
        Said = text;
        toSay.Enqueue((text, error));
    }

    public void Copy()
    {
        if (CanCopy)
            TryCopy();
    }

    // Also every frame while something is in front.
    private unsafe void TryCopy()
    {
        var waited = waitingSince;
        waitingSince = 0;
        if (!CanCopy)
        {
            Say("The plate was closed. Open it and try again.", true);
            return;
        }
        try
        {
            var addon = Window();
            var portrait = addon->GetNodeById(Portrait);
            if (portrait == null || portrait->Width != 256 || portrait->Height != 420 || AgentCharaCard.Instance()->Data->PortraitTexture == null)
            {
                Say("The portrait is not there yet. Try again in a moment.", true);
                return;
            }
            var view = ImGui.GetMainViewport();
            var (from, to) = PlaceOf(portrait, addon->Scale);
            var size = to - from;
            if (size.X < 50f || size.Y < 50f || from.X < 0f || from.Y < 0f || to.X > view.Size.X || to.Y > view.Size.Y)
            {
                Say("The portrait is not completely on the screen. Move the plate and try again.", true);
                return;
            }
            var menu = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(PlateMenu).Address;
            if (menu != null && menu->IsVisible && menu->RootNode != null)
            {
                var (start, end) = PlaceOf(menu->RootNode, menu->Scale);
                if (start.X < to.X && end.X > from.X && start.Y < to.Y && end.Y > from.Y)
                {
                    Say("The plate's menu is in front of the portrait. Move the plate to the left and try again.", true);
                    return;
                }
            }
            somethingInFront = false;
            var front = InFront(addon, from, to);
            if (front != null)
            {
                var now = Environment.TickCount64;
                var window = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(front).Address;
                if (waited == 0)
                    Plugin.Log.Information($"PlatePictures: {front} (layer {(window == null ? "?" : window->DepthLayer.ToString())}, the plate {addon->DepthLayer}) is in front of the portrait, waiting.");
                waitingSince = waited == 0 ? now : waited;
                Said = Lang.Of("Waiting for the message in front of your plate to go away...");
                if (now - waitingSince < MostWaitMs)
                    return;
                Plugin.Log.Information($"PlatePictures: {front} is still in front, copying anyway.");
                waitingSince = 0;
                while (front != null && front.StartsWith('_') && stayed.Add(front))
                    front = InFront(addon, from, to);
                somethingInFront = front != null;
            }
            covering.Clear();
            var manager = &addon->UldManager;
            for (var i = 0; i < manager->NodeListCount; i++)
            {
                var node = manager->NodeList[i];
                if (node == null || node->NodeId is < FirstInFront or >= Portrait || !node->IsVisible())
                    continue;
                var (start, end) = PlaceOf(node, addon->Scale);
                if (start.X < to.X && end.X > from.X && start.Y < to.Y && end.Y > from.Y)
                    AddWhole(node, 0);
            }
            Plugin.Log.Information($"PlatePictures: copying {size.X}x{size.Y} at {from.X},{from.Y}, scale {addon->Scale}, {covering.Count} pieces in front.");
            busy = true;
            copied = false;
            frames = 0;
            since = Environment.TickCount64;
            Said = Lang.Of("Copying...");
            wanted = (CharacterList.Current, new ImGuiViewportTextureArgs { ViewportId = view.ID, AutoUpdate = false, TakeBeforeImGuiRender = true, KeepTransparency = false, Uv0 = from / view.Size, Uv1 = to / view.Size });
        }
        catch (Exception ex)
        {
            covering.Clear();
            wanted = null;
            busy = false;
            Failed(ex);
        }
    }

    // The name of a window that shows something over this part of the screen, in front of the plate: a message, a tooltip, a question. Null: none.
    // Only reads. Windows of the same layer do not count, except those of the screen itself ("_"), which all messages are.
    private unsafe string? InFront(AtkUnitBase* plate, Vector2 from, Vector2 to)
    {
        ref var units = ref RaptureAtkUnitManager.Instance()->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < units.Count; i++)
        {
            var addon = units.Entries[i].Value;
            if (addon == null || addon == plate || !addon->IsVisible || !addon->IsReady || addon->RootNode == null || addon->DepthLayer < plate->DepthLayer)
                continue;
            var name = addon->NameString;
            if (name == PlateMenu || stayed.Contains(name) || Array.Exists(AlwaysThere, a => name.StartsWith(a, StringComparison.Ordinal)) || (addon->DepthLayer == plate->DepthLayer && !name.StartsWith('_')))
                continue;
            if (Shows(&addon->UldManager, addon->Scale, from, to, 0))
                return name;
        }
        return null;
    }

    private static unsafe bool Shows(AtkUldManager* manager, float scale, Vector2 from, Vector2 to, int depth)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || !node->IsVisible())
                continue;
            if ((ushort)node->Type >= 1000)
            {
                var part = NodeLab.ComponentOf(node);
                if (part != null && depth < 4 && Shows(&part->UldManager, scale, from, to, depth + 1))
                    return true;
                continue;
            }
            if (node->Type is not (NodeType.Image or NodeType.Text or NodeType.NineGrid or NodeType.Counter))
                continue;
            if (node->Type == NodeType.Text && ((AtkTextNode*)node)->NodeText.Length == 0)
                continue;
            var (start, end) = PlaceOf(node, scale);
            if (start.X < to.X && end.X > from.X && start.Y < to.Y && end.Y > from.Y && CanBeSeen(node))
                return true;
        }
        return false;
    }

    // It and all it is in are shown and not see-through (messages fade out).
    private static unsafe bool CanBeSeen(AtkResNode* node)
    {
        for (var steps = 0; node != null && steps < 40; node = node->ParentNode, steps++)
            if (!node->IsVisible() || node->Color.A == 0 || node->Alpha_2 == 0)
                return false;
        return true;
    }

    private static unsafe (Vector2 From, Vector2 To) PlaceOf(AtkResNode* node, float scale)
    {
        var from = new Vector2(MathF.Round(node->ScreenX), MathF.Round(node->ScreenY));
        return (from, from + new Vector2(MathF.Round(node->Width * scale), MathF.Round(node->Height * scale)));
    }

    // With all that is inside it: hiding only the outer piece leaves those.
    private unsafe void AddWhole(AtkResNode* node, int depth)
    {
        covering.Add((nint)node);
        var part = NodeLab.ComponentOf(node);
        if (part == null || depth >= 4)
            return;
        for (var i = 0; i < part->UldManager.NodeListCount; i++)
            if (part->UldManager.NodeList[i] != null)
                AddWhole(part->UldManager.NodeList[i], depth + 1);
    }

    // After the game's update and right before it draws the plate.
    private void OnDraw(AddonEvent type, AddonArgs args)
    {
        if (wanted == null && covering.Count == 0 && hidden.Count == 0)
            return;
        HidePieces();
        frames++;
    }

    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        covering.Clear();
        hidden.Clear(); // they are gone
    }

    // Hides those in "covering", and puts back the others that were hidden.
    private unsafe void HidePieces()
    {
        try
        {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Plate).Address;
            if (addon != null && addon->IsReady && (covering.Count > 0 || hidden.Count > 0))
                BagSkin.HideGamePieces(&addon->UldManager, covering, hidden, 0);
        }
        catch (Exception ex)
        {
            covering.Clear();
            if (!logged)
                Plugin.Log.Error(ex, "PlatePictures: hiding the pieces in front of the portrait failed.");
            logged = true;
        }
    }

    // Every frame, also while none of our windows is open.
    private void OnScreen()
    {
        while (toSay.TryDequeue(out var said))
            if (said.Error)
                Plugin.ChatGui.PrintError(said.Text, "N'yar'pit");
            else
                Plugin.ChatGui.Print(said.Text, "N'yar'pit");
        if (openedAt != 0)
            WaitForPortrait();
        if (waitingSince != 0)
            TryCopy();
        if (wanted is { } now && frames >= FramesHidden)
        {
            wanted = null;
            if (!somethingInFront && MessageCame())
            {
                covering.Clear();
                busy = false;
                waitingSince = Environment.TickCount64;
            }
            else
                _ = Save(now.Id, now.Part);
        }
        if (copied || (covering.Count > 0 && Environment.TickCount64 - since > MostMs))
        {
            copied = false;
            covering.Clear(); // the next OnDraw puts them back
        }
        if (wanted != null && Environment.TickCount64 - since > MostMs)
        {
            wanted = null;
            busy = false;
            Say("The plate was closed. Open it and try again.", true);
        }
    }

    // In the few frames since we looked.
    private unsafe bool MessageCame()
    {
        var addon = Window();
        var portrait = addon == null ? null : addon->GetNodeById(Portrait);
        if (portrait == null)
            return false;
        var (from, to) = PlaceOf(portrait, addon->Scale);
        return InFront(addon, from, to) != null;
    }

    private async Task Save(ulong id, ImGuiViewportTextureArgs part)
    {
        try
        {
            using var picture = await Plugin.TextureProvider.CreateFromImGuiViewportAsync(part, "N'yar'pit plate", stopping.Token).ConfigureAwait(false);
            copied = true;
            var png = Plugin.TextureReadback.GetSupportedImageEncoderInfos().First(e => e.Extensions.Any(x => x.Equals(".png", StringComparison.OrdinalIgnoreCase)));
            Directory.CreateDirectory(folder);
            await Plugin.TextureReadback.SaveToFileAsync(picture, png.ContainerGuid, FileOf(id), leaveWrapOpen: true, cancellationToken: stopping.Token).ConfigureAwait(false);
            saved[id] = true;
            Say(somethingInFront ? "Your plate has been updated, but something was in front of it. If you see it on the picture, choose Update plate again." : "Your plate has been updated.");
            Plugin.Log.Information($"PlatePictures: saved, {picture.Width}x{picture.Height}.");
            await Read(id).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
        finally
        {
            copied = true;
            busy = false;
        }
    }

    private async Task Read(ulong id)
    {
        IDalamudTextureWrap? picture = null;
        try
        {
            var file = FileOf(id);
            if (File.Exists(file))
                picture = await Plugin.TextureProvider.CreateFromImageAsync(await File.ReadAllBytesAsync(file, stopping.Token).ConfigureAwait(false), "N'yar'pit saved plate", stopping.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "PlatePictures: a saved plate could not be read.");
        }
        if (stopping.IsCancellationRequested)
            picture?.Dispose();
        else
            read.Enqueue((id, picture));
    }

    // Null: not saved, or not read yet.
    public IDalamudTextureWrap? Of(ulong id)
    {
        while (read.TryDequeue(out var done))
        {
            if (pictures.TryGetValue(done.Id, out var old))
                old?.Dispose();
            pictures[done.Id] = done.Picture;
        }
        if (pictures.TryGetValue(id, out var picture))
            return picture;
        pictures[id] = null;
        _ = Read(id);
        return null;
    }

    private void Failed(Exception ex)
    {
        Say("Saving the plate did not work, see /xllog.", true);
        Plugin.Log.Error(ex, "PlatePictures: copying the plate failed.");
    }
}
