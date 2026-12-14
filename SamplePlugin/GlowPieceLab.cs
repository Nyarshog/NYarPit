using System;
using System.IO;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.UI.Nodes;

namespace SamplePlugin;

// Lab step 2: adds ONE image piece of our own (made with KamiToolKit) inside a hotbar slot.
// The game's own pieces are never changed. Our piece is removed on "Remove", and on plugin unload.
public unsafe class GlowPieceLab : IDisposable
{
    // Inside a slot: slot -> #3 -> #2 -> Res #12 (48x48), which holds the ants (#13). Our piece goes in there too.
    private const string AntsHolderPath = "3/2/12";

    private int hotbar = 2;
    private int slot = 11;
    private string imagePath = "ui/uld/IconA_Frame.tex";
    private int u = 96, v = 96, w = 48, h = 48;
    private bool tint = true;
    private Vector3 color = new(1f, 0.85f, 0.1f);
    private float strength = 1f;

    // Size of our piece on screen, and a nudge. The piece stays centered on the ants box (48x48), then nudged.
    private const int HolderSize = 48;
    private int pieceWidth = 48, pieceHeight = 48;
    private int offsetX, offsetY;

    private OwnPiece? piece;
    private int pieceHotbar, pieceSlot;
    private string status = "";

    public GlowPieceLab()
    {
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        RemovePiece();
    }

