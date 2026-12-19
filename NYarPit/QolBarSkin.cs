using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Data.Files;

namespace NYarPit;

// Reskin > Hotbar > QoL Bar: the plugin QoL Bar draws its own buttons, with the frame and the hover brackets cut out of the
// game's picture of them. Before it loads a picture it asks Dalamud whether a plugin replaces it (that is how Penumbra mods
// reach it): we answer with our own copy of that picture, with our border and brackets painted in. Nothing in the game or in
// QoL Bar is changed. It asks only once, so after a change it has to be stopped and started again.
public sealed class QolBarSkin : IDisposable
{
    // Exactly as QoL Bar asks for it (the sharp version, its "Use HR icons" option). Others may ask for it too and get the same.
    private const string GamePath = "ui/uld/icona_frame_hr1.tex";
    private const string GivenKey = "NYarPit.QolBarFrame";
    private static readonly string[] Names = ["WayneQoLBar", "QoLBar"]; // the version in use now, and the original

    // In the pixels of the picture (2 per unit).
    private const int FrameLeft = 2, FrameTop = 0, FrameSide = 92; // what QoL Bar cuts out as the frame
    private const int IconLeft = 8, IconTop = 6, IconSide = 80;    // where the icon is inside it
    private const int BracketsLeft = 480, BracketsTop = 0, BracketsSide = HotbarPicture.BracketsSide, SkinBracketsLeft = HotbarPicture.BracketsLeft;

    private const int SettleMs = 500;        // no new picture while a color is still being dragged
    private const int StartCheckMs = 8000;   // after logging in: by then QoL Bar has drawn its bars
    private const int StopMs = 8000, AfterStopMs = 1500;

    private readonly record struct Look(int Border, Vector4 BorderColor, bool Slots, bool Brackets, Vector4 BracketsColor);

    private readonly Plugin plugin;
    private readonly string folder;
    private Look? made;                  // the look of the picture on disk
    private Look? wanted;
    private long wantedSince, loggedInSince, stoppingSince, stoppedSince;
    private bool startChecked, refreshWanted;
    private string? stopping;            // the plugin we are restarting
    private volatile string file = "";   // what we answer, "" = nothing. Read by QoL Bar's own threads.

