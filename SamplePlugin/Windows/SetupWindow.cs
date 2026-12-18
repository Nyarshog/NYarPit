using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace SamplePlugin.Windows;

// The first-time setup (owner, 2026-12-18, like ElvUI in WoW). A fresh install starts with every module off and gets this window
// after logging in, until it is finished or skipped (Configuration.SetupWanted). One page per module; every choice works at once, so
// it is seen in the game behind the window. Later: /nyp setup, or the button in the Profiles tab. Then it starts from what is on now.
public sealed class SetupWindow : Window
{
    private sealed record Page(string Title, string Text, string Switch, Func<Configuration, bool> Get, Action<Configuration, bool> Set, Action? More = null);

    private readonly Plugin plugin;
    private readonly Page[] pages;
    private int at; // 0: welcome, then the pages, then the last one
    private bool offered; // once per login, when closed without finishing
    private bool? ownLayout; // null: the pieces have a place already
    private string message = "";

    private Configuration Config => plugin.Configuration;

    public SetupWindow(Plugin plugin) : base("N'yar'pit setup###NYarPitSetup", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        Size = new Vector2(600, 460);
        SizeCondition = ImGuiCond.Appearing;
        RespectCloseHotkey = false; // Escape is pressed all the time in the game
        pages =
        [
            new("Reskin", "A flat, dark look with thin borders for the game's own interface: hotbars, windows, bags, chat, map, minimap, tooltips and menus.",
                "Use the new look", c => c.ReskinEnabled, (c, v) => c.ReskinEnabled = v, DrawReskin),
            new("Hotbars", "Your own rules for when a button glows, and bars, countdowns and numbers on your buttons. The rules are made per job, later, in the Hotbars tab.",
                "Use the hotbar extras", c => c.HotbarsEnabled, (c, v) => c.HotbarsEnabled = v, DrawHotbars),
            new("Unit frames", "New HP and MP bars with castbars for you, your target, its target, your focus, your party, the alliance and the enemy list. They replace the game's.",
                "Use the unit frames", c => c.UnitFramesEnabled, (c, v) => c.UnitFramesEnabled = v),
            new("Auras", "Buffs and debuffs of you, your target, its target and your focus as tidy rows of icons with the time left.",
                "Use the auras", c => c.AurasEnabled, (c, v) => c.AurasEnabled = v),
            new("Nameplates", "New nameplates over enemies, players and NPCs: a clean bar with the name, level, castbar and debuffs.",
                "Use the nameplates", c => c.NameplateSimple, (c, v) => c.NameplateSimple = v),
            new("Trackers", "Icons and bars of your own anywhere on the screen, for the cooldowns, buffs and job gauges you want to keep an eye on. You make them later, in the Trackers tab.",
                "Use the trackers", c => c.TrackersEnabled, (c, v) => c.TrackersEnabled = v),
            new("Meter", "Damage and healing of your group while you fight, in a small window.",
                "Use the meter", c => c.MeterEnabled, (c, v) => c.MeterEnabled = v),
            new("Misc.", "Castbars for bosses, a button on the minimap and a line in the System menu to open N'yar'pit.",
                "Use the extras", c => c.MiscEnabled, (c, v) => c.MiscEnabled = v, DrawMisc),
        ];
    }

    // What a fresh install starts with: the default settings, but nothing on yet and everything where the player has it.
    public static void Prepare(Configuration config)
    {
        SetAll(config, false);
        config.MiscMouseoverCast = false; // changes how actions are used: only when chosen
        ScreenFit.StartAtGamePlaces(config);
        config.SetupWanted = true;
    }

    private static void SetAll(Configuration config, bool on) =>
        config.ReskinEnabled = config.HotbarsEnabled = config.UnitFramesEnabled = config.AurasEnabled = config.NameplateSimple =
            config.TrackersEnabled = config.MeterEnabled = config.MiscEnabled = on;

    public void Start()
    {
        (at, message) = (0, "");
        ownLayout = Config.ReskinHotbarPlaces[0].Filled ? null : false;
        IsOpen = true;
    }

