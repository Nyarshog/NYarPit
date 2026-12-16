using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Data.Files;
using LuminaClassJob = Lumina.Excel.Sheets.ClassJob;

namespace SamplePlugin;

// Saved in the settings file: never reorder, only add at the end.
public enum JobIconColor
{
    Custom = 0,
    Role = 1,
    Job = 2,
}

// Reskin > Icons: one row, our icons instead of the game's in one place.
[Serializable]
public class JobIconLook
{
    public bool Enabled { get; set; } = true;
    public JobIconColor ColorMode { get; set; } = JobIconColor.Role;
    public Vector4 Color { get; set; } = new(0.93f, 0.93f, 0.93f, 1f);

    public Vector4 ColorOf(uint job) => ColorMode switch
    {
        JobIconColor.Role => JobColors.Of(job, JobColorMode.Role) ?? Color,
        JobIconColor.Job => JobColors.Of(job, JobColorMode.Job) ?? Color,
        _ => Color,
    };
}

// Reskin > Icons. Job 1 = unit frames, Job 2 = hotbars, Job 3 = the class/job panel of the Character window.
[Serializable]
public class IconSkins
{
    public JobIconLook Job1 { get; set; } = new() { ColorMode = JobIconColor.Custom };
    public JobIconLook Job2 { get; set; } = new();
    public JobIconLook Job3 { get; set; } = new();
}

public readonly record struct JobPicture(uint Job, JobIconStyle Style, int Width, int Height, int Border, Vector4 Color);

// Our own job icons as textures, drawn in the background (JobSigns) and kept.
public sealed class JobIcons : IDisposable
{
    // The game's job icons, each + the job's row (checked in the game files, 2026-12-16).
    public const uint Plain = 62000, Framed = 62100, Nameplate = 62225, Gearset = 62800;
    private const int MostPictures = 400;

    private readonly Dictionary<uint, Task<JobSigns>> signs = [];
    private readonly Dictionary<JobPicture, Task<byte[]>> drawing = [];
    private readonly Dictionary<JobPicture, IDalamudTextureWrap?> pictures = []; // null: could not be made
    private readonly HashSet<uint> jobs = [];
    private bool logged;

    public JobIcons()
    {
        foreach (var row in Plugin.DataManager.GetExcelSheet<LuminaClassJob>())
            if (row.RowId != 0 && !row.Abbreviation.IsEmpty)
                jobs.Add(row.RowId);
        Plugin.Framework.Update += OnUpdate;
    }

    // Main thread, after everything that shows our icons (each piece holds its own share, so the order is not critical).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        drawing.Clear();
        Forget();
    }

    // 0: not a job icon.
    public uint JobOf(uint icon)
    {
        foreach (var first in new[] { Plain, Framed, Nameplate, Gearset })
            if (icon > first && jobs.Contains(icon - first))
                return icon - first;
        return 0;
    }

    // Null: not ready yet, or it cannot be made.
    public IDalamudTextureWrap? Get(JobPicture wanted)
    {
        if (pictures.TryGetValue(wanted, out var picture))
            return picture;
        if (!jobs.Contains(wanted.Job) || wanted.Width is < 4 or > 512 || wanted.Height is < 4 or > 512)
            return null;
        if (!drawing.TryGetValue(wanted, out var task))
        {
            if (!signs.TryGetValue(wanted.Job, out var sign))
                signs[wanted.Job] = sign = Task.Run(() => ReadSign(wanted.Job));
            drawing[wanted] = Task.Run(async () => (await sign.ConfigureAwait(false)).Draw(wanted.Style, wanted.Width, wanted.Height, wanted.Border, wanted.Color));
            return null;
        }
        if (!task.IsCompleted)
            return null;
        drawing.Remove(wanted);
        try
        {
            picture = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(wanted.Width, wanted.Height), task.GetAwaiter().GetResult(), "N'yar'pit job icon");
        }
        catch (Exception ex)
        {
            if (!logged)
                Plugin.Log.Error(ex, $"Job icon {wanted.Job} could not be made.");
            logged = true;
        }
        return pictures[wanted] = picture;
    }

    // Puts a picture on one of our pieces. False: nothing to show yet. Until a changed picture of the same job is ready, the
    // piece keeps the one it has.
    public bool Put(OwnPiece piece, ref JobPicture? shown, JobPicture wanted)
    {
        if (shown == wanted)
            return true;
        if (Get(wanted) is not { } picture)
            return shown is { } now && now.Job == wanted.Job && now.Style == wanted.Style && !pictures.ContainsKey(wanted);
        piece.LoadTexture(picture.CreateWrapSharingLowLevelResource());
        piece.TextureSize = new Vector2(wanted.Width, wanted.Height);
        shown = wanted;
        return true;
    }

    // A game picture's place in whole screen pixels: how far from its own corner and how large, in its own units, and the size
    // in pixels. Null: the game has not worked out its place yet.
    public static unsafe (Vector2 Corner, Vector2 Size, int Width, int Height)? PixelsOf(AtkResNode* node, Vector2 size)
    {
        var scale = new Vector2(node->Transform.M11, node->Transform.M22);
        if (!(scale.X > 0.1f && scale.X < 20f && scale.Y > 0.1f && scale.Y < 20f))
            return null;
        var screen = new Vector2(node->ScreenX, node->ScreenY);
        var from = new Vector2(MathF.Floor(screen.X + 0.02f), MathF.Floor(screen.Y + 0.02f));
        var to = new Vector2(MathF.Ceiling(screen.X + size.X * scale.X - 0.02f), MathF.Ceiling(screen.Y + size.Y * scale.Y - 0.02f));
        var pixels = to - from;
        return ((from - screen) / scale, pixels / scale, (int)pixels.X, (int)pixels.Y);
    }

    private static JobSigns ReadSign(uint job)
    {
        var path = $"ui/icon/062000/{Gearset + job:D6}_hr1.tex";
        var file = Plugin.DataManager.GetFile<TexFile>(path) ?? throw new InvalidOperationException($"{path} was not found.");
        return new JobSigns(file.ImageData, file.Header.Width, file.Header.Height);
    }

    // Dragging a color leaves many behind. Here, never while the settings window is drawing one.
    private void OnUpdate(IFramework framework)
    {
        if (pictures.Count > MostPictures)
            Forget();
        if (drawing.Count > MostPictures)
            drawing.Clear();
    }

    private void Forget()
    {
        foreach (var picture in pictures.Values)
            picture?.Dispose();
        pictures.Clear();
    }
}
