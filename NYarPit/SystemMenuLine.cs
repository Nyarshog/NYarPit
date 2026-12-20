using System;
using System.Numerics;
using System.Text;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Hooking;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;

namespace NYarPit;

// Our own line in the game's System menu, with the eye of our icon in front. A click opens the plugin's window.
//
// Two hooks, on while the option is on, the same two Dalamud has for its own lines (read in its source, 2026-12-17): the one that
// opens the menu gets a copy of the game's list with our line on top, the one that runs a line only answers for our number.
// Hooks made later go first, so Dalamud puts its two lines above ours. The room for the eye is the game's own empty icon at the
// start of the text (TextJobIcons); the eye is a piece of ours in front of it.
public sealed unsafe class SystemMenuLine : IDisposable
{
    private const int Command = 7_700_078;
    private const string Words = "N'yar'pit Settings";
    private const string Window = "SystemMenu";
    // The list the game hands over: 5 values, then room for 20 numbers, then for 20 texts. The fourth is how many lines there are.
    private const int FirstLine = 5, MostLines = 20, CountPlace = 3;

    private readonly Plugin plugin;
    private readonly Hook<AgentHUD.Delegates.OpenSystemMenu>? open;
    private readonly Hook<UIModule.Delegates.ExecuteMainCommand>? run;
    private byte[] text;
    private OwnPiece? eye;
    private nint eyeText; // the text it is attached to
    private (int W, int H, Vector4 Color)? shown;
    private bool clicked, logged;

    public bool Failed { get; private set; }

    private static byte[] TextNow() => [.. TextJobIcons.EmptyIcon, .. Encoding.UTF8.GetBytes(" " + Lang.Of(Words))];