    // Asked every frame, also while the window is closed.
    public override void PreOpenCheck()
    {
        if (!Plugin.ClientState.IsLoggedIn)
        {
            offered = false;
            return;
        }
        if (offered || !Config.SetupWanted)
            return;
        offered = true;
        Start();
    }

    public override bool DrawConditions() => Plugin.ClientState.IsLoggedIn;

    public override void PreDraw() => ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));

    public override void Draw()
    {
        var footer = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y * 2f;
        using (var body = ImRaii.Child("page", new Vector2(0, -footer)))
        {
            if (body)
            {
                if (at == 0)
                    DrawWelcome();
                else if (at <= pages.Length)
                    DrawPage(pages[at - 1]);
                else
                    DrawLast();
            }
        }
        ImGui.Separator();
        DrawFooter();
    }

    private void DrawWelcome()
    {
        Title("Welcome to N'yar'pit");
        ImGui.TextWrapped(Config.SetupWanted
            ? "N'yar'pit gives the game's interface a new look and adds to it. Nothing is switched on yet. Pick the parts you want, one by one: you see each one in the game as soon as you tick it."
            : "Go through the parts of N'yar'pit one by one. Each one starts as you have it now.");
        ImGui.Spacing();
        if (MainWindow.AddButton("Choose step by step"))
            at = 1;
        ImGui.SameLine();
        if (MainWindow.AddButton("Switch everything on"))
        {
            SetAll(Config, true);
            Config.Save();
            at = pages.Length + 1;
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextWrapped("Already using N'yar'pit in another game client, or got a profile from someone? Copy its code there (Profiles tab, Share), then press:");
        if (MainWindow.AddButton("Paste a profile"))
            PasteProfile();
        if (message != "")
            ImGui.TextWrapped(message);
    }

    private void PasteProfile()
    {
        try
        {
            if (Profiles.FromShare(ImGui.GetClipboardText()) is not { } pasted)
            {
                message = "There is no N'yar'pit profile in the clipboard.";
                return;
            }
            var profiles = plugin.MainWindow.ProfileList;
            var added = profiles.Add(pasted.Name, pasted.Settings);
            profiles.Load(added, Config, true, true, true, true, true, true, true, true);
            message = $"Loaded \"{added.Name}\".";
            at = pages.Length + 1;
        }
        catch (Exception ex)
        {
            message = $"That did not work: {ex.Message}";
            Plugin.Log.Error(ex, "Setup: pasting a profile failed.");
        }
    }

    private void DrawPage(Page page)
    {
        Title(page.Title);
        ImGui.TextWrapped(page.Text);
        ImGui.Spacing();
        Option(page.Switch, () => page.Get(Config), v => page.Set(Config, v));
        if (page.More == null)
            return;
        ImGui.Spacing();
        page.More();
    }

    private void DrawReskin()
    {
        if (Config.SetupWanted && ScreenFit.IsOwnSize())
            using (ImRaii.Disabled(Config.ReskinEnabled))
            {
                ImGui.Text("Hotbars, minimap, chat, menus and duty list:");
                if (ImGui.RadioButton("stay where I have them", ownLayout == false))
                {
                    ownLayout = false;
                    ScreenFit.StartAtGamePlaces(Config);
                    Config.Save();
                }
                if (ImGui.RadioButton("go to the plugin's own layout", ownLayout == true))
                {
                    ownLayout = true;
                    ScreenFit.UseOwnLayout(Config);
                    Config.Save();
                }
                if (Config.ReskinEnabled)
                    ImGui.TextDisabled("(choose this while the new look is off)");
                ImGui.Spacing();
            }

        using var off = ImRaii.Disabled(!Config.ReskinEnabled);
        ImGui.Text("Parts:");
        using var table = ImRaii.Table("parts", 3);
        if (!table)
            return;
        Part("Windows", () => Config.ReskinWindows.Enabled, v => Config.ReskinWindows.Enabled = v);
        Part("Bags", () => Config.ReskinBags.Enabled, v => Config.ReskinBags.Enabled = v);
        Part("Chat", () => Config.ReskinChat.Enabled, v => Config.ReskinChat.Enabled = v);
        Part("Minimap", () => Config.ReskinMinimap.Enabled, v => Config.ReskinMinimap.Enabled = v);
        Part("Main menu", () => Config.ReskinMainMenu.Enabled, v => Config.ReskinMainMenu.Enabled = v);
        Part("Main scenario", () => Config.ReskinScenario.Enabled, v => Config.ReskinScenario.Enabled = v);
        Part("Duty list", () => Config.ReskinDutyList.Enabled, v => Config.ReskinDutyList.Enabled = v);
        Part("Click menus", () => Config.ReskinClickMenus.Enabled, v => Config.ReskinClickMenus.Enabled = v);
        Part("XP bar", () => Config.ReskinXpBar.Enabled, v => Config.ReskinXpBar.Enabled = v);
        Part("Limit break", () => Config.ReskinLimitBreak.Enabled, v => Config.ReskinLimitBreak.Enabled = v);
        Part("Currency", () => Config.ReskinCurrency.Enabled, v => Config.ReskinCurrency.Enabled = v);
    }

    private void Part(string label, Func<bool> get, Action<bool> set)
    {
        ImGui.TableNextColumn();
        Option(label, get, set);
    }

    private void DrawHotbars()
    {
        using var off = ImRaii.Disabled(!Config.HotbarsEnabled);
        Option("Switch off the game's own marching ants", () => Config.DisableGameAnts, v => Config.DisableGameAnts = v);
        Option("Hide the cost number on buttons", () => Config.HideResourceCost, v => Config.HideResourceCost = v);
        Option("Hide the key on buttons (the keys keep working)", () => Config.HideShortcutText, v => Config.HideShortcutText = v);
    }

    private void DrawMisc()
    {
        using var off = ImRaii.Disabled(!Config.MiscEnabled);
        Option("Use actions on the character under the mouse", () => Config.MiscMouseoverCast, v => Config.MiscMouseoverCast = v);
        ImGui.TextDisabled("Handy for healers. Without anyone under the mouse, your target is used as always.");
    }

    private void DrawLast()
    {
        Title("All set");
        if (message != "")
            ImGui.TextWrapped(message);
        ImGui.TextWrapped("Everything can be changed later: /nyp opens N'yar'pit, with a tab for each part. The first option of a tab switches the whole part on or off, and \"Unlock positions\" lets you drag its pieces.");
        ImGui.Spacing();
        ImGui.Text("On now:");
        var any = false;
        foreach (var page in pages)
        {
            if (!page.Get(Config))
                continue;
            any = true;
            ImGui.BulletText(page.Title);
        }
        if (!any)
            ImGui.TextDisabled("Nothing: the game looks as it always did.");
        ImGui.Spacing();
        ImGui.TextDisabled("/nyp setup opens this window again.");
    }

    private void DrawFooter()
    {
        var last = pages.Length + 1;
        using (ImRaii.Disabled(at == 0))
            if (ImGui.Button("Back"))
                at--;
        ImGui.SameLine();
        if (at == last)
        {
            if (MainWindow.AddButton("Finish"))
                Finish();
        }
        else if (at > 0 && ImGui.Button("Next"))
            at++;

        var skip = Config.SetupWanted ? "Skip the setup" : "Close";
        var step = at > 0 && at < last ? $"{at} of {pages.Length}" : "";
        var style = ImGui.GetStyle();
        var width = ImGui.CalcTextSize(skip).X + style.FramePadding.X * 2f;
        ImGui.SameLine();
        ImGui.TextDisabled(step);
        if (at == last)
            return;
        ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - width);
        if (ImGui.Button(skip))
            Finish();
    }

    private void Finish()
    {
        Config.SetupWanted = false;
        Config.Save();
        IsOpen = false;
    }

    private void Option(string label, Func<bool> get, Action<bool> set)
    {
        if (MainWindow.Checkbox(label, get, set))
            Config.Save();
    }

    private static void Title(string text)
    {
        ImGui.Spacing();
        ImGui.TextColored(MainWindow.Cyan, text);
        ImGui.Separator();
        ImGui.Spacing();
    }
}
