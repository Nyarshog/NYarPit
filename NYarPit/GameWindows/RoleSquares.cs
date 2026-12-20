using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using Lumina.Data.Files;

namespace NYarPit;

// Reskin > Icons > Roles: the places of a group in the Party Finder, in its list and in the window of one group. Also the
// roles of the party bonus, in the social window. Flat squares
// in our role colors; a taken place shows its job as a light sign on the color of its role, an open one the sign of the role.
// The check marks of taken places stay the game's, in front of ours.
//
// Which role a square is goes by the place of the game's picture in its file (LFG.tex, LFG2.tex; read in LFGDetail.uld and
// LFG.uld and measured, 2026-12-18). Anything else keeps the game's square.
// What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those ours replace, like BagSkin.
public sealed unsafe class RoleSquares : IDisposable
{
    private const string List = "LookingForGroup", Detail = "LookingForGroupDetail", Party = "PartyMemberList";
    private const string Signs = "ui/uld/LFG_hr1.tex", SquareSigns = "ui/uld/LFGSelectRole_hr1.tex";
    private const int SignSide = 28;
    private const int NewPiecesPerFrame = 40; // the list has eight per line
    private const int MostPictures = 200;

    private static readonly Vector4 Any = new(0.4f, 0.4f, 0.4f, 1f);

    // The colors of a square, from top to bottom.
    private readonly record struct Bands(Vector4 One, Vector4? Two = null, Vector4? Three = null);
    // Where a role's sign is in its file. OnSquare: in SquareSigns, where each is on a colored square.
    private readonly record struct SignAt(int U, int V, bool OnSquare = false);
    // Job and role sign: one of them, or none (0 and null).
    private readonly record struct Look(Bands Bands, uint Job, SignAt? Sign, int W, int H);
    private readonly record struct Found(nint Square, Vector2 Corner, Vector2 Size, Bands Bands, uint Job, SignAt? Sign, nint Other, nint Other2);

    private sealed class Entry
    {
        public required OwnPiece Piece;
        public Look? Shown;
    }

    private sealed class State
    {
        public readonly Dictionary<nint, Entry> Entries = [];
        public readonly HashSet<nint> Replaced = [], Hidden = [];
    }

    private readonly Plugin plugin;
    private readonly Dictionary<string, State> windows = new() { [List] = new(), [Detail] = new(), [Party] = new() };
    private readonly List<Found> found = []; // filled anew at every use
    private readonly Dictionary<SignAt, Task<JobSigns>> signs = [];
    private readonly Dictionary<Look, Task<byte[]>> drawing = [];
    private readonly Dictionary<Look, IDalamudTextureWrap> pictures = [];
    private readonly HashSet<string> loggedErrors = [];
    private string lastJobs = "";

    public RoleSquares(Plugin plugin)
    {
        this.plugin = plugin;
        foreach (var name in windows.Keys)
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
        drawing.Clear();
        ForgetPictures();
    }

