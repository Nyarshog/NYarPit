using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// A picture of the player's own adventurer plate per character, for a list on the title screen (not built yet: this is the test of the picture).
// The game has no picture of a plate, it draws it while the window is open: we copy that part of the screen, before Dalamud's windows are drawn
// on it. Another game window in front of the plate would be in it. Only reads the game. Everything here is called while drawing our windows.
public sealed class PlatePictures : IDisposable
{
    private const string Plate = "CharaCard";

    private readonly string folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "plates");
    private readonly Dictionary<ulong, IDalamudTextureWrap?> pictures = []; // null: none, or still being read
    private readonly ConcurrentQueue<(ulong Id, IDalamudTextureWrap? Picture)> read = new();
    private readonly CancellationTokenSource stopping = new();
    private volatile bool busy;

    public string Said { get; private set; } = ""; // how the last copy went

    public void Dispose()
    {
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
            var root = addon->RootNode;
            var view = ImGui.GetMainViewport();
            var from = new Vector2(MathF.Round(root->ScreenX), MathF.Round(root->ScreenY));
            var size = new Vector2(MathF.Round(root->Width * addon->Scale), MathF.Round(root->Height * addon->Scale));
            var to = from + size;
            if (size.X < 50f || size.Y < 50f || from.X < 0f || from.Y < 0f || to.X > view.Size.X || to.Y > view.Size.Y)
            {
                Said = "The plate is not completely on the screen. Move it and try again.";
                return;
            }
            Plugin.Log.Information($"PlatePictures: copying {size.X}x{size.Y} at {from.X},{from.Y}, scale {addon->Scale}, portrait drawn {AgentCharaCard.Instance()->Data->PortraitTexture != null}.");
            busy = true;
            Said = "Copying...";
            var part = new ImGuiViewportTextureArgs { ViewportId = view.ID, AutoUpdate = false, TakeBeforeImGuiRender = true, KeepTransparency = false, Uv0 = from / view.Size, Uv1 = to / view.Size };
            _ = Save(CharacterList.Current, part);
        }
        catch (Exception ex)
        {
            busy = false;
            Failed(ex);
        }
    }

    private async Task Save(ulong id, ImGuiViewportTextureArgs part)
    {
        try
        {
            using var picture = await Plugin.TextureProvider.CreateFromImGuiViewportAsync(part, "N'yar'pit plate", stopping.Token).ConfigureAwait(false);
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
