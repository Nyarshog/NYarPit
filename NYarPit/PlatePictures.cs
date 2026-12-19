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
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// The portrait of the player's own adventurer plate per character, for a list on the title screen (not built yet: this is the test of the picture).
// The game has no picture of it, it draws it while the window is open: we copy that part of the screen, before Dalamud's windows are drawn
// on it. Another game window in front of the plate would be in it.
//
// What it writes to the game: Alpha_2 of the pieces in front of the portrait (the server, the X, decorations of the plate), for the few frames
// the copy takes. Put back after it, after a second at the latest, and when we stop.
public sealed class PlatePictures : IDisposable
{
    private const string Plate = "CharaCard";
    private const uint Portrait = 20, FirstInFront = 3; // pieces of the window: 3 to 19 are drawn in front of the portrait
    private const int FramesHidden = 3;                 // before the copy: by then the screen shows it
    private const int MostMs = 1000;

    private readonly HashSet<nint> covering = [], hidden = [];
    private (ulong Id, ImGuiViewportTextureArgs Part)? wanted;
    private int frames;
    private long since;
    private volatile bool copied;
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

    private string FileOf(ulong id) => Path.Combine(folder, $"{id:X16}.png");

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

    public bool CanCopy => !busy && OwnPlateOpen;

    public unsafe void Copy()
    {
        if (!CanCopy)
            return;
        try
        {
            var addon = Window();
            var portrait = addon->GetNodeById(Portrait);
            if (portrait == null || portrait->Width != 256 || portrait->Height != 420 || AgentCharaCard.Instance()->Data->PortraitTexture == null)
            {
                Said = "The portrait is not there yet. Try again in a moment.";
                return;
            }
            var view = ImGui.GetMainViewport();
            var (from, to) = PlaceOf(portrait, addon->Scale);
            var size = to - from;
            if (size.X < 50f || size.Y < 50f || from.X < 0f || from.Y < 0f || to.X > view.Size.X || to.Y > view.Size.Y)
            {
                Said = "The plate is not completely on the screen. Move it and try again.";
                return;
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
            Said = "Copying...";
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
        if (wanted is { } now && frames >= FramesHidden)
        {
            wanted = null;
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
            Said = "The plate was closed. Open it and try again.";
        }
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
            Said = $"Saved, {picture.Width}x{picture.Height}.";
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
        Said = "That did not work, see /xllog.";
        Plugin.Log.Error(ex, "PlatePictures: copying the plate failed.");
    }
}
