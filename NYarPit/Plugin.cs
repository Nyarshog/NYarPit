using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using NYarPit.Windows;
using System;
using System.IO;
using System.Threading.Tasks;
using KamiToolKit;
using static FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule;

namespace NYarPit;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ITextureSubstitutionProvider TextureSubstitution { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IBuddyList BuddyList { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IJobGauges JobGauges { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider GameInterop { get; private set; } = null!;
    [PluginService] internal static ISigScanner SigScanner { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] internal static IAddonEventManager AddonEventManager { get; private set; } = null!; // only for the hand on the title cards
    [PluginService] internal static INamePlateGui NamePlateGui { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IAetheryteList AetheryteList { get; private set; } = null!;
    [PluginService] internal static IUnlockState UnlockState { get; private set; } = null!;
    [PluginService] internal static ISeStringEvaluator SeStringEvaluator { get; private set; } = null!;
    [PluginService] internal static IKeyState KeyState { get; private set; } = null!;
    [PluginService] internal static ITextureReadbackProvider TextureReadback { get; private set; } = null!;


    private const string CommandName = "/nyp";
    private const string ReloadCommandName = "/nyprl";

    public Configuration Configuration { get; init; }
    public RuleEngine RuleEngine { get; init; }
    public HotbarGlow HotbarGlow { get; init; }
    public NativeHighlight NativeHighlight { get; init; }
    public HotbarInspector HotbarInspector { get; init; }

    public readonly WindowSystem WindowSystem = new("NYarPit");

    internal Theme Theme { get; init; }
    internal MainWindow MainWindow { get; init; }
    internal MiniWindow MiniWindow { get; init; }
    internal SetupWindow SetupWindow { get; init; }
    private TrackerMover TrackerMover { get; init; }

    public NativeTint NativeTint { get; init; }
    public CostHider CostHider { get; init; }
    public TooltipInspector TooltipInspector { get; init; }
    public TooltipActionId TooltipActionId { get; init; }
    public NameplateInspector NameplateInspector { get; init; }
    public NameplateLab NameplateLab { get; init; }
    public NameplateBars NameplateBars { get; init; }
    public TargetArrowHider TargetArrowHider { get; init; }
    public BossCastHider BossCastHider { get; init; }
    public GameNameplateSettings GameNameplateSettings { get; init; }
    public SlotLocator SlotLocator { get; init; }
    public NodeLab NodeLab { get; init; }
    public GlowPieceLab GlowPieceLab { get; init; }
    public GlowPieces GlowPieces { get; init; }
    public HotbarBars HotbarBars { get; init; }
    public OverlayWindows OverlayWindows { get; init; }
    public Trackers Trackers { get; init; }
    public BossCastbars BossCastbars { get; init; }
    public UnitFrames UnitFrames { get; init; }
    public UnitAuraRows UnitAuraRows { get; init; }
    public LimitBreakBars LimitBreakBars { get; init; }
    public CurrencyDisplay CurrencyDisplay { get; init; }
    public XpBar XpBar { get; init; }
    public PitButton PitButton { get; init; }
    public PitAction PitAction { get; init; }
    public SystemMenuLine SystemMenuLine { get; init; }
    public CharacterList CharacterList { get; init; }
    public CharacterSwitcher CharacterSwitcher { get; init; }
    public CharacterMenu CharacterMenu { get; init; }
    public LogInQuestion LogInQuestion { get; init; }
    public NativeProgress NativeProgress { get; init; }
    public SwitchProgress SwitchProgress { get; init; }
    public PlatePictures PlatePictures { get; init; }
    public PlateMenu PlateMenu { get; init; }
    public NativeCards NativeCards { get; init; }
    public TitleCards TitleCards { get; init; }
    public PlatePopup PlatePopup { get; init; }
    public MinimapSkin MinimapSkin { get; init; }
    public GameFramesHider GameFramesHider { get; init; }
    public MouseoverCast MouseoverCast { get; init; }
    public MeterReader MeterReader { get; init; }
    public MeterBars MeterBars { get; init; }
    public StatusInfoInspector StatusInfoInspector { get; init; }
    public UiSceneRecorder UiSceneRecorder { get; init; }
    public UiReloader UiReloader { get; init; }
    public QolBarSkin QolBarSkin { get; init; }
    public HotbarCooldowns HotbarCooldowns { get; init; }
    public JobIcons JobIcons { get; init; }
    public JobIconWindows JobIconWindows { get; init; }
    public RoleSquares RoleSquares { get; init; }
    public TextJobIcons TextJobIcons { get; init; }
    public HotbarReskin HotbarReskin { get; init; }
    public BagSkin BagSkin { get; init; }
    public WindowSkin WindowSkin { get; init; }
    public ChatSkin ChatSkin { get; init; }
    public MenuSkin MenuSkin { get; init; }
    public ScenarioSkin ScenarioSkin { get; init; }
    public ScenarioWindow ScenarioWindow { get; init; }
    public ClickMenuSkin ClickMenuSkin { get; init; }
    public PopupSkin PopupSkin { get; init; }
    public CharacterSkin CharacterSkin { get; init; }
    public MapLimits MapLimits { get; init; }
    public MapSkin MapSkin { get; init; }
    public MapWindow MapWindow { get; init; }
    public TownSkin TownSkin { get; init; }
    public FishingSkin FishingSkin { get; init; }
    public TofuSkin TofuSkin { get; init; }
    public DutyReadySkin DutyReadySkin { get; init; }
    public LootWindow LootWindow { get; init; }
    public LootButtons LootButtons { get; init; }
    public DutyFinderBar DutyFinderBar { get; init; }
    public TeleportShortcuts TeleportShortcuts { get; init; }
    public DutyDetailFit DutyDetailFit { get; init; }
    public TalkSkin TalkSkin { get; init; }
    public ButtonSkin ButtonSkin { get; init; }
    public TooltipSkin TooltipSkin { get; init; }
    public ToDoSkin ToDoSkin { get; init; }
    public CopiedLines CopiedLines { get; init; }
    public BagSpeedTest BagSpeedTest { get; init; }
    public SpeedTest SpeedTest { get; init; }
    public WindowRecorder WindowRecorder { get; } = new();
    public WindowCollector? WindowCollector { get; init; } // only in the development copy
    public AoeMarkers AoeMarkers { get; init; }
    public PopotoScaler PopotoScaler { get; init; }
    public PatchCheck? PatchCheck { get; init; } // only in the development copy
    public TimesLeftLog? TimesLeftLog { get; init; } // only in the development copy
    public ArrivalSpeed? ArrivalSpeed { get; init; } // only in the development copy
    public AoeInspector? AoeInspector { get; init; } // only in the development copy
    public HotbarLayout HotbarLayout { get; init; }

    // KamiToolKit (own native pieces) starts in the background. Nothing may use it before this task has finished.
    public static Task? KamiInit { get; private set; }
    public static bool KamiReady => KamiInit is { IsCompletedSuccessfully: true };

    public Plugin()
    {
        try
        {
            AddonLifecycle = new NotedWindows(AddonLifecycle); // before anything listens to a window
            Configuration = LoadSettings();
            Lang.Use(Configuration.TextLanguage); // before the first window
            GameLanguage.KeepCopy(PluginInterface.ConfigFile.FullName, Configuration.NamesLanguage, PluginInterface.GetPluginConfigDirectory());
            Configuration.EnsureDefaults();
            if (GameLanguage.Update(Configuration))
                Configuration.Save();
            Framework.Update += FitPlaces;
            WarmUp.Run(); // first: from here on the game runs our code
            CopiedLines = new CopiedLines(); // before anything puts pieces in the game's windows
            SlotSet.Start(); // before everything that looks at hotbars every frame
            RuleEngine = new RuleEngine(Configuration);
            HotbarGlow = new HotbarGlow(this);
            GlowPieces = new GlowPieces();
            // The game keeps running while this is being made: whatever NativeHighlight uses every frame comes before it.
            SlotLocator = new SlotLocator();
            NativeTint = new NativeTint();
            HotbarLayout = new HotbarLayout(this); // asked by everything inside hotbar buttons, so before it
            NativeHighlight = new NativeHighlight(this);
            HotbarInspector = new HotbarInspector(this);
            HotbarBars = new HotbarBars(this); // after NativeHighlight: glows first each frame
            JobIcons = new JobIcons(); // before all that show them: HotbarReskin, JobIconWindows, UnitFrames, NameplateBars
            JobIconWindows = new JobIconWindows(this);
            RoleSquares = new RoleSquares(this);
            TextJobIcons = new TextJobIcons(this);
            PitAction = new PitAction(this); // before HotbarReskin, which asks it
            SystemMenuLine = new SystemMenuLine(this);
            CharacterList = new CharacterList(); // these two before CharacterMenu, which asks them
            CharacterSwitcher = new CharacterSwitcher();
            CharacterMenu = new CharacterMenu(this);
            LogInQuestion = new LogInQuestion(this); // these two ask CharacterSwitcher
            NativeProgress = new NativeProgress(this); // before SwitchProgress, which asks it
            SwitchProgress = new SwitchProgress(this);
            PlatePictures = new PlatePictures();
            PlateMenu = new PlateMenu(this); // asks PlatePictures
            NativeCards = new NativeCards(this); // asks PlatePictures and CharacterSwitcher
            TitleCards = new TitleCards(this); // the same, and NativeCards
            HotbarReskin = new HotbarReskin(this); // before HotbarCooldowns, which asks it
            BagSkin = new BagSkin(this);
            WindowSkin = new WindowSkin(this);
            ChatSkin = new ChatSkin(this);
            ScenarioWindow = new ScenarioWindow(this); // before MenuSkin and ScenarioSkin, which ask it
            ScenarioSkin = new ScenarioSkin(this);
            MenuSkin = new MenuSkin(this); // after ScenarioSkin, which has the meteor
            ClickMenuSkin = new ClickMenuSkin(this);
            PopupSkin = new PopupSkin(this);
            CharacterSkin = new CharacterSkin(this);
            MapLimits = new MapLimits(); // before MapWindow and TownSkin, which use it every frame
            MapSkin = new MapSkin(this);
            MapWindow = new MapWindow(this);
            TownSkin = new TownSkin(this);
            FishingSkin = new FishingSkin(this);
            TofuSkin = new TofuSkin(this);
            DutyReadySkin = new DutyReadySkin(this); // before ButtonSkin, which asks it
            LootWindow = new LootWindow(this);
            DutyFinderBar = new DutyFinderBar(this);
            TeleportShortcuts = new TeleportShortcuts(this);
            DutyDetailFit = new DutyDetailFit(this);
            TalkSkin = new TalkSkin(this); // before ButtonSkin, which asks it
            ButtonSkin = new ButtonSkin(this);
            HotbarCooldowns = new HotbarCooldowns(this); // after HotbarBars (its texts go in front), before CostHider (which asks it)
            CostHider = new CostHider(this);
            OverlayWindows = new OverlayWindows();
            ToDoSkin = new ToDoSkin(this); // in the overlay windows
            LootButtons = new LootButtons(this); // after OverlayWindows and ToDoSkin, which it asks every frame
            Trackers = new Trackers(this);
            UnitFrames = new UnitFrames(this);
            BossCastbars = new BossCastbars(this);
            LimitBreakBars = new LimitBreakBars(this);
            CurrencyDisplay = new CurrencyDisplay(this);
            XpBar = new XpBar(this);
            MinimapSkin = new MinimapSkin(this);
            PitButton = new PitButton(this); // asks MinimapSkin for its place
            PlatePopup = new PlatePopup(this); // after PlatePictures and OverlayWindows, which it asks
            UnitAuraRows = new UnitAuraRows(this); // after MinimapSkin, which it asks
            GameFramesHider = new GameFramesHider(this); // after UnitFrames, UnitAuraRows, LimitBreakBars, CurrencyDisplay and XpBar, which it asks
            MouseoverCast = new MouseoverCast(this);
            AoeMarkers = new AoeMarkers(this);
            PopotoScaler = new PopotoScaler(this);
            MeterReader = new MeterReader(this); // before MeterBars, which shows its numbers
            MeterBars = new MeterBars(this);
            StatusInfoInspector = new StatusInfoInspector();
            UiSceneRecorder = new UiSceneRecorder();
            if (PluginInterface.IsDev)
            {
                WindowCollector = new WindowCollector(Configuration);
                AoeInspector = new AoeInspector(AoeMarkers, Configuration);
                ArrivalSpeed = new ArrivalSpeed(this);
                TimesLeftLog = new TimesLeftLog();
            }
            BagSpeedTest = new BagSpeedTest();
            SpeedTest = new SpeedTest();
            UiReloader = new UiReloader(this);
            QolBarSkin = new QolBarSkin(this); // after UiReloader, which it asks
            TooltipInspector = new TooltipInspector();
            TooltipActionId = new TooltipActionId(this);
            TooltipSkin = new TooltipSkin(this); // after the action ID: it draws the name with it
            NameplateInspector = new NameplateInspector();
            NameplateLab = new NameplateLab(this);
            NameplateBars = new NameplateBars(this);
            TargetArrowHider = new TargetArrowHider(this);
            BossCastHider = new BossCastHider(this);
            GameNameplateSettings = new GameNameplateSettings(this);
            NodeLab = new NodeLab(this);
            GlowPieceLab = new GlowPieceLab();

            try
            {
                KamiHooks.PutIn();
                KamiInit = KamiToolKitLibrary.InitializeAsync(PluginInterface, "N'yar'pit");
                KamiInit.ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully)
                        Log.Information("KamiToolKit ready.");
                    else
                        Log.Error(t.Exception, "KamiToolKit failed to start. Own glow pieces are disabled.");
                    if (!t.IsCompletedSuccessfully || Hooks.NoRoom)
                        SayRestart();
                });
            }
            catch (Exception ex)
            {
                Log.Error(ex, "KamiToolKit failed to start. Own glow pieces are disabled.");
                SayRestart();
            }
            PluginInterface.UiBuilder.Draw += HotbarGlow.Draw;