    public void Draw()
    {
        ImGui.TextWrapped("Own glow piece: adds one image of our own inside a slot, over the ants. The game's own pieces are not touched. " +
                          "Image = a game path (like ui/uld/IconA_Frame.tex) or a full path to a PNG on your disk.");
        ImGui.Spacing();

        if (!Plugin.KamiReady)
        {
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f),
                Plugin.KamiInit is { IsFaulted: true } ? "KamiToolKit failed to start, see /xllog." : "KamiToolKit is starting...");
            return;
        }

        var attached = piece != null;
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(attached))
        {
            ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
            if (ImGui.InputInt("Hotbar (1-10)##own", ref hotbar))
                hotbar = Math.Clamp(hotbar, 1, 10);
            ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
            if (ImGui.InputInt("Slot (1-12)##own", ref slot))
                slot = Math.Clamp(slot, 1, 12);

            ImGui.SetNextItemWidth(420 * ImGuiHelpers.GlobalScale);
            ImGui.InputText("Image##own", ref imagePath, 512);

            if (!Path.IsPathRooted(imagePath))
            {
                ImGui.TextDisabled("Picture inside the game file (normal-size units; ants pictures are 48x48):");
                ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
                ImGui.InputInt("U##own", ref u);
                ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
                ImGui.InputInt("V##own", ref v);
                ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
                ImGui.InputInt("Width##own", ref w);
                ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
                ImGui.InputInt("Height##own", ref h);
            }
        }

        ImGui.Checkbox("Tint##own", ref tint);
        if (tint)
        {
            ImGui.SameLine();
            ImGui.ColorEdit3("Color##own", ref color, ImGuiColorEditFlags.NoInputs);
        }

        ImGui.SetNextItemWidth(180 * ImGuiHelpers.GlobalScale);
        ImGui.SliderFloat("Strength##own", ref strength, 0f, 1f, "%.2f");

        ImGui.Spacing();
        ImGui.TextDisabled("Size and position on screen (the icon is 40x40, the ants box 48x48). Changes show live.");
        ImGui.SetNextItemWidth(180 * ImGuiHelpers.GlobalScale);
        ImGui.SliderInt("Width (on screen)##own", ref pieceWidth, 8, 96);
        ImGui.SetNextItemWidth(180 * ImGuiHelpers.GlobalScale);
        ImGui.SliderInt("Height (on screen)##own", ref pieceHeight, 8, 96);
        ImGui.SetNextItemWidth(180 * ImGuiHelpers.GlobalScale);
        ImGui.SliderInt("Nudge (+ right, - left)##own", ref offsetX, -24, 24);
        ImGui.SetNextItemWidth(180 * ImGuiHelpers.GlobalScale);
        ImGui.SliderInt("Nudge (+ down, - up)##own", ref offsetY, -24, 24);
        if (ImGui.Button("Reset size and position##own"))
        {
            pieceWidth = pieceHeight = HolderSize;
            offsetX = offsetY = 0;
        }
        ImGui.SameLine();
        ImGui.TextDisabled($"now: {pieceWidth}x{pieceHeight}, nudge ({offsetX},{offsetY})");
        ImGui.TextDisabled("Tip: Ctrl+click a slider to type an exact number.");
        ImGui.Spacing();

        if (!attached)
        {
            if (ImGui.Button("Add piece"))
                Plugin.Framework.RunOnFrameworkThread(AddPiece);
        }
        else
        {
            if (ImGui.Button("Remove piece"))
                Plugin.Framework.RunOnFrameworkThread(RemovePiece);
            ImGui.SameLine();
            ImGui.TextDisabled($"on hotbar {pieceHotbar}, slot {pieceSlot}");
        }

        if (status != "")
            ImGui.TextWrapped(status);
    }

    // ---------- Game side (main thread only) ----------

    private void AddPiece()
    {
        if (piece != null)
            return;

        try
        {
            var holder = FindHolder(hotbar, slot);
            if (holder == null)
            {
                status = "Slot not found (is the hotbar visible?).";
                return;
            }

            var node = new OwnPiece
            {
                Size = new Vector2(pieceWidth, pieceHeight),
                Position = PiecePosition(),
            };

            if (Path.IsPathRooted(imagePath))
            {
                if (!File.Exists(imagePath))
                {
                    node.Dispose();
                    status = "PNG file not found.";
                    return;
                }

                node.FitTexture = true;
                node.TexturePath = imagePath;
            }
            else
            {
                if (!Plugin.DataManager.FileExists(imagePath))
                {
                    node.Dispose();
                    status = "Game file not found. Check the path.";
                    return;
                }

                node.TexturePath = imagePath;
                node.TextureCoordinates = new Vector2(u, v);
                node.TextureSize = new Vector2(w, h);
            }

            node.AttachNode(holder);
            piece = node;
            pieceHotbar = hotbar;
            pieceSlot = slot;
            ApplyLook();

            status = "Piece added.";
            Plugin.Log.Information($"GlowPieceLab: added piece on hotbar {hotbar} slot {slot} with image {imagePath}.");
        }
        catch (Exception ex)
        {
            status = "Adding failed, see /xllog.";
            Plugin.Log.Error(ex, "GlowPieceLab: adding the piece failed.");
            RemovePiece();
        }
    }

    private void RemovePiece()
    {
        if (piece == null)
            return;

        try
        {
            // Dispose also detaches. Skip if the game already destroyed it (hotbar rebuilt).
            if (!piece.Gone)
                piece.Dispose();
            Plugin.Log.Information($"GlowPieceLab: removed piece from hotbar {pieceHotbar} slot {pieceSlot}.");
            status = "Piece removed.";
        }
        catch (Exception ex)
        {
            status = "Removing failed, see /xllog.";
            Plugin.Log.Error(ex, "GlowPieceLab: removing the piece failed.");
        }

        piece = null;
    }

    private void OnUpdate(IFramework framework)
    {
        if (piece == null)
            return;

        try
        {
            ApplyLook();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "GlowPieceLab: update failed, removing the piece.");
            RemovePiece();
        }
    }

    // Only ever changes OUR piece.
    private void ApplyLook()
    {
        if (piece == null)
            return;

        if (tint)
        {
            piece.MultiplyColor = Vector3.Zero;
            piece.AddColor = color;
        }
        else
        {
            piece.MultiplyColor = Vector3.One;
            piece.AddColor = Vector3.Zero;
        }

        piece.Alpha = Math.Clamp(strength, 0f, 1f);

        var size = new Vector2(pieceWidth, pieceHeight);
        if (piece.Size != size)
            piece.Size = size;

        var position = PiecePosition();
        if (piece.Position != position)
            piece.Position = position;
    }

    // Centered on the ants box, then nudged.
    private Vector2 PiecePosition()
        => new((HolderSize - pieceWidth) / 2f + offsetX, (HolderSize - pieceHeight) / 2f + offsetY);

    private static AtkResNode* FindHolder(int hotbar, int slot)
    {
        var address = Plugin.GameGui.GetAddonByName(HotbarGlow.AddonName(hotbar)).Address;
        if (address == nint.Zero)
            return null;

        var addon = (AtkUnitBase*)address;
        var ids = new SlotLocator().SlotNodeIds(hotbar);
        if (slot - 1 >= ids.Count)
            return null;

        var slotComponent = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, ids[slot - 1]));
        if (slotComponent == null)
            return null;

        return NodeLab.FindByPath(slotComponent, AntsHolderPath);
    }

}