    public SystemMenuLine(Plugin plugin)
    {
        this.plugin = plugin;
        text = TextNow();
        try
        {
            open = Hooks.At<AgentHUD.Delegates.OpenSystemMenu>((nint)AgentHUD.MemberFunctionPointers.OpenSystemMenu, OnOpen);
            run = Hooks.At<UIModule.Delegates.ExecuteMainCommand>((nint)UIModule.StaticVirtualTablePointer->ExecuteMainCommand, OnRun);
        }
        catch (Exception ex)
        {
            Failed = true;
            Plugin.Log.Error(ex, "SystemMenuLine: could not make the hooks.");
        }
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Window, OnPreDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Window, OnClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    // A menu that is open right now keeps the line until it closes: the game does nothing with a number it does not know.
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnPreDraw);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        open?.Dispose();
        run?.Dispose();
        Remove();
    }

    private void OnOpen(AgentHUD* agent, AtkValue* values, uint count)
    {
        // Dalamud adds two more and stops at 20.
        if (values == null || count == 0 || count + 3 >= MostLines)
        {
            open!.Original(agent, values, count);
            return;
        }
        const int size = FirstLine + (MostLines * 2);
        var ours = stackalloc AtkValue[size];
        new Span<byte>(ours, size * sizeof(AtkValue)).Clear();
        var ready = false;
        try
        {
            for (var i = 0; i < FirstLine; i++)
                ours[i].Copy(&values[i]);
            for (var i = 0; i < count; i++)
            {
                ours[FirstLine + 1 + i].Copy(&values[FirstLine + i]);
                ours[FirstLine + MostLines + 1 + i].Copy(&values[FirstLine + MostLines + i]);
            }
            ours[CountPlace].SetInt((int)count + 1);
            ours[FirstLine].SetInt(Command);
            text = TextNow(); // the language may be another one now
            ours[FirstLine + MostLines].SetManagedString(text);
            ready = true;
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
        if (ready)
            open!.Original(agent, ours, count + 1);
        else
            open!.Original(agent, values, count);
        for (var i = 0; i < size; i++)
            ours[i].Dtor();
    }

    private void OnRun(UIModule* module, uint command)
    {
        if (command == Command)
            clicked = true;
        else
            run!.Original(module, command);
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("SystemMenuLine.OnUpdate");
        try
        {
            var wanted = !Failed && plugin.Configuration.MiscEnabled && plugin.Configuration.MiscSystemMenuLine;
            if (open != null && run != null && open.IsEnabled != wanted)
            {
                if (wanted)
                {
                    run.Enable();
                    open.Enable();
                }
                else
                {
                    open.Disable();
                    run.Disable();
                }
            }
            if (clicked)
                plugin.OpenMainUi();
            clicked = false;

            // The piece is made here, where it goes and whether it shows is decided right before drawing.
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Window).Address;
            var line = wanted && Plugin.KamiReady && addon != null && addon->IsReady && addon->IsVisible && !CopiedLines.Unsafe(addon) ? OurText(addon) : null;
            if (line == null)
                return;
            if (eye is { Gone: true } || eyeText != (nint)line)
                Remove();
            if (eye != null)
                return;
            eye = OwnPieces.NewPiece(); // first, so it is cleaned up if attaching fails
            eye.IsVisible = false;
            eye.AttachNode(&line->AtkResNode, NodePosition.AfterTarget);
            eyeText = (nint)line;
        }
        catch (Exception ex)
        {
            LogOnce(ex);
            Remove();
        }
    }

    private void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("SystemMenuLine.OnPreDraw");
        if (eye is not { Gone: false })
            return;
        try
        {
            var line = OurText((AtkUnitBase*)args.Addon.Address);
            eye.IsVisible = false;
            if (line == null || (nint)line != eyeText || !line->AtkResNode.IsVisible())
                return;
            var node = &line->AtkResNode;
            var scale = new Vector2(node->Transform.M11, node->Transform.M22);
            if (!(scale.X > 0.1f && scale.X < 20f && scale.Y > 0.1f && scale.Y < 20f))
                return;
            var wide = TextJobIcons.StepOf(line);
            var size = new Vector2(wide, wide * 0.7f);
            var (position, box, w, h) = BagSkin.Pixels(new Vector2(node->ScreenX, node->ScreenY), scale, new Vector2(0f, (node->Height - size.Y) / 2f), size);
            var wanted = (w, h, plugin.Configuration.MiscMinimapButton.Color);
            if (shown != wanted)
            {
                eye.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(w, h), PluginIcon.DrawEyeAlone(w, h, wanted.Color), "N'yar'pit eye"));
                eye.TextureSize = new Vector2(w, h);
                shown = wanted;
            }
            OwnPieces.Fit(eye, new Vector2(node->X, node->Y) + position, box, w, h);
            eye.IsVisible = true;
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    // The text of our line: the list is #3, each line a part in it with the text #2 (seen in game, 2026-12-17). Only reads.
    private AtkTextNode* OurText(AtkUnitBase* addon) => OurText(addon, out _);

    // For CharacterMenu: the line itself. Null: not in the menu.
    public AtkResNode* RowIn(AtkUnitBase* addon)
    {
        OurText(addon, out var row);
        return (AtkResNode*)row;
    }

    private AtkTextNode* OurText(AtkUnitBase* addon, out nint line)
    {
        line = 0;
        var list = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, 3));
        if (list == null)
            return null;
        for (var i = 0; i < list->UldManager.NodeListCount; i++)
        {
            var row = list->UldManager.NodeList[i];
            var part = row == null || !row->IsVisible() ? null : NodeLab.ComponentOf(row);
            var found = part == null ? null : NodeLab.FindNode(&part->UldManager, 2);
            if (found != null && found->Type == NodeType.Text && ((AtkTextNode*)found)->NodeText.AsSpan().SequenceEqual(text))
            {
                line = (nint)row;
                return (AtkTextNode*)found;
            }
        }
        return null;
    }

    private void OnClosing(AddonEvent type, AddonArgs args) => Remove();

    private void Remove()
    {
        try
        {
            if (eye is { Gone: false })
                eye.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
        (eye, eyeText, shown) = (null, 0, null);
    }

    private void LogOnce(Exception ex)
    {
        if (!logged)
            Plugin.Log.Error(ex, "SystemMenuLine failed.");
        logged = true;
    }
}
