using System;
using System.Numerics;
using System.Threading.Tasks;
using Lumina.Data.Files;

namespace SamplePlugin;

// The Armoury Chest's icons (weapon, head, body...) as flat signs, lifted from the game's own golden pictures. From the game's
// own file, so texture mods do not change them.
public static class BoardIcons
{
    private const string Sheet = "ui/uld/ArmouryBoard_hr1.tex";
    private const int Side = 80;      // pixels of one picture, four in a row
    public const int Count = 13;

    private static Task<JobSigns[]>? signs;
    private static bool logged;

    // 4 bytes per pixel: red, green, blue, alpha. Null: not ready yet (made in the background), or it cannot be made.
    public static byte[]? Draw(int picture, int side, Vector4 color)
    {
        if (picture is < 0 or >= Count)
            return null;
        signs ??= Task.Run(Read);
        if (!signs.IsCompleted)
            return null;
        if (signs.IsCompletedSuccessfully)
            return signs.Result[picture].Draw(JobIconStyle.Sign, side, side, 0, color);
        if (!logged)
            Plugin.Log.Error(signs.Exception, "The Armoury Chest's icons could not be made.");
        logged = true;
        return null;
    }

    private static JobSigns[] Read()
    {
        var file = Plugin.DataManager.GetFile<TexFile>(Sheet) ?? throw new InvalidOperationException($"{Sheet} not found");
        return Lift(file.ImageData, file.Header.Width);
    }

    // pixels: 4 bytes each (blue, green, red, alpha).
    public static JobSigns[] Lift(byte[] pixels, int width)
    {
        var result = new JobSigns[Count];
        for (var i = 0; i < Count; i++)
        {
            var one = new byte[Side * Side * 4];
            for (var y = 0; y < Side; y++)
                Array.Copy(pixels, ((i / 4 * Side + y) * width + i % 4 * Side) * 4, one, y * Side * 4, Side * 4);
            result[i] = JobSigns.FromLight(one, Side, Side);
        }
        return result;
    }
}
