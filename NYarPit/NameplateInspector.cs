using System;
using System.Collections.Generic;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.NamePlate;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// READ-ONLY nameplate inspector (Inspector tab). Step 1 of native nameplates.
// - Which plates are in use and which character each belongs to (from Dalamud's nameplate service).
// - For one plate (your target's by default): the game's named parts (name text, HP bar pieces, click zone)
//   and every piece inside the plate, with position, size, visibility, transparency and text.
// It never follows image/texture pointers (that crashed the hotbar Inspector, 2026-12-14).
public unsafe class NameplateInspector : IDisposable
{
    private readonly record struct PlateInfo(ulong ObjectId, string Name, string Kind, nint PlateAddress, int IconId, int MarkerId, string Title, bool TitleAbove, string Tag, bool HasStatus, string Shown);

    // Plate address -> who it belongs to. Refreshed by the nameplate service.
    private Dictionary<nint, PlateInfo> plates = new();

    private bool followTarget = true;
    private nint pickedPlate;
    private string lastDump = "";

    public NameplateInspector()
    {
        Plugin.NamePlateGui.OnPostDataUpdate += OnPostDataUpdate;
    }

    private void OnPostDataUpdate(INamePlateUpdateContext context, IReadOnlyList<INamePlateUpdateHandler> handlers)
    {
        try
        {
            // A "full update" lists every plate; other updates list only the plates that changed,
            // so keep what we knew about the others.
            var next = context.IsFullUpdate ? new Dictionary<nint, PlateInfo>() : new Dictionary<nint, PlateInfo>(plates);
            foreach (var h in handlers)
            {
                var name = h.GameObject?.Name.TextValue ?? "(no object)";
                next[h.NamePlateObjectAddress] = new PlateInfo(h.GameObjectId, name, h.NamePlateKind.ToString(), h.NamePlateObjectAddress, h.NameIconId, h.MarkerIconId,
                                                                h.DisplayTitle ? h.Title.TextValue.Trim() : "", h.IsPrefixTitle, h.FreeCompanyTag.TextValue.Trim(),
                                                                h.GetFieldAsSpan(NamePlateStringField.StatusPrefix).Length > 0,
                                                                h.GameObject is { } thing && (thing.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Companion || thing is not Dalamud.Game.ClientState.Objects.Types.ICharacter)
                                                                    ? h.Name.TextValue.Replace('\n', ' ').Trim() : "");
            }
            plates = next;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NameplateInspector: could not read nameplate data.");
        }
    }

    // Which plate (address) belongs to a character right now, or 0. Used by the nameplate lab.
    public nint PlateOf(ulong objectId)
    {
        foreach (var info in plates.Values)
        {
            if (info.ObjectId == objectId)
                return info.PlateAddress;
        }
        return nint.Zero;
    }

    // Who a plate belongs to right now (0 = nobody known).
    public ulong OwnerOf(nint plate) => plates.TryGetValue(plate, out var info) ? info.ObjectId : 0;

    // The icon the game shows left of the name on that plate (0 = none known).
    public int IconOf(nint plate) => plates.TryGetValue(plate, out var info) ? info.IconId : 0;

    // The big marker above the head (quests and so on), 0 = none. The game writes it again every frame.
    public int MarkerOf(nint plate) => plates.TryGetValue(plate, out var info) ? info.MarkerId : 0;

    // The game shows an online status icon (busy, away...) before the name on that plate.
    public bool HasStatus(nint plate) => plates.TryGetValue(plate, out var info) && info.HasStatus;

    // The title the game shows for that plate ("" = none), and whether it goes above the name.
    public (string Text, bool Above) TitleOf(nint plate) => plates.TryGetValue(plate, out var info) ? (info.Title, info.TitleAbove) : ("", false);

    // Minions and objects: the name as the game writes it on the plate ("" = not known).
    public string ShownNameOf(nint plate) => plates.TryGetValue(plate, out var info) ? info.Shown : "";

    // The free company tag the game shows after the name, with its marks ("" = none).
    public string TagOf(nint plate) => plates.TryGetValue(plate, out var info) ? info.Tag : "";

