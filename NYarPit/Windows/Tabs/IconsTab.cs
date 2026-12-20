using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Reskin > Icons: one row for each set of icons: (on/off) name [old] > one of our three looks.
public partial class MainWindow
{
    private static readonly string[] JobIconColorNames = ["Custom color", "Role color", "Job color"];
    private static readonly (JobIconStyle Style, string Tip)[] JobIconStyles =
    [
        (JobIconStyle.Sign, "Only the symbol"),
        (JobIconStyle.DarkSquare, "Colored symbol on a dark square"),
        (JobIconStyle.ColorSquare, "Light symbol on a colored square"),
    ];

    private bool DrawIcons(IconSkins icons)
    {
        ImGui.Spacing();
        ImGui.TextDisabled(Lang.Of("The game uses several sets of job icons. Pick a look for each of them: the pictures show your current job."));
        ImGui.Spacing();
        // Not in the game yet: any job as an example.
        var job = Plugin.ObjectTable.LocalPlayer?.ClassJob.RowId ?? 0;
        if (job == 0)
            job = 19;
        var character = plugin.JobIconWindows.CharacterSet;
        string With(string places, uint set) => character != set ? places : places.Length == 0 ? Lang.Of("Character window") : Lang.With($"{Lang.Of(places)}, Character window");

        var changed = DrawJobIcon("Unit Frames", "The party and alliance frames of Unit Frames, the Damage Meter and the XP Bar", icons.Units, job, JobIcons.Framed);
        changed |= DrawJobIcon("Job 1", With("Search Info, Desynthesis, Crafting Log, Hunting Log, Collectables", JobIcons.Plain), icons.Plain, job, JobIcons.Plain);
        changed |= DrawJobIcon("Job 2", With("Duty Finder", JobIcons.Framed), icons.Framed, job, JobIcons.Framed);
        changed |= DrawJobIcon("Job 3", With("Nameplates", JobIcons.Nameplate), icons.Nameplate, job, JobIcons.Nameplate);
        changed |= DrawJobIcon("Job 4", With("Gearsets on hotbars and cross hotbars", JobIcons.Gearset), icons.Gearset, job, JobIcons.Gearset);
        changed |= DrawJobIcon("Character", "The top of the Character window: your own job", icons.Character, job, JobIcons.Plain);
        using (ImRaii.PushIndent())
            changed |= Checkbox("Job name in the same color", () => icons.CharacterName, v => icons.CharacterName = v);
        ImGui.Spacing();
        changed |= DrawJobIcon("Tooltips", "The job at the bottom of action tooltips", icons.Tooltip, job, JobIcons.Framed);
        changed |= DrawJobIcon("Text", "The job menu of shops", icons.Text, job, 0);
        changed |= Checkbox("Roles", () => icons.Roles, v => icons.Roles = v);
        ImGui.TextDisabled(Lang.Of("In the Party Finder: flat squares in the color of the role, with the job of those who joined. Also for the party bonus."));
        ImGui.Spacing();
        if (character == 0)
            ImGui.TextDisabled(Lang.Of("Which set does the Character window use? Open Classes/Jobs in it once, and it is added above."));
        ImGui.TextDisabled(Lang.Of("Windows that are not named here keep the game's icons."));
        return changed;
    }

    private bool DrawJobIcon(string name, string where, JobIconLook look, uint job, uint oldIcons)
    {
        using var id = ImRaii.PushId(name);
        var scale = ImGuiHelpers.GlobalScale;
        var side = (int)MathF.Round(32 * scale);
        var left = ImGui.GetCursorPosX();
        var top = ImGui.GetCursorPosY();
        var middle = top + (side - ImGui.GetFrameHeight()) / 2f;

        ImGui.SetCursorPosY(middle);
        var changed = Checkbox(name, () => look.Enabled, v => look.Enabled = v);

        ImGui.SameLine(left + 115 * scale);
        ImGui.SetCursorPosY(top);
        if (oldIcons == 0 && plugin.TextJobIcons.GameIconOf(job) is { } inText)
            ImGui.Image(Plugin.TextureProvider.GetFromGame(inText.File).GetWrapOrEmpty().Handle, new Vector2(side), inText.From, inText.To);
        else if (oldIcons != 0 && Plugin.TextureProvider.TryGetFromGameIcon(new GameIconLookup(oldIcons + job), out var old))
            ImGui.Image(old.GetWrapOrEmpty().Handle, new Vector2(side));
        else
            ImGui.Dummy(new Vector2(side));
        ImGui.SameLine();
        ImGui.SetCursorPosY(middle);
        ImGui.AlignTextToFramePadding();
        ImGui.Text(">");

        using (ImRaii.Disabled(!look.Enabled))
        {
            foreach (var (style, tip) in JobIconStyles)
            {
                ImGui.SameLine();
                ImGui.SetCursorPosY(middle);
                var pick = ImGui.RadioButton($"##{style}", look.Style == style);
                var over = ImGui.IsItemHovered();
                ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
                ImGui.SetCursorPosY(top);
                if (plugin.JobIcons.Get(look.CopyWith(style).PictureOf(job, side, side)) is { } picture)
                    ImGui.Image(picture.Handle, new Vector2(side));
                else
                    ImGui.Dummy(new Vector2(side));
                pick |= look.Enabled && ImGui.IsItemClicked();
                if (over || ImGui.IsItemHovered())
                    ImGui.SetTooltip(Lang.Of(tip));
                if (!pick || look.Style == style)
                    continue;
                look.Style = style;
                changed = true;
            }
            ImGui.SameLine();
            ImGui.SetCursorPosY(middle);
            var mode = (int)look.ColorMode;
            ImGui.SetNextItemWidth(130 * scale);
            if (ImGui.Combo("##color", ref mode, Lang.List(JobIconColorNames), JobIconColorNames.Length))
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
        }
        ImGui.SetCursorPosY(top + side + ImGui.GetStyle().ItemSpacing.Y);
        ImGui.TextDisabled(where.Length > 0 ? Lang.With($"Used in: {Lang.Of(where)}") : Lang.Of("Used in: nothing that can be replaced yet"));
        ImGui.Spacing();
        return changed;
    }
}