    public QolBarSkin(Plugin plugin)
    {
        this.plugin = plugin;
        folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "textures");
        Update();
        Plugin.TextureSubstitution.InterceptTexDataLoad += OnTextureAsked;
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.TextureSubstitution.InterceptTexDataLoad -= OnTextureAsked;
        if (stopping != null)
            StartAgain();
    }

    public bool Busy => stopping != null;
    public bool Found => Running() != null || Busy;
    // QoL Bar still shows another look than the one picked here.
    public bool Outdated => Found && !Busy && Given != file;

    // What QoL Bar got last since the game started. Kept by the program itself, so it survives a reload of our plugin.
    private static string Given
    {
        get => AppDomain.CurrentDomain.GetData(GivenKey) as string ?? "";
        set => AppDomain.CurrentDomain.SetData(GivenKey, value);
    }

    // The button: as soon as the picture is ready and the character is not busy.
    public void Refresh() => refreshWanted = true;

    private static IExposedPlugin? Running() => Plugin.PluginInterface.InstalledPlugins.FirstOrDefault(p => p.IsLoaded && Names.Contains(p.InternalName));

    // Called from other plugins' threads: only hands out the name.
    private void OnTextureAsked(string path, ref string? replacementPath)
    {
        if (path != GamePath)
            return;
        var answer = file;
        Given = answer;
        if (answer != "")
            replacementPath = answer;
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("QolBarSkin.OnUpdate");
        try
        {
            if (stopping != null)
            {
                Restarting();
                return;
            }
            var now = Environment.TickCount64;
            var look = LookNow();
            if (look != wanted)
                (wanted, wantedSince) = (look, now);
            if (wanted != made)
            {
                if (now - wantedSince < SettleMs)
                    return;
                refreshWanted |= (wanted == null) != (made == null); // switched on or off, here or with the whole module
                Update();
            }

            // QoL Bar may have started before us, with the game's frame: then once more, by itself.
            if (!Plugin.ClientState.IsLoggedIn)
                loggedInSince = 0;
            else if (loggedInSince == 0)
                loggedInSince = now;
            else if (!startChecked && now - loggedInSince > StartCheckMs)
            {
                startChecked = true;
                refreshWanted |= Given == "" && file != "";
            }

            if (!refreshWanted)
                return;
            if (!Outdated)
                refreshWanted = false;
            else if (!plugin.UiReloader.Busy && UiReloader.GameBlocked() == null)
            {
                refreshWanted = false;
                Stop();
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "QolBarSkin: failed.");
            made = wanted; // not again every frame
            refreshWanted = false;
        }
    }

    private Look? LookNow()
    {
        var config = plugin.Configuration;
        var choice = config.ReskinQolBar;
        if (!config.HotbarLooksEnabled || !choice.Enabled || config.ReskinSlotPresets.Count == 0)
            return null;
        var skin = config.ReskinSlotPresets.Find(p => p.Id == choice.PresetId) ?? config.ReskinSlotPresets[0];
        return new Look(skin.BorderWidth, skin.BorderColor, skin.Slots, skin.Brackets, skin.BracketsColor);
    }

    // ---------- The picture ----------

    private void Update()
    {
        var look = LookNow();
        wanted = made = look;
        if (look is not { } now)
        {
            file = "";
            return;
        }
        try
        {
            // The game's own file, also when a mod replaces it.
            var sheet = Plugin.DataManager.GetFile<TexFile>(GamePath) ?? throw new InvalidOperationException("The game's frame picture was not found.");
            var (skin, skinWidth) = (HotbarPicture.Draw(), HotbarPicture.Width);
            var pixels = (byte[])sheet.ImageData.Clone();
            if (now.Slots)
                PaintFrame(pixels, sheet.Header.Width, now.Border, now.BorderColor);
            if (now.Brackets)
                PaintBrackets(pixels, sheet.Header.Width, skin, skinWidth, now.BracketsColor);

            Directory.CreateDirectory(folder);
            // Another look = another name, so nothing keeps an old picture under the same name.
            var bytes = ToTex(pixels, sheet.Header.Width, sheet.Header.Height);
            var name = Path.Combine(folder, $"frame_{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..12]}.tex");
            if (!File.Exists(name))
                File.WriteAllBytes(name, bytes);
            file = name;
            foreach (var old in Directory.GetFiles(folder, "frame_*.tex").Where(f => f != name))
                File.Delete(old);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "QolBarSkin: making the picture failed.");
        }
    }

    // pixels: 4 bytes each (blue, green, red, alpha). Only a border, just outside the icon: QoL Bar draws the frame over the icon.
    public static void PaintFrame(byte[] pixels, int width, int border, Vector4 color)
    {
        var thick = Math.Clamp(border, 1, 3) * 2; // there is room for 3
        for (var y = 0; y < FrameSide; y++)
        {
            for (var x = 0; x < FrameSide; x++)
            {
                int px = FrameLeft + x, py = FrameTop + y;
                var inIcon = px >= IconLeft && px < IconLeft + IconSide && py >= IconTop && py < IconTop + IconSide;
                var inBorder = px >= IconLeft - thick && px < IconLeft + IconSide + thick && py >= IconTop - thick && py < IconTop + IconSide + thick;
                Set(pixels, (py * width + px) * 4, inBorder && !inIcon ? color : default);
            }
        }
    }

    public static void PaintBrackets(byte[] pixels, int width, byte[] skin, int skinWidth, Vector4 color)
    {
        for (var y = 0; y < BracketsSide; y++)
        {
            for (var x = 0; x < BracketsSide; x++)
            {
                var from = (y * skinWidth + SkinBracketsLeft + x) * 4;
                Set(pixels, ((BracketsTop + y) * width + BracketsLeft + x) * 4,
                    new Vector4(skin[from + 2], skin[from + 1], skin[from], skin[from + 3]) / 255f * color);
            }
        }
    }

    private static void Set(byte[] pixels, int at, Vector4 color)
    {
        color = Vector4.Clamp(color, Vector4.Zero, Vector4.One) * 255f;
        pixels[at] = (byte)MathF.Round(color.Z);
        pixels[at + 1] = (byte)MathF.Round(color.Y);
        pixels[at + 2] = (byte)MathF.Round(color.X);
        pixels[at + 3] = (byte)MathF.Round(color.W);
    }

    // The game's picture format: 80 bytes of facts, then the pixels.
    public static byte[] ToTex(byte[] pixels, int width, int height)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(0x00800000u); // a flat picture
            writer.Write(0x1450u);     // blue, green, red, alpha, one byte each
            writer.Write((ushort)width);
            writer.Write((ushort)height);
            writer.Write((ushort)1);
            writer.Write((byte)1);     // one size only
            writer.Write((byte)1);
            for (var i = 0; i < 3; i++)
                writer.Write(0u);
            writer.Write(80u);         // where the pixels start
            for (var i = 1; i < 13; i++)
                writer.Write(0u);
            writer.Write(pixels, 0, width * height * 4);
        }
        return stream.ToArray();
    }

    // ---------- Restarting QoL Bar ----------

    private void Stop()
    {
        // "temp": whatever happens, QoL Bar is back to normal at the next game start.
        if (Running() is not { } qolBar || !Plugin.CommandManager.ProcessCommand($"/xldisableplugintemp \"{qolBar.InternalName}\""))
            return;
        stopping = qolBar.InternalName;
        stoppingSince = Environment.TickCount64;
        stoppedSince = 0;
        Plugin.Log.Information($"QolBarSkin: restarting {stopping} for its new frame.");
    }

    private void Restarting()
    {
        var now = Environment.TickCount64;
        if (Running() != null)
        {
            if (now - stoppingSince > StopMs)
            {
                Plugin.Log.Warning($"QolBarSkin: {stopping} did not stop.");
                StartAgain();
            }
            return;
        }
        if (stoppedSince == 0)
            stoppedSince = now;
        if (now - stoppedSince >= AfterStopMs) // it may still be cleaning up
            StartAgain();
    }

    private void StartAgain()
    {
        var name = stopping;
        stopping = null;
        try
        {
            Plugin.CommandManager.ProcessCommand($"/xlenableplugintemp \"{name}\"");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, $"QolBarSkin: could not start {name} again.");
        }
    }
}
