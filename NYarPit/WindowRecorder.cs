using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// Inspector > "Window recorder": writes every piece of the game windows that are open to a file, at once or a few seconds after
// the button (so there is time to open a menu in that window). Each recording is added to the same file. Only reads.
public sealed unsafe class WindowRecorder
{
    private const int WaitSeconds = 8;
    private const int DeepestLevel = 8;
    private const uint MostNodeId = 1_000_000; // higher ones are pieces of plugins, ours too
    private const string Heading = "######## ";

    private long writeAt;
    private string result = "", note = "";
    private List<string>? recorded; // the headings in the file

    private static string FilePath => Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "window-records.txt");

    public void Draw()
    {
        ImGui.TextWrapped("Writes down what the open game windows are made of. Every recording is added to the same file. Best with only the window you mean open.");
        ImGui.InputText("Note (what looks wrong, not needed)", ref note, 200);
        if (writeAt == 0)
        {
            if (AddButton("Record now"))
                result = Write();
            ImGui.SameLine();
            if (AddButton($"Record in {WaitSeconds} seconds"))
            {
                writeAt = Environment.TickCount64 + WaitSeconds * 1000;
                result = "";
            }
        }
        else
        {
            var left = writeAt - Environment.TickCount64;
            ImGui.Text($"Open the menu or drop down now and leave it open: {Math.Max(0, left / 1000 + 1)}");
            if (left <= 0)
            {
                writeAt = 0;
                result = Write();
            }
        }
        if (result != "")
            ImGui.TextWrapped(result);

        recorded ??= ReadHeadings();
        if (recorded.Count == 0)
            return;
        ImGui.Separator();
        ImGui.Text($"Recorded so far: {recorded.Count}");
        foreach (var line in recorded)
            ImGui.BulletText(line.Replace("%", "%%"));
        if (RemoveButton("Remove all recordings"))
        {
            try
            {
                File.Delete(FilePath);
                result = "";
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "Window recorder: the file could not be removed.");
            }
            recorded = null;
        }
    }

    private static bool AddButton(string label) => ColoredButton(label, 0xFF70E070);
    private static bool RemoveButton(string label) => ColoredButton(label, 0xFF7070FF);

    private static bool ColoredButton(string label, uint color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        var pressed = ImGui.Button(label);
        ImGui.PopStyleColor();
        return pressed;
    }

    private static List<string> ReadHeadings()
    {
        var lines = new List<string>();
        try
        {
            if (File.Exists(FilePath))
                foreach (var line in File.ReadLines(FilePath))
                    if (line.StartsWith(Heading, StringComparison.Ordinal))
                        lines.Add(line[Heading.Length..]);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Window recorder: the file could not be read.");
        }
        return lines;
    }

    private string Write()
    {
        try
        {
            var sb = new StringBuilder();
            var found = new List<string>();
            var units = &RaptureAtkUnitManager.Instance()->AllLoadedUnitsList;
            for (var i = 0; i < units->Count; i++)
            {
                // Also those without a frame: the pages of the Character window and the bags' slots are windows of their own.
                var addon = units->Entries[i].Value;
                if (addon == null || !addon->IsReady || !addon->IsVisible || (addon->WindowNode == null && AlwaysThere(addon->NameString)))
                    continue;
                found.Add(addon->NameString);
                Describe(addon, sb);
            }

            // In case it was left out: the names of all open ones.
            sb.Append("==== open windows:");
            for (var i = 0; i < units->Count; i++)
            {
                var unit = units->Entries[i].Value;
                if (unit != null && unit->IsVisible)
                    sb.Append(' ').Append(unit->NameString);
            }
            sb.AppendLine();

            var heading = found.Count > 0 ? string.Join(", ", found) : "no window";
            if (Plugin.TargetManager.Target is { } target)
                heading += $" | target: {target.Name.TextValue}";
            if (note.Trim() != "")
                heading += $" | {note.Trim()}";
            File.AppendAllText(FilePath, $"{Heading}{heading}\n{sb}\n");
            recorded = null;
            note = "";
            return found.Count > 0 ? "Done." : "No window was open. The names of everything open are recorded.";
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Window recorder failed.");
            return "Failed, see /xllog.";
        }
    }

    // Everything one window is made of. Also used by WindowCollector.
    public static void Describe(AtkUnitBase* addon, StringBuilder sb)
    {
        sb.AppendLine($"==== {addon->NameString} at {addon->X},{addon->Y} scale {addon->Scale}");
        WriteValues(addon, sb);
        WritePieces(&addon->UldManager, sb, 1);
    }

    // The HUD, nameplates, chat and plugins' overlays.
    public static bool AlwaysThere(string name)
        => (name.StartsWith('_') && !name.StartsWith("_Tofu", StringComparison.Ordinal)) || // those are the strategy board editor
            name.StartsWith("KTK_", StringComparison.Ordinal) || name.StartsWith("ChatLog", StringComparison.Ordinal)
           || name is "NamePlate" or "ScreenText" or "ScenarioTree" or "CastBarEnemy" or "Hud" or "HudLayout";

    // The numbers and texts the game gave the window.
    private static void WriteValues(AtkUnitBase* addon, StringBuilder sb)
    {
        for (var i = 0; i < addon->AtkValuesCount && addon->AtkValues != null; i++)
        {
            ref var value = ref addon->AtkValues[i];
            if (value.Type is AtkValueType.Int or AtkValueType.UInt && value.Int != 0)
                sb.AppendLine($"  value {i} = {value.Int}");
            else if (value.Type == AtkValueType.ManagedString && value.String.HasValue)
                sb.AppendLine($"  value {i} = \"{Readable(value.String.AsSpan())}\"");
            else if (value.Type is AtkValueType.String or AtkValueType.ConstString)
                sb.AppendLine($"  value {i} = a text"); // not the window's own copy, so it may be gone: not read
        }
    }

    private static void WritePieces(AtkUldManager* uld, StringBuilder sb, int depth)
    {
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null || node->NodeId >= MostNodeId)
                continue;
            var part = (ushort)node->Type >= 1000 ? ((AtkComponentNode*)node)->Component : null;
            sb.Append(' ', depth * 2).Append($"#{node->NodeId} {node->Type}{(part == null ? "" : $" ({part->GetComponentType()})")} at {node->X},{node->Y} {node->Width}x{node->Height} {(node->IsVisible() ? "" : "HIDDEN ")}alpha={node->Color.A}");
            if (node->ParentNode != null)
                sb.Append($" in #{node->ParentNode->NodeId}"); // its place counts from there
            if (node->Type == NodeType.Image)
                sb.Append(' ').Append(HotbarInspector.TextureInfo((AtkImageNode*)node, false)); // never its file: that crashed the game
            else if (node->Type == NodeType.Text)
                sb.Append($" \"{Readable(((AtkTextNode*)node)->NodeText.AsSpan())}\"");
            sb.AppendLine();

            if (part != null && depth < DeepestLevel)
                WritePieces(&part->UldManager, sb, depth + 1);
        }
    }

    // Icons and colors inside a text are special bytes: shown as numbers.
    private static string Readable(ReadOnlySpan<byte> text)
    {
        var sb = new StringBuilder();
        foreach (var b in text)
            sb.Append(b is >= 0x20 and < 0x7F ? ((char)b).ToString() : $"[{b:X2}]");
        return sb.ToString();
    }
}
