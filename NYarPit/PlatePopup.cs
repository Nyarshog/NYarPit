using System;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;

namespace NYarPit;

// In the upper middle of the screen when the character that is logged in has no saved portrait (PlatePictures): our logo, and "Click the pit to
// update plate". A click opens the plate and saves it, a right click hides this until the next login. It is in KamiToolKit's overlay window,
// like PitButton: nothing of the game is written. Not in a duty, in combat, in a cutscene, or while a game window is there.
public sealed unsafe class PlatePopup : IDisposable
{
    private static readonly string[] WindowNames = ["NamePlate", "KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private const int Logo = 64, Gap = 14;
    private const int TitleSize = 22, SmallSize = 13; // points
    private const float Top = 0.16f;                  // of the screen
    private const int AfterLoginMs = 5000;

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private TrackerNode? node;
    private OwnPiece? logo;
    private OwnText? title, small;
    private CollisionNode? zone;
    private ulong hiddenFor; // the character the player said "not now" for
    private long readySince;
    private bool clicked, rightClicked, logged;

    public PlatePopup(Plugin plugin)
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

    private void OnWindowsClosing(AddonEvent type, AddonArgs args) => Remove();

    private bool Wanted()
    {
        var config = plugin.Configuration;
        var current = CharacterList.Current;
        if (current == 0)
        {
            hiddenFor = 0;
            readySince = 0;
            return false;
        }
        if (!config.MiscEnabled || !config.MiscCharacters.Enabled || !config.MiscCharacters.AskForPlate || hiddenFor == current || plugin.OverlayWindows.Failed || !Plugin.KamiReady
            || Plugin.ObjectTable.LocalPlayer == null || plugin.PlatePictures.Has(current) || plugin.PlatePictures.IsWorking)
            return false;
        if (Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.InCombat] || Plugin.Condition[ConditionFlag.LoggingOut]
            || Plugin.Condition[ConditionFlag.OccupiedInCutSceneEvent] || Plugin.Condition[ConditionFlag.WatchingCutscene] || Plugin.Condition[ConditionFlag.WatchingCutscene78])
            return false;
        if (readySince == 0)
            readySince = Environment.TickCount64;
        return Environment.TickCount64 - readySince > AfterLoginMs;
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("PlatePopup.OnUpdate");
        try
        {
            // Not in the click itself: the game is still busy with the mouse then.
            if (clicked)
                plugin.PlatePictures.OpenAndCopy();
            if (rightClicked)
                hiddenFor = CharacterList.Current;
            clicked = rightClicked = false;
            if (!Wanted())
            {
                Remove();
                return;
            }
            if (logo is { Gone: true })
                Remove();
            Show();
        }
        catch (Exception ex)
        {
            if (!logged)
                Plugin.Log.Error(ex, "PlatePopup failed.");
            logged = true;
            Remove();
        }
    }

    private void Show()
    {
        if (node == null)
        {
            node = new TrackerNode(OverlayLayer.AboveUserInterface) { Size = new Vector2(Logo), IsVisible = false }; // first, so it is cleaned up if attaching fails
            logo = OwnPieces.NewPiece();
            logo.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(Logo, Logo), PluginIcon.Draw(JobIconStyle.Sign, Logo, 0, 0, PitButtonLook.Red), "N'yar'pit logo"));
            logo.TextureSize = new Vector2(Logo);
            logo.AttachNode(node);
            OwnPieces.Fit(logo, Vector2.Zero, new Vector2(Logo), Logo, Logo);
            (title = OwnPieces.NewText()).AttachNode(node);
            (small = OwnPieces.NewText()).AttachNode(node);
            zone = new CollisionNode { Size = new Vector2(Logo), IsVisible = true, ShowClickableCursor = true };
            // The tooltip and the zone have to be there before the window gets our node.
            zone.TextTooltip = new Lumina.Text.SeStringBuilder().Append(Lang.Of("Click: open your adventurer plate and save its portrait")).AppendNewLine().Append(Lang.Of("Right click: not now")).ToReadOnlySeString();
            zone.AddEvent(AtkEventType.MouseClick, (_, _, _, _, data) =>
            {
                if (data == null)
                    return;
                clicked |= data->MouseData.ButtonId == 0;
                rightClicked |= data->MouseData.ButtonId == 1;
            });
            zone.AttachNode(node);
            plugin.OverlayWindows.Add(node);
        }

        var inside = plugin.Configuration.ReskinWindows.Inside;
        var black = new Vector4(0f, 0f, 0f, 1f);
        texts.NewFrame(2);
        const float room = 1200f, x = Logo + Gap;
        var wide = texts.Update(title!, new Vector2(x, 8f), new Vector2(room, 28f), 1f, AlignmentType.Left, Lang.Of("Click the pit to update plate"), TitleSize, inside.Font, true, LogInQuestion.NameColor, black);
        var wide2 = texts.Update(small!, new Vector2(x, 38f), new Vector2(room, 18f), 1f, AlignmentType.Left, Lang.Of("It will serve for title screen log in window"), SmallSize, inside.Font, inside.Bold, Vector4.One, black);
        if (wide <= 0f || wide2 <= 0f)
            return; // not drawn yet
        var size = new Vector2(MathF.Round(x + Math.Max(wide, wide2)), Logo);
        var screen = AtkStage.Instance()->ScreenSize;
        var place = new Vector2(MathF.Round((screen.Width - size.X) / 2f), MathF.Round(screen.Height * Top));
        if (node.Position != place)
            node.Position = place;
        if (node.Size != size)
            node.Size = zone!.Size = size;

        var covered = false;
        for (var at = 0f; at < size.X && !covered; at += Logo)
            covered = PitButton.IsCovered(place + new Vector2(at, 0f), Logo);
        if (covered && node.IsVisible)
            zone!.HideTextTooltip();
        node.IsVisible = !covered;
    }

    private void Remove()
    {
        if (node == null)
            return;
        var holder = node;
        try
        {
            zone?.HideTextTooltip();
            holder.IsVisible = false;
            if (logo is { Gone: false })
                logo.Dispose();
            title?.DisposeAll();
            small?.DisposeAll();
            plugin.OverlayWindows.Remove(holder); // the zone goes with it
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "PlatePopup: removing it failed.");
        }
        (node, logo, title, small, zone) = (null, null, null, null, null);
    }
}