    private static AtkUnitBase* Window(string name) => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("RoleSquares.OnUpdate");
        var config = plugin.Configuration;
        var on = Plugin.KamiReady && config.ReskinIcons is { Enabled: true, Roles: true };
        if (pictures.Count > MostPictures)
            ForgetPictures(); // each piece holds its own share
        foreach (var (name, state) in windows)
        {
            var addon = Window(name);
            if (addon == null)
                continue; // everything went in OnClosing
            if (!on || CopiedLines.Unsafe(addon))
            {
                PutBack(name, state);
                continue;
            }
            if (!addon->IsVisible || !addon->IsReady)
                continue;
            try
            {
                Update(addon, name, state);
            }
            catch (Exception ex)
            {
                LogOnce(ex, $"RoleSquares: {name} failed.");
                PutBack(name, state);
            }
        }
    }

    private void Update(AtkUnitBase* addon, string name, State state)
    {
        // All found before anything of ours is added: each new piece goes into the list we would be walking through.
        found.Clear();
        if (name == Detail)
            FindGroup(addon);
        else if (name == Party)
            FindBonus(addon);
        else
            FindLines(addon);
        state.Replaced.Clear();
        var seen = new HashSet<nint>();
        var left = NewPiecesPerFrame;
        foreach (var item in found)
        {
            var node = (AtkResNode*)item.Square;
            var parent = node->ParentNode;
            if (parent == null || PixelSpace.Of(parent) is not { } at)
                continue;
            if (state.Entries.TryGetValue(item.Square, out var entry) && entry.Piece.Gone)
            {
                state.Entries.Remove(item.Square);
                entry = null;
            }
            var (position, box, w, h) = BagSkin.Pixels(at.Screen, at.Scale, new Vector2(node->X, node->Y) + item.Corner, item.Size);
            var look = new Look(item.Bands, item.Job, item.Sign, w, h);
            if (entry == null || entry.Shown != look)
            {
                if (PictureOf(look) is not { } picture)
                    continue; // still being drawn: the game's, or hidden below
                if (entry == null)
                {
                    if (left-- <= 0)
                        continue;
                    state.Entries[item.Square] = entry = new Entry { Piece = OwnPieces.NewPiece() };
                    entry.Piece.IsVisible = false;
                    entry.Piece.AttachNode(node, NodePosition.AfterTarget);
                }
                entry.Piece.LoadTexture(picture.CreateWrapSharingLowLevelResource());
                entry.Piece.TextureSize = new Vector2(w, h);
                entry.Shown = look;
            }
            OwnPieces.Fit(entry.Piece, position, box, w, h);
            HotbarReskin.CopyColors(node, entry.Piece);
            entry.Piece.IsVisible = true;
            seen.Add(item.Square);
            foreach (var replaced in (ReadOnlySpan<nint>)[item.Square, item.Other, item.Other2])
                if (replaced != 0)
                    state.Replaced.Add(replaced);
        }
        foreach (var (square, entry) in state.Entries)
            if (!seen.Contains(square) && !entry.Piece.Gone)
                entry.Piece.IsVisible = false;
    }

    // ---------- What is in a window ----------

    // One group: six parties (an alliance has several) of eight places. In each: the square #9, the sign of an open place #8, the
    // job #6 and a frame #4 of a taken one, check marks #3 and #2. The jobs are the window's own values, eight per party from 96 on
    // (recorded 2026-12-18 for one party of seven, the jobs fit the roles of the squares; the other parties are assumed).
    private void FindGroup(AtkUnitBase* addon)
    {
        const uint firstNode = 44, nodesPerParty = 11;
        const int first = 96, parties = 6, places = 8;
        var jobs = MemberJobs(addon, first, parties * places);
        for (var i = 0; i < parties * places; i++)
        {
            var node = NodeLab.FindNode(&addon->UldManager, firstNode + nodesPerParty * (uint)(i / places) + (uint)(i % places));
            var part = NodeLab.ComponentOf(node);
            if (part == null || !SkinBoxes.IsShown(node))
                continue;
            var square = ImageIn(part, 9, 36);
            if (square == null || !square->IsVisible() || BandsOf(PlaceIn(square)) is not { } bands)
                continue;
            var sign = ImageIn(part, 8, 28);
            var icon = ImageIn(part, 6, 28);
            var frame = ImageIn(part, 4, 36);
            uint job = 0;
            SignAt? role = null;
            nint other = 0, other2 = 0;
            if (icon != null && icon->IsVisible())
            {
                // Job 1 switched off: the game's own icon stays, in front of our square.
                var number = first + i < addon->AtkValuesCount && addon->AtkValues != null && addon->AtkValues[first + i].Type is AtkValueType.Int or AtkValueType.UInt
                    ? (uint)Math.Max(0, addon->AtkValues[first + i].Int) : 0;
                if (plugin.JobIcons.Replacing(plugin.Configuration, number) is { } known && JobColors.Of(known.Job, JobColorMode.Role) is { } color)
                {
                    job = known.Job;
                    bands = new Bands(color);
                    other = (nint)icon;
                }
            }
            else if (frame != null && frame->IsVisible() && i < jobs.Length && JobColors.Of(jobs[i], JobColorMode.Role) is { } theirs && Fits(bands, theirs))
            {
                // Taken, but the game only shows the role.
                job = jobs[i];
                bands = new Bands(theirs);
                other = (nint)sign;
            }
            else if (sign != null && sign->IsVisible() && bands.Two == null && PlaceIn(sign) is { V: 108 or 136 } shown)
            {
                role = new SignAt(shown.U, shown.V);
                other = (nint)sign;
            }
            if (frame != null && frame->IsVisible())
                other2 = (nint)frame; // around every taken place
            found.Add(new Found((nint)square, new Vector2(3f), new Vector2(30f), bands, job, role, other, other2));
        }
    }

    // Some taken places show only a role (seen by the owner, 2026-12-18; why is not known). The game's own data of the group it
    // opened last has a job per place. Whether its order is that of the window is not known for sure, so it is only used when
    // every job the window does show is the same there. Empty: not to be trusted. Only reads.
    private uint[] MemberJobs(AtkUnitBase* addon, int first, int count)
    {
        var agent = AgentLookingForGroup.Instance();
        if (agent == null || addon->AtkValues == null)
            return [];
        var known = agent->LastViewedListing.Jobs;
        var jobs = new uint[Math.Min(count, known.Length)];
        int same = 0, different = 0;
        var shown = new uint[jobs.Length];
        for (var i = 0; i < jobs.Length; i++)
        {
            jobs[i] = known[i];
            if (first + i >= addon->AtkValuesCount || addon->AtkValues[first + i].Type is not (AtkValueType.Int or AtkValueType.UInt))
                continue;
            shown[i] = (uint)Math.Max(0, addon->AtkValues[first + i].Int);
            if (shown[i] is <= JobIcons.Plain or >= JobIcons.Framed)
                continue;
            if (shown[i] - JobIcons.Plain == jobs[i])
                same++;
            else
                different++;
        }
        // For the log: once per group, numbers of jobs only.
        var line = $"window {string.Join(' ', shown.Take(8))}, game's data {string.Join(' ', jobs.Take(8))}, same {same}, different {different}";
        if (line != lastJobs)
            Plugin.Log.Information($"RoleSquares: jobs of the group: {line}");
        lastJobs = line;
        return same > 0 && different == 0 ? jobs : [];
    }

    // Whether someone with this role color can be in a place with these colors.
    private static bool Fits(Bands bands, Vector4 role)
    {
        var wanted = role == JobColors.Tank || role == JobColors.Healer ? role : JobColors.Damage;
        return bands.One == Any || bands.One == wanted || bands.Two == wanted || bands.Three == wanted;
    }

    // The party page of the social window: the five roles that give a bonus (#18 to #22, in each the picture #3 in a group #2). The
    // game dims that group while the role is missing (seen 2026-12-18), and ours is in it.
    private void FindBonus(AtkUnitBase* addon)
    {
        for (var id = 18u; id <= 22; id++)
        {
            var node = NodeLab.FindNode(&addon->UldManager, id);
            var part = NodeLab.ComponentOf(node);
            var square = part == null || !SkinBoxes.IsShown(node) ? null : ImageIn(part, 3, 28);
            if (square == null || !square->IsVisible())
                continue;
            (Vector4 Color, SignAt Sign)? role = PlaceIn(square) switch
            {
                (0, 28) => (JobColors.Tank, new SignAt(0, 108)),
                (28, 28) => (JobColors.Healer, new SignAt(28, 108)),
                (0, 0) => (JobColors.Damage, new SignAt(0, 0, true)),
                (28, 0) => (JobColors.Ranged, new SignAt(28, 0, true)),
                (56, 0) => (JobColors.Caster, new SignAt(56, 0, true)),
                _ => null,
            };
            if (role is { } known)
                found.Add(new Found((nint)square, new Vector2(4f), new Vector2(20f), new Bands(known.Color), 0, known.Sign, 0, 0));
        }
    }

    // The list: eight small squares per line (#8 to #15, in each the square #5 and the check mark #3).
    private void FindLines(AtkUnitBase* addon)
    {
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            var list = NodeLab.ComponentOf(node);
            if (list == null || list->GetComponentType() is not (ComponentType.List or ComponentType.TreeList) || !SkinBoxes.IsShown(node))
                continue;
            for (var j = 0; j < list->UldManager.NodeListCount; j++)
            {
                var row = list->UldManager.NodeList[j];
                var line = NodeLab.ComponentOf(row);
                if (line == null || line->GetComponentType() != ComponentType.ListItemRenderer || !row->IsVisible())
                    continue;
                for (var id = 8u; id <= 15; id++)
                {
                    var place = NodeLab.FindNode(&line->UldManager, id);
                    var part = NodeLab.ComponentOf(place);
                    if (part == null || !place->IsVisible() || (place->ParentNode != null && !place->ParentNode->IsVisible()))
                        continue;
                    var square = NodeLab.FindNode(&part->UldManager, 5);
                    if (square == null || square->Type != NodeType.Image || square->Width != 16 || square->Height != 20 || !square->IsVisible()
                        || SmallBandsOf(PlaceIn(square)) is not { } bands)
                        continue;
                    // They are 14 apart and the visible part of the game's picture is 12 wide.
                    found.Add(new Found((nint)square, new Vector2(2f, 2f), new Vector2(12f, 16f), bands, 0, null, 0, 0));
                }
            }
        }
    }

    private static AtkResNode* ImageIn(AtkComponentBase* part, uint id, int side)
    {
        var node = NodeLab.FindNode(&part->UldManager, id);
        return node != null && node->Type == NodeType.Image && node->Width == side && node->Height == side ? node : null;
    }

    // Where the picture an image shows is in its file. Only numbers are read, not the texture.
    private static (int U, int V) PlaceIn(AtkResNode* node)
    {
        var image = (AtkImageNode*)node;
        if (image->PartsList == null || image->PartsList->Parts == null || image->PartId >= image->PartsList->PartCount)
            return (-1, -1);
        var shown = image->PartsList->Parts[image->PartId];
        return (shown.U, shown.V);
    }

    private static Bands? BandsOf((int U, int V) place) => place switch
    {
        (0, 8) => new Bands(JobColors.Tank),
        (36, 8) => new Bands(JobColors.Healer),
        (0, 44) => new Bands(JobColors.Damage),
        (36, 44) => new Bands(Any),
        (56, 136) => new Bands(JobColors.Tank, JobColors.Healer),
        (0, 172) => new Bands(JobColors.Tank, JobColors.Damage),
        (36, 172) => new Bands(JobColors.Healer, JobColors.Damage),
        (72, 172) => new Bands(JobColors.Tank, JobColors.Healer, JobColors.Damage),
        _ => null,
    };

    private static Bands? SmallBandsOf((int U, int V) place) => place switch
    {
        (0, 0) => new Bands(JobColors.Tank),
        (0, 20) => new Bands(JobColors.Healer),
        (16, 0) => new Bands(JobColors.Damage),
        (16, 20) => new Bands(Any),
        (32, 0) => new Bands(JobColors.Tank, JobColors.Damage),
        (48, 0) => new Bands(JobColors.Healer, JobColors.Damage),
        (32, 20) => new Bands(JobColors.Tank, JobColors.Healer),
        (48, 20) => new Bands(JobColors.Tank, JobColors.Healer, JobColors.Damage),
        _ => null,
    };

    // ---------- Pictures ----------

    // Null: not ready yet, or it cannot be made.
    private IDalamudTextureWrap? PictureOf(Look look)
    {
        if (pictures.TryGetValue(look, out var picture))
            return picture;
        if (look.Job != 0) // the same pictures as everywhere, kept there
            return plugin.JobIcons.Get(new JobPicture(look.Job, JobIconStyle.ColorSquare, look.W, look.H, 1, look.Bands.One));
        if (!drawing.TryGetValue(look, out var task))
        {
            if (look.Sign is { } place)
            {
                if (!signs.TryGetValue(place, out var sign))
                    signs[place] = sign = Task.Run(() => ReadSign(place));
                drawing[look] = Task.Run(() => sign.GetAwaiter().GetResult().Draw(JobIconStyle.ColorSquare, look.W, look.H, 1, look.Bands.One));
                return null;
            }
            drawing[look] = task = Task.FromResult(DrawBands(look.Bands, look.W, look.H));
        }
        if (!task.IsCompleted)
            return null;
        if (task.IsFaulted)
        {
            LogOnce(task.Exception!, "RoleSquares: a square could not be drawn.");
            return null;
        }
        drawing.Remove(look);
        return pictures[look] = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(look.W, look.H), task.Result, "N'yar'pit role square");
    }

    private static JobSigns ReadSign(SignAt place)
    {
        const int side = SignSide * 2, around = 10;
        var name = place.OnSquare ? SquareSigns : Signs;
        var file = Plugin.DataManager.GetFile<TexFile>(name) ?? throw new InvalidOperationException($"{name} not found");
        var one = new byte[side * side * 4];
        for (var y = 0; y < side; y++)
            Array.Copy(file.ImageData, ((place.V * 2 + y) * file.Header.Width + place.U * 2) * 4, one, y * side * 4, side * 4);
        // The squares are red: how green a pixel is tells the sign from them. Tried outside the game (2026-12-18).
        for (var i = 0; place.OnSquare && i < side * side; i++)
        {
            var inside = i % side is >= around and < side - around && i / side is >= around and < side - around;
            one[i * 4] = one[i * 4 + 1] = one[i * 4 + 2] = inside ? (byte)(one[i * 4 + 1] * 0.72f) : (byte)0;
            one[i * 4 + 3] = 255;
        }
        return JobSigns.FromLight(one, side, side);
    }

    // 4 bytes per pixel: red, green, blue, alpha. One dark pixel around it.
    private static byte[] DrawBands(Bands bands, int w, int h)
    {
        Vector4[] colors = bands.Three is { } three ? [bands.One, bands.Two!.Value, three] : bands.Two is { } two ? [bands.One, two] : [bands.One];
        var result = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var edge = x == 0 || y == 0 || x == w - 1 || y == h - 1;
                var color = colors[Math.Clamp((y - 1) * colors.Length / Math.Max(1, h - 2), 0, colors.Length - 1)] * 255f;
                var at = (y * w + x) * 4;
                result[at] = edge ? JobSigns.BorderShade : (byte)color.X;
                result[at + 1] = edge ? JobSigns.BorderShade : (byte)color.Y;
                result[at + 2] = edge ? JobSigns.BorderShade : (byte)color.Z;
                result[at + 3] = 255;
            }
        }
        return result;
    }

    private void ForgetPictures()
    {
        foreach (var picture in pictures.Values)
            picture.Dispose();
        pictures.Clear();
    }

    // ---------- The game's pieces ----------

    // After the game's update (which works out Alpha_2 again) and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("RoleSquares.OnWindow");
        if (!windows.TryGetValue(args.AddonName, out var state) || (state.Replaced.Count == 0 && state.Hidden.Count == 0))
            return;
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (!FadingWindows.MayBeDrawn(addon))
                return;
            BagSkin.HideGamePieces(&addon->UldManager, state.Replaced, state.Hidden, 0);
            state.Hidden.IntersectWith(state.Replaced); // forget those that no longer exist
        }
        catch (Exception ex)
        {
            LogOnce(ex, "RoleSquares: hiding the game's pieces failed.");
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
            LogOnce(ex, "RoleSquares: putting the game's pieces back failed.");
        }
        state.Hidden.Clear();
        RemoveAll(state);
    }

    private void RemoveAll(State state)
    {
        foreach (var entry in state.Entries.Values)
        {
            try
            {
                if (!entry.Piece.Gone)
                    entry.Piece.Dispose();
            }
            catch (Exception ex)
            {
                LogOnce(ex, "RoleSquares: removing a piece failed.");
            }
        }
        state.Entries.Clear();
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
