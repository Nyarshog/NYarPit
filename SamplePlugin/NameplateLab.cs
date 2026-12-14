using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Lab, nameplates step 2: adds ONE plain colored bar of our own (KamiToolKit image node) inside the nameplate of
// your current target. The game's own pieces are never changed. The bar is removed on "Remove", when the game
// gives that plate to another character, if the game destroyed it (zone change), and on plugin unload.
public unsafe class NameplateLab : IDisposable
{
    private readonly Plugin plugin;

    // Plate units (a plate is 288x112; the game's HP bar background is at (78,96) 132x16, its click zone
    // on an enemy at (35,79) 217x32). Default: just under the game's bar, so both can be seen.
    private int barX = 78, barY = 114, barWidth = 132, barHeight = 8;
    private Vector3 color = new(0.35f, 1f, 0.5f);
    private float alpha = 1f;
    private bool followHp = true;
    private int parentChoice; // 0 = plate root, 1 = name container (Res #2)

    private OwnPiece? bar;
    private nint barPlate;

    // The character we follow (0 = none). The game hands plates around, so the bar moves to whatever plate
    // this character has right now, and waits (no bar) while it has none.
    private ulong barOwner;
    private string barOwnerName = "";
    private string status = "";

    public NameplateLab(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        StopFollowing("plugin unload");
    }

