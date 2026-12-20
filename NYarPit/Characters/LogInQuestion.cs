using System;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Memory;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using Lumina.Excel.Sheets;

namespace NYarPit;

// After a click on a character (CharacterSwitcher) the game asks "Log out and return to the title screen?". The window and its buttons stay the
// game's, only the words become "Log in with <name>?", the name in red. Any other question, such as the one about duty registrations that
// are lost, keeps its own words.
//
// What it writes to the game: the words of that one text (empty, ours are in front). Put back when we stop; otherwise the window is closed.
public sealed unsafe class LogInQuestion : IDisposable
{
    public static readonly Vector4 NameColor = Windows.Theme.Bright; // the plugin's red, light enough to read

    private const string Name = "SelectYesno";
    internal const uint LogOutQuestion = 115; // sheet Addon
    private const float Space = 8f; // on both sides of the name (owner)

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes;
    private byte[]? words; // the game's, while ours are there
    private nint window;
    private bool logged;

    public LogInQuestion(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Name, OnClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        PutBack();
        texts.Dispose();
    }

    private static AddonSelectYesno* Question() => (AddonSelectYesno*)Plugin.GameGui.GetAddonByName(Name).Address;

    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        if (args.Addon.Address != window)
            return;
        words = null;
        window = 0;
        Remove();
    }

    private void OnUpdate(IFramework framework)
    {
        var character = plugin.CharacterSwitcher.Asking;
        if (character == null && words == null)
            return;
        using var measured = SpeedTest.Of("LogInQuestion.OnUpdate");
        try
        {
            var question = Question();
            if (character == null || !Plugin.KamiReady || question == null || !question->AtkUnitBase.IsReady || !question->AtkUnitBase.IsVisible || CopiedLines.Unsafe(&question->AtkUnitBase))
            {
                PutBack();
                return;
            }
            var text = question->PromptText;
            if (text == null)
                return;
            if (words == null || window != (nint)question || text->NodeText.Length > 0)
            {
                var now = text->NodeText.AsSpan().ToArray();
                if (Plain(MemoryHelper.ReadSeStringNullTerminated((nint)text->NodeText.StringPtr.Value).TextValue) != Plain(Plugin.DataManager.GetExcelSheet<Addon>().GetRow(LogOutQuestion).Text.ExtractText()))
                    return;
                words = [.. now, 0];
                window = (nint)question;
                text->SetText("");
            }
            texts.NewFrame(4);
            Draw(text, character.Name);
        }
        catch (Exception ex)
        {
            LogOnce(ex);
            PutBack();
        }
    }

    private void Draw(AtkTextNode* text, string name)
    {
        var node = &text->AtkResNode;
        if (PixelSpace.Of(node->ParentNode) is not { } at)
            return;
        var windows = plugin.Configuration.ReskinWindows;
        var look = windows.Inside;
        var ours = plugin.Configuration.ReskinEnabled && windows.Enabled && !windows.Skip.Contains(Name) && look.Labels;
        var (font, bold) = ours ? (look.Font, look.Bold) : (NameplateFont.Axis, false);
        var size = ours ? BagSkin.SizeOf(text->FontSize, false, look.SizePercent) : text->FontSize;
        var (corner, box, _) = BagSkin.BoxOf(new Vector2(node->X, node->Y), new Vector2(node->Width, node->Height), (int)text->AlignmentType, text->FontSize);
        var color = SkinBoxes.ColorOf(text) with { W = 1f };

        boxes.Begin(node, NodePosition.AfterTarget);
        var x = corner.X;
        // The name stands somewhere else in other languages.
        var around = Lang.Of("Log in with {0} ?").Split("{0}");
        if (around[0].Trim() != "")
            x += Put("start", around[0].Trim(), color) + Space;
        x += Put("name", name, NameColor) + Space;
        Put("end", around[^1].Trim(), color);
        boxes.End();

        float Put(string id, string part, Vector4 tone)
            => boxes.Label(at, id, part, new PixelBox(at.X(x), at.Y(corner.Y), at.X(x + 1000f), at.Y(corner.Y + box.Y)), size, font, bold, tone, PixelTint.None, 0f);
    }

    private void PutBack()
    {
        try
        {
            var question = Question();
            if (words != null && question != null && (nint)question == window && question->PromptText != null && question->PromptText->NodeText.Length == 0)
                fixed (byte* start = words)
                    question->PromptText->SetText(start);
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
        words = null;
        window = 0;
        Remove();
    }

    private void Remove()
    {
        try
        {
            boxes.PutBack(null); // hides no game pieces
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    private static string Plain(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c)));

    private void LogOnce(Exception ex)
    {
        if (!logged)
            Plugin.Log.Error(ex, "LogInQuestion failed.");
        logged = true;
    }
}
