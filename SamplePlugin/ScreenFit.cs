using System;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// The default settings have places for a screen of 2560x1440 (the owner's). On a smaller one, what is at the sides would be off
// the screen while the game's own is hidden. So the first time they are used (Configuration.FitPlacesToScreen):
// - what can take over the game's own place does that: hotbars, minimap, currency, chat, main menu, main scenario, duty list;
// - what belongs in a corner keeps its distance to it;
// - everything else stays where it is, as long as that is on the screen.
// Only changes our settings. Not the owner's, and never again after that.
public static unsafe class ScreenFit
{
    private const int MadeForWidth = 2560, MadeForHeight = 1440;
    private const int SideX = 120, SideY = 60; // from the middle of a piece to the edge, at least

    public static void Run(Configuration config)
    {
        if (!config.FitPlacesToScreen)
            return;
        var stage = AtkStage.Instance();
        if (stage == null || stage->ScreenSize.Width < 640 || stage->ScreenSize.Height < 480)
            return; // not known yet: next frame
        var (width, height) = ((int)stage->ScreenSize.Width, (int)stage->ScreenSize.Height);
        config.FitPlacesToScreen = false;
        if (width != MadeForWidth || height != MadeForHeight)
        {
            Fit(config, width, height);
            Plugin.Log.Information($"ScreenFit: the default places are fitted to {width}x{height}.");
        }
        config.Save();
    }

    // The screen the default places were made on.
    public static bool IsOwnSize()
    {
        var stage = AtkStage.Instance();
        return stage != null && stage->ScreenSize.Width == MadeForWidth && stage->ScreenSize.Height == MadeForHeight;
    }

    // What has a place in the game too takes over that one, when its reskin is switched on.
    public static void StartAtGamePlaces(Configuration config)
    {
        foreach (var place in config.ReskinHotbarPlaces)
            place.Filled = false;
        config.ReskinChat.Place.Filled = config.ReskinMainMenu.Place.Filled = config.ReskinScenario.Place.Filled = config.ReskinDutyList.Place.Filled = false;
        config.ReskinChat.SizeFilled = config.ReskinMinimap.PlaceFilled = config.ReskinCurrency.PlaceFilled = false;
    }

    // The same pieces, at the places of the default settings. Only for the first-time setup: the minimap and currency get all their
    // default settings again (their sizes belong to the place).
    public static void UseOwnLayout(Configuration config)
    {
        var own = Configuration.Defaults();
        config.ReskinHotbarPlaces = own.ReskinHotbarPlaces;
        config.ReskinChat.Place = own.ReskinChat.Place;
        (config.ReskinChat.Width, config.ReskinChat.Height, config.ReskinChat.SizeFilled) = (own.ReskinChat.Width, own.ReskinChat.Height, true);
        config.ReskinMainMenu.Place = own.ReskinMainMenu.Place;
        config.ReskinScenario.Place = own.ReskinScenario.Place;
        config.ReskinDutyList.Place = own.ReskinDutyList.Place;
        (own.ReskinMinimap.Enabled, own.ReskinCurrency.Enabled) = (config.ReskinMinimap.Enabled, config.ReskinCurrency.Enabled);
        (config.ReskinMinimap, config.ReskinCurrency) = (own.ReskinMinimap, own.ReskinCurrency);
    }

    private static void Fit(Configuration config, int width, int height)
    {
        StartAtGamePlaces(config);

        foreach (var row in new[] { config.AuraPlayer.Buffs.FreeLook, config.AuraPlayer.Debuffs.FreeLook })
            (row.X, row.Y) = (Corner(row.X, width, MadeForWidth), Corner(row.Y, height, MadeForHeight));
        (config.Meter.X, config.Meter.Y) = (Corner(config.Meter.X, width, MadeForWidth), Corner(config.Meter.Y, height, MadeForHeight));

        foreach (var kind in Enum.GetValues<UnitKind>())
        {
            var frame = config.UnitFrameOf(kind);
            (frame.X, frame.Y) = (Keep(frame.X, width, SideX), Keep(frame.Y, height, SideY));
        }
        var cast = config.UnitFramePlayer.CastbarFree;
        (cast.X, cast.Y) = (Keep(cast.X, width, SideX), Keep(cast.Y, height, SideY));
        cast = config.MiscBossCasts.Castbar;
        (cast.X, cast.Y) = (Keep(cast.X, width, SideX), Keep(cast.Y, height, SideY));
        var limit = config.ReskinLimitBreak;
        (limit.X, limit.Y) = (Keep(limit.X, width, SideX), Keep(limit.Y, height, SideY));
    }

    // Places count from the middle of the screen.
    private static int Corner(int place, int side, int madeFor) => place + Math.Sign(place) * (side - madeFor) / 2;

    private static int Keep(int place, int side, int room) => Math.Clamp(place, room - side / 2, side / 2 - room);
}
