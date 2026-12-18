using System;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// READ-ONLY: while the game's action tooltip ("ActionDetail") is open, writes down every piece of it
// (with the text of text pieces) and which action is hovered. Shown in the Inspector tab.
// Step 1 of "action ID in tooltips": find which text piece holds the name line before writing anything.
// It never follows image/texture pointers (that crashed the hotbar Inspector, 2026-12-14).
public unsafe class TooltipInspector : IDisposable
{
    private const string AddonName = "ActionDetail";

    private string lastCapture = "Hover an action on a hotbar to capture its tooltip.";
    private DateTime lastCaptureTime;

    public TooltipInspector()
    {
        Plugin.Framework.Update += OnUpdate;
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("TooltipInspector.OnUpdate");
        try
        {
            var address = Plugin.GameGui.GetAddonByName(AddonName).Address;
            if (address == nint.Zero)
                return;

            var addon = (AtkUnitBase*)address;
            if (!addon->IsVisible || addon->RootNode == null)
                return;

            var hovered = Plugin.GameGui.HoveredAction;
            var sb = new StringBuilder();
            sb.AppendLine($"Hovered action: kind={hovered.DetailKind} base id={hovered.BaseActionId} id={hovered.ActionId}");
            sb.AppendLine($"{AddonName}: size {addon->RootNode->Width}x{addon->RootNode->Height}");
            Dump(&addon->UldManager, sb, 1);

            lastCapture = sb.ToString();
            lastCaptureTime = DateTime.Now;
        }
        catch (Exception ex)
        {
            lastCapture = $"Could not read the tooltip ({ex.GetType().Name}: {ex.Message}).";
        }
    }

    private static void Dump(AtkUldManager* uld, StringBuilder sb, int depth)
    {
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null)
                continue;

            var pad = new string(' ', depth * 2);
            sb.Append($"{pad}{node->Type} #{node->NodeId} vis={node->IsVisible()} pos=({node->X:0},{node->Y:0}) size={node->Width}x{node->Height}");

            if (node->Type == NodeType.Text)
            {
                var text = (AtkTextNode*)node;
                sb.Append($" textColor=({text->TextColor.R},{text->TextColor.G},{text->TextColor.B},{text->TextColor.A})");
                sb.AppendLine();
                sb.AppendLine($"{pad}    text: \"{text->NodeText.ToString().Replace("\n", "\\n")}\"");
            }
            else
            {
                sb.AppendLine();
            }

            if ((ushort)node->Type >= 1000 && depth < 4)
            {
                var inner = ((AtkComponentNode*)node)->Component;
                if (inner != null)
                    Dump(&inner->UldManager, sb, depth + 1);
            }
        }
    }

    public void Draw()
    {
        ImGui.TextWrapped("Read-only. Hover an action on your hotbar: its tooltip is captured here (the last one stays).");
        if (lastCaptureTime != default)
            ImGui.TextDisabled($"Captured at {lastCaptureTime:HH:mm:ss}");

        if (ImGui.Button("Copy tooltip dump"))
            ImGui.SetClipboardText(lastCapture);

        ImGui.TextUnformatted(lastCapture);
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
    }
}
