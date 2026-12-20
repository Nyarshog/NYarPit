using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using static NYarPit.OwnPieces;

namespace NYarPit;

// Reskin > Misc. > XP Bar. All sizes in screen pixels.
[Serializable]
public class XpBarLook
{
    public bool Enabled { get; set; } = true;
    public bool HideAtMaxLevel { get; set; } = false;
    // Place of the anchor, from the middle of the screen. The corner or side it is at stays when the size changes.
    public bool PlaceFilled { get; set; } = false; // false: starts from the game's bar
    public UnitTextPlace Anchor { get; set; } = UnitTextPlace.Center;
    public int X { get; set; } = 0;
    public int Y { get; set; } = 500;
    public int Width { get; set; } = 480; // with the border
    public int Height { get; set; } = 16;
    public int Border { get; set; } = 1;
    public int ShadePercent { get; set; } = 100;
    public Vector4 FillColor { get; set; } = new(0.9f, 0.65f, 0.2f, 1f);
    public Vector4 RestedColor { get; set; } = new(0.25f, 0.55f, 0.85f, 0.7f);
    public Vector4 MaxColor { get; set; } = new(0.45f, 0.45f, 0.45f, 1f);
    public Vector4 BackColor { get; set; } = DefaultColors.Back;
    public Vector4 BorderColor { get; set; } = new(0f, 0f, 0f, 1f);
    public bool ShowJob { get; set; } = true;
    public bool ShowJobIcon { get; set; } = true;
    public bool ShowPercent { get; set; } = true;
    public int Decimals { get; set; } = 1;
    public bool ShowAmount { get; set; } = true;
    public CurrencySeparator Separator { get; set; } = CurrencySeparator.Apostrophes;
    public bool ShowRested { get; set; } = true;
    public bool ShowChain { get; set; } = true;
    public bool ShowSigns { get; set; } = true;
    public Vector4 SignColor { get; set; } = new(1f, 0.85f, 0.5f, 1f);
    public int TextY { get; set; } = 0;
    public NameplateText Text { get; set; } = new() { Size = 9, Font = NameplateFont.Overpass };

    public const int MostWide = 4000, MostHigh = 200;

    public Vector2 Size() => new(Math.Clamp(Width, 20, MostWide), Math.Clamp(Height, 4, MostHigh));

    private Vector2 AnchorPart() => (MinimapLook.Direction(Anchor) + Vector2.One) / 2f;

    // Top left corner, from the middle of the screen. Whole pixels.
    public Vector2 Corner()
    {
        var corner = new Vector2(X, Y) - AnchorPart() * Size();
        return new Vector2(MinimapLook.Whole(corner.X), MinimapLook.Whole(corner.Y));
    }

    // Another anchor: nothing moves on screen.
    public void SetAnchor(UnitTextPlace anchor)
    {
        var corner = Corner();
        Anchor = anchor;
        PutCorner(corner);
    }

    public void PutCorner(Vector2 corner)
    {
        var place = corner + AnchorPart() * Size();
        X = (int)MathF.Floor(place.X + 0.501f);
        Y = (int)MathF.Floor(place.Y + 0.501f);
    }
}

// What the bar shows. Max: no more experience to gain. InRestArea, Swords: the game's two small signs beside its bar.
public readonly record struct XpValues(uint JobId, string Job, int Level, uint Now, uint Needed, uint Rested, bool Max, bool InRestArea, bool Swords, string Chain);