    public void Draw()
    {
        ImGui.TextWrapped("Nameplate bar: adds one plain bar of our own inside your target's nameplate. " +
                          "The game's own pieces are not touched. Plate units: a plate is 288x112, the game's HP bar is at (78,96) 132x16.");
        ImGui.Spacing();

        if (!Plugin.KamiReady)
        {
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f),
                Plugin.KamiInit is { IsFaulted: true } ? "KamiToolKit failed to start, see /xllog." : "KamiToolKit is starting...");
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var attached = barOwner != 0;

        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(attached))
        {
            ImGui.SetNextItemWidth(220 * scale);
            ImGui.Combo("Attach to##npl", ref parentChoice, "Plate root\0Name container (Res #2)\0");
        }

        ImGui.SetNextItemWidth(220 * scale);
        ImGui.SliderInt("X##npl", ref barX, -100, 300);
        ImGui.SetNextItemWidth(220 * scale);
        ImGui.SliderInt("Y##npl", ref barY, -50, 200);
        ImGui.SetNextItemWidth(220 * scale);
        ImGui.SliderInt("Width##npl", ref barWidth, 1, 400);
        ImGui.SetNextItemWidth(220 * scale);
        ImGui.SliderInt("Height##npl", ref barHeight, 1, 100);
        if (ImGui.Button("Same place as the game's bar##npl"))
        {
            barX = 78; barY = 96; barWidth = 132; barHeight = 16;
        }
        ImGui.SameLine();
        if (ImGui.Button("Just under it##npl"))
        {
            barX = 78; barY = 114; barWidth = 132; barHeight = 8;
        }

        ImGui.ColorEdit3("Color##npl", ref color, ImGuiColorEditFlags.NoInputs);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(150 * scale);
        ImGui.SliderFloat("Strength##npl", ref alpha, 0f, 1f, "%.2f");
        ImGui.Checkbox("Width follows the target's HP##npl", ref followHp);
        ImGui.TextDisabled("Tip: Ctrl+click a slider to type an exact number.");
        ImGui.Spacing();

        if (!attached)
        {
            if (ImGui.Button("Add bar to my target's nameplate"))
                Plugin.Framework.RunOnFrameworkThread(AddBar);
        }
        else
        {
            if (ImGui.Button("Remove bar"))
                Plugin.Framework.RunOnFrameworkThread(() => StopFollowing("button"));
            ImGui.SameLine();
            ImGui.TextDisabled($"on {barOwnerName}'s plate");
        }

        if (status != "")
            ImGui.TextWrapped(status);
    }

    // ---------- Game side (main thread only) ----------

    // Button: start following the current target.
    private void AddBar()
    {
        if (barOwner != 0)
            return;

        var target = Plugin.TargetManager.Target;
        if (target == null)
        {
            status = "No target.";
            return;
        }

        barOwner = target.GameObjectId;
        barOwnerName = target.Name.TextValue;
        Plugin.Log.Information($"NameplateLab: following {barOwnerName} ({(parentChoice == 0 ? "plate root" : "name container")}).");
        Follow();
        if (bar == null && barOwner != 0)
            status = $"Following {barOwnerName}: no nameplate right now, the bar will show when it gets one.";
    }

    // Puts our bar on the plate the followed character has right now (moving it if needed).
    private void Follow()
    {
        var plateAddress = plugin.NameplateInspector.PlateOf(barOwner);

        if (bar != null && (bar.Gone || plateAddress != barPlate))
            DropBar(bar.Gone ? "the game removed the plate" : plateAddress == nint.Zero ? "no plate right now" : "moved to another plate");

        if (bar == null && plateAddress != nint.Zero)
            AttachTo(plateAddress);

        ApplyLook();
    }

    private void AttachTo(nint plateAddress)
    {
        try
        {
            var plate = PlateAt(plateAddress);
            if (plate == null)
                return;

            var parent = ParentOf(plate);
            if (parent == null)
            {
                status = "Could not find where to attach inside the plate.";
                return;
            }

            // A fresh texture each time: the node takes it over and frees it with itself.
            var white = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(4, 4), WhitePixels(), "N'yar'pit white");

            var node = new OwnPiece
            {
                Size = new Vector2(barWidth, barHeight),
                Position = new Vector2(barX, barY),
            };
            node.WrapMode = KamiToolKit.Core.Enums.WrapMode.Stretch;
            node.LoadTexture(white);
            node.TextureSize = new Vector2(4, 4);
            node.TextureCoordinates = Vector2.Zero;
            // Plate root: the component's first piece is the click zone (Collision #11), so attach BESIDE it
            // (same level as the game's pieces), not inside it: inside, our bar was shifted by the zone's position (35,79).
            // Name container: inside it, as its last child.
            node.AttachNode(parent, parentChoice == 0 ? KamiToolKit.Core.Enums.NodePosition.AfterAllSiblings : KamiToolKit.Core.Enums.NodePosition.AsLastChild);

            bar = node;
            barPlate = plateAddress;
            status = $"Bar on {barOwnerName}'s nameplate.";
            Plugin.Log.Information($"NameplateLab: bar attached to {barOwnerName}'s plate.");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "NameplateLab: attaching the bar failed, stopping.");
            StopFollowing("error");
            status = "Adding failed, see /xllog.";
        }
    }

    // Takes our bar off (keeps following the character).
    private void DropBar(string why)
    {
        if (bar == null)
            return;

        try
        {
            // Dispose also detaches. Skip if the game already destroyed it.
            if (!bar.Gone)
                bar.Dispose();
            Plugin.Log.Information($"NameplateLab: bar taken off ({why}).");
            status = $"Following {barOwnerName}: bar taken off ({why}), waiting for a plate.";
        }
        catch (Exception ex)
        {
            status = "Removing failed, see /xllog.";
            Plugin.Log.Error(ex, "NameplateLab: removing the bar failed.");
        }

        bar = null;
        barPlate = nint.Zero;
    }

    private void StopFollowing(string why)
    {
        DropBar(why);
        if (barOwner != 0)
            Plugin.Log.Information($"NameplateLab: stopped following {barOwnerName} ({why}).");
        barOwner = 0;
        status = $"Bar removed ({why}).";
    }

    private void OnUpdate(IFramework framework)
    {
        if (barOwner == 0)
            return;

        try
        {
            Follow();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "NameplateLab: update failed, removing the bar.");
            StopFollowing("error");
        }
    }

    // Only ever changes OUR bar.
    private void ApplyLook()
    {
        if (bar == null)
            return;

        bar.MultiplyColor = Vector3.Zero;
        bar.AddColor = color;
        bar.Alpha = Math.Clamp(alpha, 0f, 1f);

        var width = (float)barWidth;
        if (followHp && FindOwner() is IBattleChara chara && chara.MaxHp > 0)
            width = MathF.Max(1f, barWidth * chara.CurrentHp / (float)chara.MaxHp);

        var size = new Vector2(width, barHeight);
        if (bar.Size != size)
            bar.Size = size;

        var position = new Vector2(barX, barY);
        if (bar.Position != position)
            bar.Position = position;
    }

    private IGameObject? FindOwner()
    {
        foreach (var obj in Plugin.ObjectTable)
        {
            if (obj.GameObjectId == barOwner)
                return obj;
        }
        return null;
    }

    // Only accept an address that really is one of the game's plates right now.
    private static AddonNamePlate.NamePlateObject* PlateAt(nint wanted)
    {
        if (wanted == nint.Zero)
            return null;

        var address = Plugin.GameGui.GetAddonByName("NamePlate").Address;
        if (address == nint.Zero)
            return null;

        var addon = (AddonNamePlate*)address;
        if (addon->NamePlateObjectArray == null)
            return null;

        for (var i = 0; i < AddonNamePlate.NumNamePlateObjects; i++)
        {
            var p = &addon->NamePlateObjectArray[i];
            if ((nint)p == wanted)
                return p;
        }

        return null;
    }

    private AtkResNode* ParentOf(AddonNamePlate.NamePlateObject* plate)
    {
        if (parentChoice == 1)
            return plate->NameContainer;

        var root = plate->RootComponentNode;
        if (root == null || root->Component == null)
            return null;
        return root->Component->UldManager.RootNode;
    }

    private static byte[] WhitePixels()
    {
        var pixels = new byte[4 * 4 * 4];
        Array.Fill(pixels, (byte)255);
        return pixels;
    }
}
