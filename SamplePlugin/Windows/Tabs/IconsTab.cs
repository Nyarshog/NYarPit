using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Reskin > Icons: one row for each kind of icon: (on/off) name [old] > [new].
public partial class MainWindow
{
    private static readonly string[] JobIconColorNames = ["Custom color", "Role color", "Job color"];

    private bool DrawIcons(IconSkins icons)
    {
        ImGui.Spacing();
        ImGui.TextDisabled("Our own icons instead of the game's. The pictures show your current job.");
        ImGui.Spacing();
        // Not in the game yet: any job as an example.
        var job = Plugin.ObjectTable.LocalPlayer?.ClassJob.RowId ?? 0;
        if (job == 0)
            job = 19;
        var changed = DrawJobIcon("Job 1", "Unit frames (ours: party and alliance, where \"Job icon\" is on)", icons.Job1, job, JobIcons.Framed, JobIconStyle.Sign);
        changed |= DrawJobIcon("Job 2", "Hotbars and cross hotbars (gearsets)", icons.Job2, job, JobIcons.Gearset, JobIconStyle.DarkSquare);
        changed |= DrawJobIcon("Job 3", "Character window, Classes/Jobs", icons.Job3, job, JobIcons.Framed, JobIconStyle.ColorSquare);
        return changed;
    }

    private bool DrawJobIcon(string name, string where, JobIconLook look, uint job, uint oldIcons, JobIconStyle style)
    {
        using var id = ImRaii.PushId(name);
        var scale = ImGuiHelpers.GlobalScale;
        var side = (int)MathF.Round(32 * scale);
        var left = ImGui.GetCursorPosX();
        var top = ImGui.GetCursorPosY();
        var middle = top + (side - ImGui.GetFrameHeight()) / 2f;

        ImGui.SetCursorPosY(middle);
        var changed = Checkbox(name, () => look.Enabled, v => look.Enabled = v);
        Tip(where);

        ImGui.SameLine(left + 80 * scale);
        ImGui.SetCursorPosY(top);
        if (Plugin.TextureProvider.TryGetFromGameIcon(new GameIconLookup(oldIcons + job), out var old))
            ImGui.Image(old.GetWrapOrEmpty().Handle, new Vector2(side));
        else
            ImGui.Dummy(new Vector2(side));
        ImGui.SameLine();
        ImGui.SetCursorPosY(middle);
        ImGui.AlignTextToFramePadding();
        ImGui.Text(">");
        ImGui.SameLine();
        ImGui.SetCursorPosY(top);
        if (plugin.JobIcons.Get(new JobPicture(job, style, side, side, style == JobIconStyle.Sign ? 0 : 1, look.ColorOf(job))) is { } picture)
            ImGui.Image(picture.Handle, new Vector2(side));
        else
            ImGui.Dummy(new Vector2(side));

        using (ImRaii.Disabled(!look.Enabled))
        {
            ImGui.SameLine();
            ImGui.SetCursorPosY(middle);
            var mode = (int)look.ColorMode;
            ImGui.SetNextItemWidth(130 * scale);
            if (ImGui.Combo("##color", ref mode, JobIconColorNames, JobIconColorNames.Length))
            {
                look.ColorMode = (JobIconColor)mode;
                changed = true;
            }
            if (look.ColorMode == JobIconColor.Custom)
            {
                ImGui.SameLine();
                ImGui.SetCursorPosY(middle);
                changed |= Color("##custom", () => look.Color, v => look.Color = v);
            }
            ImGui.SameLine();
            ImGui.SetCursorPosY(middle);
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled(where);
        }
        ImGui.SetCursorPosY(top + side + ImGui.GetStyle().ItemSpacing.Y * 2);
        ImGui.Dummy(Vector2.Zero);
        return changed;
    }
}
