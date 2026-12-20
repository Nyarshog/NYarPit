using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace NYarPit.Windows;

// The main window made small (owner, 2026-12-20): only the pit in a square, where the window's upper left corner was. A click opens the
// window there again, dragging moves the square. The main window counts as open all the time, so what is unlocked for moving stays so.
public sealed class MiniWindow : Window
{
    private readonly Plugin plugin;
    private Vector2? place; // where the square goes next
    private Vector2 last; // where it was when the window opened again
    private Vector2 openedAt = new(float.NaN);

    // A window near the edge of the screen opens a bit further in. Not moved since then: the square goes back to where it was.
    public MiniWindow(Plugin plugin)
        : base("N'yar'pit##MiniWindow", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse
                                        | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoFocusOnAppearing)
    {
        this.plugin = plugin;
        RespectCloseHotkey = false; // Escape is for the game
        DisableWindowSounds = true;
        DisableFadeInFadeOut = true;
    }

    public void Show(Vector2 window)
    {
        place = window == openedAt ? last : window;
        IsOpen = true;
    }

    // Where the main window goes: at the square, but on the screen.
    public Vector2 Leave(Vector2 size)
    {
        IsOpen = false;
        var screen = ImGuiHelpers.MainViewport;
        openedAt = Theme.Snap(Vector2.Max(screen.Pos, Vector2.Min(last, screen.Pos + screen.Size - size)));
        return openedAt;
    }

    public override bool DrawConditions() => plugin.MainWindow.IsOpen;

    public override void PreDraw()
    {
        plugin.Theme.Push();
        ImGui.SetNextWindowSize(new Vector2(Side));
        if (place is { } at)
            ImGui.SetNextWindowPos(at);
        place = null;
    }

    public override void PostDraw() => plugin.Theme.Pop();

    private static int LogoSide => (int)MathF.Round(ImGui.GetFrameHeight() * 1.15f);
    private static int Side => LogoSide + 2 * (int)MathF.Round(8 * ImGuiHelpers.GlobalScale);

    public override void Draw()
    {
        using var measured = SpeedTest.Of("MiniWindow.Draw");
        last = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        ImGui.PushClipRect(last, last + size, false);
        if (plugin.Theme.LogoButton("open", LogoSide, last, size, "Click: open the window. Drag: move it."))
            plugin.MainWindow.Minimized = false;
        ImGui.PopClipRect();
    }
}