// Reskin > Misc. > XP Bar: our own bar in KamiToolKit's overlay window, like the limit break. Edit HUD has no hold on it.
// The numbers are those of the game's own bar (window "_Exp"), which GameFramesHider hides by alpha while ours works. Reading only.
// Everything runs on the game's main thread.
public sealed unsafe class XpBar : IDisposable
{
    private const string Window = "_Exp";
    private static readonly string[] WindowNames = ["NamePlate", "KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private const int MostTexts = 3;

    private sealed class Bar
    {
        public readonly OwnPiece Border = NewPiece(), Back = NewPiece(), Rested = NewPiece(), Fill = NewPiece(), Moon = NewPiece(), Swords = NewPiece();
        public readonly OwnPiece Job = NewPiece();
        public readonly OwnIcon GameJob = new() { IsVisible = false };
        public JobPicture? JobShown;
        public readonly OwnText Left = NewText(), Middle = NewText(), Right = NewText();
        public (int Height, int Percent) Shade, RestedShade;
        public (int Side, Vector4 Color)? MoonShown, SwordsShown;
        public OwnPiece[] Pieces => [Border, Back, Rested, Fill, Moon, Swords, Job];
        public OwnText[] Texts => [Left, Middle, Right];
        public bool AnyGone => GameJob.Gone || Array.Exists(Pieces, p => p.Gone) || Array.Exists(Texts, t => t.AnyGone);
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly Dictionary<uint, string> jobs = [];
    private TrackerNode? node;
    private Bar? bar;
    private bool running, logged, noted;

    // Not settings: off again after a reload. Unlocked: shows made-up numbers, and TrackerMover lets it be dragged.
    public bool Test;
    public bool Unlocked;

    public XpBar(Plugin plugin)
    {
        this.plugin = plugin;
        // Registered before KamiToolKit's own listeners (made later), so our pieces are gone before the windows are.
        foreach (var name in WindowNames)
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnWindowsClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindowsClosing);
        Remove();
        texts.Dispose();
    }

    // Never while ours has a problem.
    public bool ReplacesGame => running;
    public bool IsShown => node is { IsVisible: true };

    private void OnWindowsClosing(AddonEvent type, AddonArgs args) => Remove();

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("XpBar.OnUpdate");
        var config = plugin.Configuration;
        if (!config.ReskinEnabled || !config.ReskinXpBar.Enabled || plugin.OverlayWindows.Failed || !Plugin.KamiReady || Plugin.ObjectTable.LocalPlayer == null)
        {
            Remove();
            return;
        }
        try
        {
            if (bar is { AnyGone: true })
                Remove();
            texts.NewFrame(MostTexts);
            Show(config.ReskinXpBar);
            running = true;
        }
        catch (Exception ex)
        {
            if (!logged)
                Plugin.Log.Error(ex, "XP bar failed.");
            logged = true;
            Remove(); // the game's comes back
        }
    }

    private XpValues? Read()
    {
        var addon = (AddonExp*)Plugin.GameGui.GetAddonByName(Window).Address;
        var agent = AgentHUD.Instance();
        if (agent == null)
            return null;
        var loaded = addon != null && addon->AtkUnitBase.IsReady;
        var (now, needed, rested) = loaded ? (addon->CurrentExp, addon->RequiredExp, addon->RestedExp) : (agent->ExpCurrentExperience, agent->ExpNeededExperience, agent->ExpRestedExperience);
        // These have levels of their own. Elsewhere the content level is filled in too (100 at level 100).
        var special = (agent->ExpFlags & (AgentHudExpFlag.InEureka | AgentHudExpFlag.InOccultCrescent)) != 0;
        var level = special ? agent->ExpContentLevel : agent->ExpLevel;
        // At the highest level the game says 0 of 29 million. Anything above 0 there would be something else that counts (Bozja?).
        var max = needed == 0 || (!special && now == 0 && (agent->ExpFlags & AgentHudExpFlag.MaxLevel) != 0);
        var chain = "";
        bool moon = false, swords = false;
        if (loaded)
        {
            moon = addon->MoonIconNode != null && addon->MoonIconNode->AtkResNode.IsVisible();
            swords = addon->SwordsIconNode != null && addon->SwordsIconNode->AtkResNode.IsVisible();
            if (addon->ChainTextNode != null && addon->ChainTextNode->AtkResNode.IsVisible())
                chain = Dalamud.Game.Text.SeStringHandling.SeString.Parse(addon->ChainTextNode->NodeText.AsSpan()).TextValue.Trim();
        }
        if (!noted && loaded)
        {
            noted = true;
            Plugin.Log.Information($"XpBar: window {addon->CurrentExp}/{addon->RequiredExp} rested {addon->RestedExp} job {addon->ClassJob}, agent {agent->ExpCurrentExperience}/{agent->ExpNeededExperience} rested {agent->ExpRestedExperience} job {agent->ExpClassJobId} level {agent->ExpLevel} content level {agent->ExpContentLevel} flags {(int)agent->ExpFlags}, moon {moon} swords {swords} chain \"{chain}\"");
        }
        return new XpValues(agent->ExpClassJobId, JobOf(agent->ExpClassJobId), level, now, needed, rested, max, moon, swords, chain);
    }

