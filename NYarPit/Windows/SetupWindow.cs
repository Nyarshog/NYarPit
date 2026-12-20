using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace NYarPit.Windows;

// The first-time setup (owner, 2026-12-18, like ElvUI in WoW). A fresh install starts with every feature off and gets this window
// after logging in, until it is finished or skipped (Configuration.SetupWanted). One page per category of Features.cs; every choice works at once, so
// it is seen in the game behind the window. Later: /nyp setup, or the button on System > Setup. Then it starts from what is on now.
public sealed class SetupWindow : Window
{
    private sealed record Page(FeatureCategory Category, string Title, string Text, Action? More = null);

    private readonly Plugin plugin;
    private readonly Page[] pages;
    private int at; // 0: welcome, then the pages, then the last one
    private bool offered; // once per login, when closed without finishing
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
            new(FeatureCategory.Combat, "Combat", "Things to keep an eye on while you fight. Your own rules and trackers are made later, on their pages.", DrawCombat),
            new(FeatureCategory.Frames, "Frames", "Bars, buffs and names of you, your group and your enemies, instead of the game's."),
            new(FeatureCategory.Hud, "HUD", "A flat, dark look with thin borders for what is always on the screen. Everything starts where you have it now.", DrawHud),
            new(FeatureCategory.Windows, "Windows", "The same look for the game's windows, and a few extras in them."),
            new(FeatureCategory.System, "System", "Extras for the plugin itself and for switching characters."),
        ];
    }

    // What a fresh install starts with: the default settings, but nothing on yet and everything where the player has it.
    public static void Prepare(Configuration config)
    {
        config.SplitSwitches(); // first: it must not read what is switched off here
        Features.Switch(config, false);

        ScreenFit.StartAtGamePlaces(config);
        config.SetupWanted = true;
    }

    public void Start()
    {
        (at, message) = (0, "");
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

    public override void PreDraw()
    {
        plugin.Theme.Push();
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
    }

    public override void PostDraw() => plugin.Theme.Pop();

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
            ? Lang.Of("N'yar'pit gives the game's interface a flat, dark look and adds new things to it. Nothing is switched on yet. Tick what you want: you see it in the game right away.")
            : Lang.Of("Go through all features again. Nothing changes until you change it."));
        ImGui.Spacing();
        if (MainWindow.AddButton("Choose step by step"))
            at = 1;
        ImGui.SameLine();
        if (MainWindow.AddButton("Switch everything on"))
        {
            Features.Switch(Config, true);
            Config.Save();
            at = pages.Length + 1;
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextWrapped(Lang.Of("Already using N'yar'pit in another game client, or got a profile from someone? Copy its code there (System > Profiles, Share), then press:"));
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
                message = Lang.Of("There is no N'yar'pit profile in the clipboard.");
                return;
            }
            var profiles = plugin.MainWindow.ProfileList;
            var added = profiles.Add(pasted.Name, pasted.Settings);
            profiles.Load(added, Config, ProfileParts.All);
            message = Lang.With($"Loaded \"{added.Name}\".");
            at = pages.Length + 1;
        }
        catch (Exception ex)
        {
            message = Lang.With($"That did not work: {ex.Message}");
            Plugin.Log.Error(ex, "Setup: pasting a profile failed.");
        }
    }

    private void DrawPage(Page page)
    {
        Title(page.Title);
        ImGui.TextWrapped(Lang.Of(page.Text));
        ImGui.Spacing();
        foreach (var feature in Features.Of(page.Category))
        {
            if (feature is not { Get: { } get, Set: { } set })
                continue;
            using var id = ImRaii.PushId(feature.Id.ToString());
            Option(feature.Name, () => get(Config), v => set(Config, v));
            using (ImRaii.PushIndent())
            using (ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]))
                ImGui.TextWrapped(get(Config) && feature.Needs?.Invoke(Config) is { } needs ? $"{Lang.Of(feature.Text)} {Lang.Of(needs)}" : Lang.Of(feature.Text));
        }
        if (page.More == null)
            return;
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        page.More();
    }

    private void DrawCombat()
    {
        using var off = ImRaii.Disabled(!Config.HotbarsEnabled);
        Option("Hotbar Rules: switch off the game's own button glow (the moving dashes)", () => Config.DisableGameAnts, v => Config.DisableGameAnts = v);
    }

    private void DrawHud()
    {
        using var off = ImRaii.Disabled(!Config.HotbarLooksEnabled);
        Option("Hotbars: hide the cost number on buttons", () => Config.HideResourceCost, v => Config.HideResourceCost = v);
        Option("Hotbars: hide the key on buttons (the keys keep working)", () => Config.HideShortcutText, v => Config.HideShortcutText = v);
    }

    private void DrawLast()
    {
        Title("All set");
        if (message != "")
            ImGui.TextWrapped(message);
        ImGui.TextWrapped(Lang.Of("Everything can be changed later: /nyp opens N'yar'pit, with a card for each feature. Tick a card to switch it on or off, click it for its settings, and \"Unlock position\" on its page lets you drag it on the screen."));
        ImGui.Spacing();
        ImGui.Text(Lang.Of("On now:"));
        var any = false;
        foreach (var page in pages)
        {
            var on = string.Join(", ", Features.Of(page.Category).Where(f => f.Get?.Invoke(Config) == true).Select(f => Lang.Of(f.Name)));
            if (on == "")
                continue;
            any = true;
            ImGui.Bullet();
            ImGui.TextWrapped($"{Lang.Of(page.Title)}: {on}");
        }
        if (!any)
            ImGui.TextDisabled(Lang.Of("Nothing: the game looks as it always did."));
        ImGui.Spacing();
        ImGui.TextDisabled(Lang.Of("/nyp setup opens this window again."));
    }

    private void DrawFooter()
    {
        var last = pages.Length + 1;
        using (ImRaii.Disabled(at == 0))
            if (ImGui.Button(Lang.Label("Back")))
                at--;
        ImGui.SameLine();
        if (at == last)
        {
            if (MainWindow.AddButton("Finish"))
                Finish();
        }
        else if (at > 0 && ImGui.Button(Lang.Label("Next")))
            at++;

        var skip = Config.SetupWanted ? Lang.Of("Skip the setup") : Lang.Of("Close");
        var step = at > 0 && at < last ? Lang.With($"{at} of {pages.Length}") : "";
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
        ImGui.TextColored(MainWindow.Cyan, Lang.Of(text));
        ImGui.Separator();
        ImGui.Spacing();
    }
}