            Theme = new Theme();
            MainWindow = new MainWindow(this);
            MiniWindow = new MiniWindow(this);
            SetupWindow = new SetupWindow(this);
            TrackerMover = new TrackerMover(this);


            WindowSystem.AddWindow(MainWindow);
            WindowSystem.AddWindow(MiniWindow);
            WindowSystem.AddWindow(SetupWindow);

            CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
            {
                HelpMessage = Lang.Of("Open the N'yar'pit window. /nyp setup: go through all features again. /nyp loot: what drops in the duty you picked or are in. /nyp speed: measure how fast the plugin is.")
            });
            CommandManager.AddHandler(ReloadCommandName, new CommandInfo((_, _) => UiReloader.Start())
            {
                HelpMessage = Lang.Of("Reload the game's UI, and the plugins picked on its page Reload UI.")
            });

            // Tell the UI system that we want our windows to be drawn through the window system
            PluginInterface.UiBuilder.Draw += WindowSystem.Draw;
            PluginInterface.UiBuilder.Draw += TrackerMover.Draw;

            // The two buttons in the plugin installer: both open our window.
            PluginInterface.UiBuilder.OpenConfigUi += ToggleMainUi;
            PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
            Log.Information($"N'yar'pit {PluginInterface.Manifest.AssemblyVersion}{(PluginInterface.IsDev ? ", development copy" : "")}.");
            if (PluginInterface.IsDev)
                PatchCheck = new PatchCheck(); // last: it looks at what all the others asked the game for