    public void Draw()
    {
        ImGui.TextWrapped("Read-only. Shows the game's nameplates and what is inside one of them.");

        var address = Plugin.GameGui.GetAddonByName("NamePlate").Address;
        if (address == nint.Zero)
        {
            ImGui.TextDisabled("The NamePlate window is not loaded.");
            return;
        }

        var addon = (AddonNamePlate*)address;
        var current = plates;
        ImGui.Text($"Plates known: {current.Count}");

        ImGui.Checkbox("Follow my target", ref followTarget);

        if (followTarget)
        {
            var target = Plugin.TargetManager.Target;
            pickedPlate = nint.Zero;
            if (target != null)
            {
                foreach (var info in current.Values)
                {
                    if (info.ObjectId == target.GameObjectId)
                        pickedPlate = info.PlateAddress;
                }
            }
            if (pickedPlate == nint.Zero)
                ImGui.TextDisabled(target == null ? "No target." : "Your target has no plate right now.");
        }
        else
        {
            using (var list = Dalamud.Interface.Utility.Raii.ImRaii.ListBox("Plates", new System.Numerics.Vector2(-1, 140)))
            {
                if (list.Success)
                {
                    foreach (var info in current.Values)
                    {
                        if (ImGui.Selectable($"{info.Name}  ({info.Kind}{TypeName(addon, info)})##{info.PlateAddress}", info.PlateAddress == pickedPlate))
                            pickedPlate = info.PlateAddress;
                    }
                }
            }
        }

        // Only use a plate that really is one of the game's plates right now.
        var plate = FindPlate(addon, pickedPlate, out var index);
        if (plate == null)
            return;

        current.TryGetValue(pickedPlate, out var picked);
        var dump = Dump(plate, index, picked);
        lastDump = dump;

        if (ImGui.Button("Copy nameplate dump"))
            ImGui.SetClipboardText(lastDump);
        ImGui.TextUnformatted(dump);
    }

    private static string TypeLabel(NameplateType? type) => type is { } t ? NameplateTypes.Label(t) : "none (the game's nameplate stays)";

    // Our own type (Nameplates sub-tab) for the list, when the character has HP.
    private static string TypeName(AddonNamePlate* addon, PlateInfo info)
    {
        if (Plugin.ObjectTable.SearchById(info.ObjectId) is not { } owner)
            return "";
        var plate = FindPlate(addon, info.PlateAddress, out _);
        return plate == null ? "" : ", " + TypeLabel(NameplateTypes.Of(plate->NamePlateKind, plate->UseAttackCursor, owner));
    }

    // How the type was decided: the game's plate label, the character's status marks and NPC sub-kind.
    private static string TypeLine(AddonNamePlate.NamePlateObject* p, ulong objectId)
    {
        var obj = Plugin.ObjectTable.SearchById(objectId);
        if (obj == null)
            return "  our type: none (nobody known)";
        var type = TypeLabel(NameplateTypes.Of(p->NamePlateKind, p->UseAttackCursor, obj));
        if (obj is not Dalamud.Game.ClientState.Objects.Types.ICharacter owner)
            return $"  our type: {type}, objectKind={obj.ObjectKind} subKind={obj.SubKind}";
        return $"  our type: {type}, objectKind={owner.ObjectKind} subKind={owner.SubKind} statusFlags=[{owner.StatusFlags}] hp={owner.CurrentHp}/{owner.MaxHp} dead={owner.IsDead}";
    }

    private static AddonNamePlate.NamePlateObject* FindPlate(AddonNamePlate* addon, nint wanted, out int index)
    {
        index = -1;
        if (wanted == nint.Zero || addon->NamePlateObjectArray == null)
            return null;

        for (var i = 0; i < AddonNamePlate.NumNamePlateObjects; i++)
        {
            var p = &addon->NamePlateObjectArray[i];
            if ((nint)p == wanted)
            {
                index = i;
                return p;
            }
        }

        return null;
    }