    private string JobOf(uint id)
    {
        if (!jobs.TryGetValue(id, out var name))
            jobs[id] = name = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().GetRowOrDefault(id)?.Name.ExtractText() ?? "");
        return name;
    }

    private void Show(XpBarLook look)
    {
        if (!look.PlaceFilled)
            FillPlace(look);
        var values = Test || Unlocked ? new XpValues(24, JobOf(24), 84, 6_240_000, 10_000_000, 2_000_000, false, true, false, "") : Read();
        if (values is not { } v || (v.Max && look.HideAtMaxLevel))
        {
            if (node != null)
                node.IsVisible = false;
            return;
        }

        var size = look.Size();
        if (node == null)
        {
            node = new TrackerNode(OverlayLayer.BehindUserInterface) { Size = size };
            plugin.OverlayWindows.Add(node);
        }
        var place = Trackers.ScreenMiddle + look.Corner();
        if (node.Position != place)
            node.Position = place;
        if (node.Size != size)
            node.Size = size;
        node.IsVisible = true;

        // Attached as soon as KamiToolKit's window is ready.
        var native = (AtkResNode*)node.Node;
        if (native == null || native->ParentNode == null)
            return;
        if (bar == null)
            Make(node);
        Layout(bar!, look, v, size);
    }

    private void Make(TrackerNode holder)
    {
        bar = new Bar(); // first, so it is cleaned up if attaching fails
        foreach (var piece in bar.Pieces)
        {
            piece.IsVisible = false;
            piece.AttachNode(holder);
        }
        bar.GameJob.AttachNode(holder);
        foreach (var text in bar.Texts)
        {
            text.KeepsOld = true;
            text.AttachNode(holder);
        }
    }

    // Once: in the middle of the game's bar and as wide, as soon as that one shows.
    private void FillPlace(XpBarLook look)
    {
        var addon = (AddonExp*)Plugin.GameGui.GetAddonByName(Window).Address;
        if (addon == null || !addon->AtkUnitBase.IsReady || !addon->AtkUnitBase.IsVisible || addon->ExperienceBarComponent == null)
            return;
        var gauge = (AtkResNode*)addon->ExperienceBarComponent->AtkComponentBase.OwnerNode;
        if (gauge == null || !(gauge->Transform.M11 is > 0.1f and < 10f))
            return;
        var size = new Vector2(gauge->Width, gauge->Height) * gauge->Transform.M11;
        look.Width = Math.Clamp((int)MathF.Round(size.X), 20, XpBarLook.MostWide);
        look.PutCorner(new Vector2(gauge->ScreenX, gauge->ScreenY) + size / 2f - look.Size() / 2f - Trackers.ScreenMiddle);
        look.PlaceFilled = true;
        plugin.Configuration.Save();
    }

    private void Layout(Bar bar, XpBarLook look, XpValues v, Vector2 size)
    {
        var border = Math.Clamp(look.Border, 0, (int)(MathF.Min(size.X, size.Y) / 2f) - 1);
        var inside = new Vector4(border, border, size.X - 2 * border, size.Y - 2 * border);
        Look(bar.Border, Vector2.Zero, size, 1f, look.BorderColor);
        bar.Border.IsVisible = border > 0;
        Look(bar.Back, new Vector2(inside.X, inside.Y), new Vector2(inside.Z, inside.W), 1f, look.BackColor);
        bar.Back.IsVisible = true;
        var part = PartOf(v);
        // Behind the other: only what sticks out shows.
        bar.RestedShade = UnitFrames.Fill(bar.Rested, inside, v.Max || v.Rested == 0 ? 0f : MathF.Min(1f, part + (float)v.Rested / v.Needed), look.RestedColor, look.ShadePercent, true, bar.RestedShade);
        bar.Shade = UnitFrames.Fill(bar.Fill, inside, part, v.Max ? look.MaxColor : look.FillColor, look.ShadePercent, true, bar.Shade);

        // As tall as the bar, but not much larger or smaller than the letters. It goes up and down with them.
        var icon = 0;
        if (look.ShowJobIcon && v.JobId != 0)
        {
            var letters = Math.Clamp(look.Text.Size, 6, 64);
            icon = Math.Clamp((int)inside.W, (int)(letters * 1.6f), (int)(letters * 2.4f));
            if (icon % 2 != (int)size.Y % 2)
                icon--; // exactly in the middle
        }
        ShowJob(bar, icon == 0 ? 0 : v.JobId, new Vector2(border + look.Text.Inset, ((int)size.Y - icon) / 2 + look.TextY), icon);
        Write(bar.Left, look.ShowJob ? Lang.With($"{v.Job} Lv {v.Level}").Trim() : "", UnitTextPlace.Left, icon == 0 ? 0 : icon + 4);
        Write(bar.Middle, look.ShowChain ? v.Chain : "", UnitTextPlace.Center);
        Write(bar.Right, TextOf(look, v), UnitTextPlace.Right);

        // Right of the bar, like the game's. Both at once: next to each other.
        var side = Math.Max(10, (int)size.Y + 2);
        var x = (int)size.X + 4;
        x = Sign(bar.Moon, MenuSigns.Moon, v.InRestArea, ref bar.MoonShown, x);
        Sign(bar.Swords, MenuSigns.Swords, v.Swords, ref bar.SwordsShown, x);

        void Write(OwnText piece, string words, UnitTextPlace at, int moved = 0)
        {
            if (words == "")
            {
                piece.Hide();
                return;
            }
            var text = new UnitText { Place = at, X = moved, Y = look.TextY, Look = look.Text };
            var (position, box, alignment) = UnitFrames.TextPlace(text, inside);
            texts.Update(piece, position, box, 1f, alignment, words, look.Text.Size, look.Text.Font, look.Text.Bold, look.Text.Color, look.Text.OutlineColor);
        }

        int Sign(OwnPiece piece, int sign, bool show, ref (int, Vector4)? shown, int left)
        {
            if (!show || !look.ShowSigns)
            {
                piece.IsVisible = false;
                return left;
            }
            if (shown != (side, look.SignColor))
            {
                // A fresh texture: the piece takes it over, and frees the one it had.
                piece.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(side, side), MenuSigns.Draw(sign, side, look.SignColor), "N'yar'pit XP sign"));
                piece.TextureSize = new Vector2(side, side);
                shown = (side, look.SignColor);
            }
            piece.Position = new Vector2(left, (int)(size.Y - side) / 2);
            piece.Size = new Vector2(side, side);
            piece.IsVisible = true;
            return left + side + 2;
        }
    }

    // Ours (the look of Reskin > Icons > Unit Frames), or the game's while ours is off or not drawn yet.
    private void ShowJob(Bar bar, uint job, Vector2 at, int side)
    {
        var look = plugin.Configuration.ReskinIcons.Units;
        var ours = job != 0 && plugin.Configuration.ReskinIcons.Enabled && look.Enabled && plugin.JobIcons.Put(bar.Job, ref bar.JobShown, look.PictureOf(job, side, side));
        bar.Job.Position = at;
        bar.Job.Size = new Vector2(side);
        bar.Job.IsVisible = ours;
        NameplateBars.UpdateIcon(bar.GameJob, job == 0 || ours ? 0 : (int)(JobIcons.Framed + job), at, side, 1f);
    }

    public static float PartOf(XpValues v) => v.Max || v.Needed == 0 ? 1f : Math.Clamp((float)v.Now / v.Needed, 0f, 1f);

    // "62.4%  6'240'000 / 10'000'000  +20%". Percentages are never rounded up: 100% only when full.
    public static string TextOf(XpBarLook look, XpValues v)
    {
        if (v.Max)
            return look.ShowPercent || look.ShowAmount ? Lang.Of("Max level") : "";
        var parts = new List<string>();
        if (look.ShowPercent)
            parts.Add(Percent(v.Now, v.Needed, look.Decimals));
        if (look.ShowAmount)
            parts.Add($"{CurrencyDisplay.TextOf((int)Math.Min(v.Now, int.MaxValue), look.Separator)} / {CurrencyDisplay.TextOf((int)Math.Min(v.Needed, int.MaxValue), look.Separator)}");
        if (look.ShowRested && v.Rested > 0)
            parts.Add($"+{Percent(v.Rested, v.Needed, 0)} rested");
        return string.Join("   ", parts);
    }

    private static string Percent(uint value, uint whole, int decimals)
    {
        decimals = Math.Clamp(decimals, 0, 2);
        var steps = decimals switch { 0 => 1L, 1 => 10L, _ => 100L };
        return ((decimal)(value * 100L * steps / Math.Max(1u, whole)) / steps).ToString("F" + decimals, CultureInfo.InvariantCulture) + "%";
    }

    private void Remove()
    {
        running = false;
        if (node == null)
            return;
        var holder = node;
        node = null;
        try
        {
            // Front to back: our pieces first, then what holds them.
            if (bar != null)
            {
                foreach (var text in bar.Texts)
                    text.DisposeAll();
                if (!bar.GameJob.Gone)
                    bar.GameJob.Dispose();
                foreach (var piece in bar.Pieces)
                    if (!piece.Gone)
                        piece.Dispose();
            }
            plugin.OverlayWindows.Remove(holder);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "XP bar: removing it failed.");
        }
        bar = null;
    }
}