            // A line in the game chat (system messages) so the owner sees the plugin is loaded. Not for others.
            try
            {
                if (PluginInterface.IsDev)
                    ChatGui.Print(new Dalamud.Game.Text.XivChatEntry
                    {
                        Type = Dalamud.Game.Text.XivChatType.SystemMessage,
                        Message = Lang.With($"N'yar'pit loaded (v{PluginInterface.Manifest.AssemblyVersion}). Open it with /nyp."),
                    });
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not print the loaded message in chat.");
            }
        }
        catch (Exception ex)
        {
            // Dalamud does not call Dispose then: without this, what did start would stay behind in the game.
            Log.Error(ex, "N'yar'pit could not start. Everything that did start is taken away again.");
            StopAll();
            throw;
        }
    }

    // Without this, most of the plugin is missing and only the log says why.
    private static void SayRestart()
    {
        try
        {
            ChatGui.PrintError(Lang.Of("N'yar'pit could not start completely, so parts of it are missing. Please restart the game."));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not print the restart message in chat.");
        }
    }

    // Settings that cannot be read are kept beside the new ones: the next Save would write over them.
    private static Configuration LoadSettings()
    {
        var file = PluginInterface.ConfigFile;
        try
        {
            SettingsNames.Update(file.FullName, Path.Combine(PluginInterface.GetPluginConfigDirectory(), "settings-before-rename.json"));
            if (PluginInterface.GetPluginConfig() is Configuration saved)
                return saved;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The settings could not be read.");
        }
        if (file.Exists)
        {
            var copy = $"{file.FullName}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(file.FullName, copy); // fails: do not start, rather than lose them
            Log.Error($"Starting with the default settings. The old ones are in {copy}.");
        }
        var fresh = Configuration.FirstStart();
        fresh.FitPlacesToScreen = true;
        SetupWindow.Prepare(fresh);
        return fresh;
    }

    private void FitPlaces(IFramework framework) => ScreenFit.Run(Configuration);

    // Not on the main thread (CanUnloadAsync in the csproj), so that it can wait for things that take the game a few frames.
    // Everything else runs on the main thread in one go.
    public void Dispose()
    {
        if (Framework.IsInFrameworkUpdateThread)
        {
            DisposeAll();
            return;
        }
        try
        {
            UiReloader.WaitUntilDone();
            ScenarioWindow.CloseAndWait();
            LootWindow.CloseAndWait();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed while closing our own window.");
        }
        StopAll();
    }

    // Waits for KamiToolKit when it is still starting: it can only be stopped once it has started.
    private void StopAll()
    {
        try
        {
            if (Framework.IsInFrameworkUpdateThread)
            {
                DisposeAll();
                return;
            }
            if (KamiInit is { IsCompleted: false } starting)
                Task.WhenAny(starting, Task.Delay(TimeSpan.FromSeconds(5))).Wait();
            if (!Framework.RunOnFrameworkThread(DisposeAll).Wait(TimeSpan.FromSeconds(15)))
                Log.Error("Timed out while unloading.");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed while unloading.");
        }
    }

    // Also after a start that failed halfway: parts can be missing (null). One that fails never keeps the others from stopping.
    private void DisposeAll()
    {
        // First: a UI reload that is running must finish, the player cannot be left without an interface.
        CommandManager.RemoveHandler(ReloadCommandName);
        Clean(UiReloader, "UI reload");
        Clean(QolBarSkin, "QoL Bar frame");

        // Unregister all actions to not leak anything during disposal of plugin
        Clean(NativeHighlight, "NativeHighlight");
        Clean(AoeInspector, "AoeInspector");
        Clean(AoeMarkers, "AoE markers");
        Clean(ArrivalSpeed, "ArrivalSpeed");
        Clean(TimesLeftLog, "TimesLeftLog");
        Clean(PopotoScaler, "Popoto Scaler");
        Clean(MouseoverCast, "MouseoverCast");
        Clean(MeterReader, "MeterReader");
        Clean(PitAction, "our hotbar button");
        Clean(SystemMenuLine, "our line in the System menu");
        Clean(CharacterMenu, "characters in the System menu");
        Clean(LogInQuestion, "log in question");
        Clean(SwitchProgress, "switch progress");
        Clean(NativeProgress, "native progress");
        Clean(PlateMenu, "plate menu");
        Clean(TitleCards, "title cards");
        Clean(NativeCards, "native cards");
        Clean(PlatePopup, "plate popup");
        Clean(PlatePictures, "plate pictures");
        Clean(CharacterSwitcher, "character switcher");
        Clean(CharacterList, "list of characters");

        Clean(GameNameplateSettings, "game's nameplate settings");

        // Put the cost numbers back (writes to game memory: main thread, early).
        Clean(CostHider, "hidden resource costs");
        Clean(HotbarCooldowns, "hotbar cooldowns");
        Clean(HotbarReskin, "hotbar reskin");
        Clean(BagSkin, "bags");
        Clean(WindowSkin, "game windows");
        Clean(ChatSkin, "chat");
        Clean(ScenarioWindow, "main scenario window");
        Clean(MenuSkin, "main menu");
        Clean(ScenarioSkin, "main scenario");
        Clean(ClickMenuSkin, "click menus");
        Clean(PopupSkin, "popups");
        Clean(CharacterSkin, "Character window");
        Clean(MapLimits, "map edges"); // a hook: before the windows
        Clean(TownSkin, "Aethernet window");
        Clean(FishingSkin, "fishing log");
        Clean(TofuSkin, "strategy boards");
        Clean(MapWindow, "map window");
        Clean(MapSkin, "map");
        Clean(DutyReadySkin, "Duty Ready window");
        Clean(DutyDetailFit, "Duty Finder details page");
        Clean(DutyFinderBar, "Duty Finder settings");
        Clean(LootButtons, "loot buttons");
        Clean(LootWindow, "loot window");
        Clean(TeleportShortcuts, "Teleport shortcuts");
        Clean(TalkSkin, "dialogue box");
        Clean(ButtonSkin, "buttons in windows");
        Clean(TooltipSkin, "tooltips");
        Clean(ToDoSkin, "duty list");
        Clean(RoleSquares, "role squares");
        Clean(JobIconWindows, "job icons in game windows");
        Clean(TextJobIcons, "job icons in texts");
        Clean(HotbarLayout, "hotbar places");
        Clean(MinimapSkin, "minimap");
        Clean(TooltipActionId, "tooltip action ID");
        Clean(TargetArrowHider, "target arrow");
        Clean(BossCastHider, "game's boss castbars");
        Clean(GameFramesHider, "game's own unit frames");
        Clean(NameplateBars, "nameplate bars");

        // Our own native pieces next: remove them, then shut KamiToolKit down. Both must run on the game's main thread.
        Clean(PitButton, "PitButton");
        Clean(XpBar, "XpBar");
        Clean(CurrencyDisplay, "CurrencyDisplay");
        Clean(LimitBreakBars, "LimitBreakBars");
        Clean(MeterBars, "MeterBars");
        Clean(UnitAuraRows, "UnitAuraRows");
        Clean(UnitFrames, "UnitFrames");
        Clean(BossCastbars, "BossCastbars");
        Clean(JobIcons, "JobIcons");
        Clean(Trackers, "Trackers");
        Clean(OverlayWindows, "OverlayWindows");
        Clean(HotbarBars, "HotbarBars");
        Clean(GlowPieces, "GlowPieces");
        Clean(GlowPieceLab, "GlowPieceLab");
        Clean(NameplateLab, "NameplateLab");
        if (KamiReady)
            RunOnMainThread(KamiToolKitLibrary.Dispose, "KamiToolKit");
        // The one hook that goes last: removing our pieces above still needs it.
        Clean(CopiedLines, "copied lines repair");

        Framework.Update -= FitPlaces;
        RunOnMainThread(SlotSet.Stop, "slot lookups");
        Clean(TooltipInspector, "TooltipInspector");
        Clean(UiSceneRecorder, "UiSceneRecorder");
        Clean(WindowCollector, "WindowCollector");
        Clean(PatchCheck, "PatchCheck");
        Clean(BagSpeedTest, "BagSpeedTest");
        Clean(SpeedTest, "SpeedTest");
        Clean(NameplateInspector, "NameplateInspector");
        Clean(NodeLab, "NodeLab");
        Clean(NativeTint, "NativeTint");

        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        if (TrackerMover != null)
            PluginInterface.UiBuilder.Draw -= TrackerMover.Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleMainUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        if (HotbarGlow != null)
            PluginInterface.UiBuilder.Draw -= HotbarGlow.Draw;


        WindowSystem.RemoveAllWindows();


        Clean(MainWindow, "MainWindow");
        Clean(Theme, "Theme");

        CommandManager.RemoveHandler(CommandName);
    }

    private static void Clean(IDisposable? part, string what)
    {
        if (part != null)
            RunOnMainThread(part.Dispose, what);
    }

    private static void RunOnMainThread(Action action, string what)
    {
        try
        {
            if (Framework.IsInFrameworkUpdateThread)
                action();
            else if (!Framework.RunOnFrameworkThread(action).Wait(TimeSpan.FromSeconds(5)))
                Log.Error($"Timed out while cleaning up {what}.");
        }
        catch (Exception ex)
        {
            Log.Error(ex, $"Failed while cleaning up {what}.");
        }
    }

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("speed", StringComparison.OrdinalIgnoreCase))
        {
            SpeedTest.Start();
            return;
        }
        if (args.Trim().Equals("loot", StringComparison.OrdinalIgnoreCase))
        {
            LootWindow.Toggle();
            return;
        }
        if (args.Trim().Equals("setup", StringComparison.OrdinalIgnoreCase))
            SetupWindow.Start();
        else
            ToggleMainUi();
    }
    
    // The setup window first, as long as the setup is not finished.
    public void ToggleMainUi()
    {
        if (Configuration.SetupWanted)
            SetupWindow.Start();
        else if (MainWindow is { IsOpen: true, Minimized: true })
            MainWindow.Minimized = false;
        else
            MainWindow.Toggle();
    }

    public void OpenMainUi()
    {
        MainWindow.IsOpen = true;
        MainWindow.Minimized = false;
    }
}