    private static string Dump(AddonNamePlate.NamePlateObject* p, int index, PlateInfo info)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Plate #{index}: {info.Name} ({info.Kind}), object id {info.ObjectId:X}");
        sb.AppendLine(TypeLine(p, info.ObjectId));
        sb.AppendLine($"  title=\"{info.Title}\" above={info.TitleAbove} fcTag=\"{info.Tag}\" iconId={info.IconId} markerId={info.MarkerId} statusIcon={info.HasStatus} onlineStatus={(Plugin.ObjectTable.SearchById(info.ObjectId) as Dalamud.Game.ClientState.Objects.Types.ICharacter)?.OnlineStatus.RowId} npcId={Plugin.ObjectTable.SearchById(info.ObjectId)?.BaseId} typeIcon={(Plugin.ObjectTable.SearchById(info.ObjectId) is { ObjectKind: Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc } npc ? NpcServices.IconOf(npc.BaseId) : 0)}");
        sb.AppendLine($"  kind={p->NamePlateKind} visible={p->IsVisible} clickThrough={p->ClickThrough} attackCursor={p->UseAttackCursor} pvpEnemy={p->IsPvpEnemy} textW/H={p->TextW}x{p->TextH} hpLabelState={p->HPLabelState}");
        sb.AppendLine("Named parts:");
        Line(sb, "  Name container", p->NameContainer);
        Line(sb, "  Name text", (AtkResNode*)p->NameText);
        Line(sb, "  Name icon", (AtkResNode*)p->NameIcon);
        Line(sb, "  Marker icon", (AtkResNode*)p->MarkerIcon);
        Line(sb, "  HP bar background", (AtkResNode*)p->GaugeBackground);
        Line(sb, "  HP bar fill", (AtkResNode*)p->GaugeFill);
        Line(sb, "  HP bar container", (AtkResNode*)p->GaugeContainer);
        Line(sb, "  Click zone (nameplate)", (AtkResNode*)p->NameplateCollision);
        Line(sb, "  Click zone (marker)", (AtkResNode*)p->MarkerCollision);

        var root = p->RootComponentNode;
        if (root != null)
        {
            sb.AppendLine($"All pieces (plate root: {Describe((AtkResNode*)root)}):");
            var component = root->Component;
            if (component != null)
                DumpNodes(&component->UldManager, sb, 1);
        }

        return sb.ToString();
    }

    private static void Line(StringBuilder sb, string label, AtkResNode* node)
    {
        sb.AppendLine(node == null ? $"{label}: none" : $"{label}: {node->Type} #{node->NodeId} {Describe(node)}");
    }

    private static string Describe(AtkResNode* n)
    {
        var s = $"vis={n->IsVisible()} alpha2={n->Alpha_2} pos=({n->X:0.#},{n->Y:0.#}) screen=({n->ScreenX:0.#},{n->ScreenY:0.#}) size={n->Width}x{n->Height} scale=({n->ScaleX:0.##},{n->ScaleY:0.##}) " +
                $"rgba=({n->Color.R},{n->Color.G},{n->Color.B},{n->Color.A}) add=({n->AddRed},{n->AddGreen},{n->AddBlue}) mul=({n->MultiplyRed},{n->MultiplyGreen},{n->MultiplyBlue}) flags=[{n->NodeFlags}]";

        if (n->Type == NodeType.Image)
        {
            var image = (AtkImageNode*)n;
            s += $" part={image->PartId}";
        }
        else if (n->Type == NodeType.Text)
        {
            var text = (AtkTextNode*)n;
            s += $" textColor=({text->TextColor.R},{text->TextColor.G},{text->TextColor.B},{text->TextColor.A}) text=\"{text->NodeText.ToString().Replace("\n", "\\n")}\"";
        }

        return s;
    }

    private static void DumpNodes(AtkUldManager* uld, StringBuilder sb, int depth)
    {
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null)
                continue;

            sb.AppendLine($"{new string(' ', depth * 2)}{node->Type} #{node->NodeId} {Describe(node)}");

            if ((ushort)node->Type >= 1000 && depth < 4)
            {
                var inner = ((AtkComponentNode*)node)->Component;
                if (inner != null)
                    DumpNodes(&inner->UldManager, sb, depth + 1);
            }
        }
    }

    public void Dispose()
    {
        Plugin.NamePlateGui.OnPostDataUpdate -= OnPostDataUpdate;
    }
}
