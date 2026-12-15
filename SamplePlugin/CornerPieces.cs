using System;
using System.Numerics;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

// Nameplates > Targeted/Hovered: the settings of one of the two.
[Serializable]
public class NameplateCorners
{
    public bool Show { get; set; } = true;
    public Vector4 Color { get; set; } = new(1f, 1f, 1f, 1f);
    // Length of a corner's sides, and how thick its colored part is (the black line around it is 1 more on each side).
    public int Size { get; set; } = 12;
    public int Thickness { get; set; } = 2;
    // Further out (or in, below 0) than normal.
    public int Distance { get; set; } = 0;
}

// Four corner marks around a nameplate, in the shape of the owner's hotbar mod "CornerHotbarFrame" (picture 16 of
// icona_frame: white, a thin black line around it, ends cut off at 45 degrees). Drawn by us, so it does not need the mod
// and fits any size.
public sealed unsafe class CornerPieces
{
    private readonly OwnPiece[] pieces = new OwnPiece[4]; // top left, top right, bottom left, bottom right
    private (int Size, int Thickness) drawn;

    public CornerPieces(AtkResNode* sibling)
    {
        for (var i = 0; i < pieces.Length; i++)
        {
            pieces[i] = NewPiece();
            pieces[i].IsVisible = false;
            pieces[i].AttachNode(sibling, NodePosition.AfterAllSiblings);
        }
    }

    public OwnPiece[] All => pieces;

    public bool AnyGone => Array.Exists(pieces, p => p.Gone);

    public void Hide()
    {
        foreach (var piece in pieces)
            if (!piece.Gone)
                piece.IsVisible = false;
    }

    public void DisposeAll()
    {
        foreach (var piece in pieces)
            if (!piece.Gone)
                piece.Dispose();
    }

    // Around the rectangle min to max (from the center c, in whole steps). onEdge: half inside, half outside; otherwise just outside.
    public void Layout(Vector2 c, float k, Vector2 min, Vector2 max, bool onEdge, NameplateCorners style)
    {
        var thickness = Math.Clamp(style.Thickness, 1, 20);
        var band = thickness + 2; // with the black lines
        var outside = (onEdge ? band / 2 : band) + style.Distance;
        min -= new Vector2(outside);
        max += new Vector2(outside);

        // Never longer than half the height: the corners would run into each other on a small text.
        var size = Math.Max(band, Math.Min(Math.Clamp(style.Size, 4, 64), (int)((max.Y - min.Y) / 2f)));
        if (drawn != (size, thickness))
        {
            for (var i = 0; i < pieces.Length; i++)
            {
                // A fresh texture: the piece takes it over, and frees the one it had.
                var side = size * Detail;
                pieces[i].LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(side, side), Draw(size, thickness, i % 2 == 1, i >= 2), "N'yar'pit corner"));
                pieces[i].TextureSize = new Vector2(side, side);
            }
            drawn = (size, thickness);
        }

        for (var i = 0; i < pieces.Length; i++)
        {
            var piece = pieces[i];
            var at = new Vector2(i % 2 == 1 ? max.X - size : min.X, i >= 2 ? max.Y - size : min.Y);
            Look(piece, c + at * k, new Vector2(size, size), k, style.Color);
            // Multiply instead of Look's "add": the white part takes the color, the black line stays black.
            piece.AddColor = Vector3.Zero;
            piece.MultiplyColor = new Vector3(style.Color.X, style.Color.Y, style.Color.Z);
            piece.IsVisible = true;
        }
    }

    private const int Detail = 2; // pixels per unit, for smooth cut ends

    // 4 bytes per pixel (red, green, blue, alpha), size x Detail on each side.
    public static byte[] Draw(int size, int thickness, bool right, bool bottom)
    {
        var side = size * Detail;
        var line = Detail;
        var band = (thickness + 2) * Detail;
        var pixels = new byte[side * side * 4];
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                // As if it were the top left corner.
                var a = right ? side - 1 - x : x;
                var b = bottom ? side - 1 - y : y;
                var across = Math.Min(a, b);
                if (across >= band || a + b > side)
                    continue;
                var black = across < line || across >= band - line || a + b > side - line * 1.5f;
                var at = (y * side + x) * 4;
                pixels[at] = pixels[at + 1] = pixels[at + 2] = (byte)(black ? 0 : 255);
                pixels[at + 3] = 255;
            }
        }
        return pixels;
    }
}
