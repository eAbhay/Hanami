using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Hanami.Core.Pets;

/// <summary>
/// How big a pet is drawn. Packs come with art of very different sizes (a 128 px Shimeji frame, a 192×208 Petdex cell with
/// a taller character), so the size is set by how tall the character itself is: at the Size slider's 100% and a 100%
/// display every pet stands about <see cref="TargetHeight"/> px tall.
/// </summary>
public static class PetSize
{
    /// <summary>On-screen height in px of a pet's standing pose at Size 100% on a 100% display.</summary>
    public const double TargetHeight = 100;
    /// <summary>Bounds on the correction so tiny or huge art, or a blank stand frame, stays sane.</summary>
    public const double MinFactor = 0.25, MaxFactor = 3;

    /// <summary>Bounds on a pack's declared <see cref="PetMapping.Scale"/>.</summary>
    public const double MinPackScale = 0.1, MaxPackScale = 3;

    /// <summary>
    /// The factor from image pixels to screen pixels: the user's <paramref name="userScale"/> × the display's
    /// <paramref name="dpi"/> scale × the pack's own correction, <see cref="TargetHeight"/> / <paramref name="standHeight"/>,
    /// × the size the pack declares for itself (<paramref name="packScale"/>, already bounded by <see cref="PackScale"/>).
    /// A pack whose stand height is unknown (0) is drawn at its image size, as before.
    /// </summary>
    public static double ScaleFor(int standHeight, double userScale, double dpi, double packScale = 1) =>
        userScale * dpi * packScale * (standHeight > 0 ? Math.Clamp(TargetHeight / standHeight, MinFactor, MaxFactor) : 1);

    /// <summary>A pack's declared scale made safe: 1 when absent or not a number, else bounded to <see cref="MinPackScale"/>–<see cref="MaxPackScale"/>.</summary>
    public static double PackScale(double? declared) =>
        declared is { } s && double.IsFinite(s) ? Math.Clamp(s, MinPackScale, MaxPackScale) : 1;

    /// <summary>Height in px of the box around every pixel above the alpha threshold (0 when there are none).</summary>
    public static int VisibleHeight(byte[] bgra, int width, int height)
    {
        var (top, bottom) = VisibleRows(bgra, width, height);
        return bottom < 0 ? 0 : bottom - top + 1;
    }

    /// <summary>The first row with a pixel above the alpha threshold (-1 when there is none): the top of the character's head.</summary>
    public static int VisibleTop(byte[] bgra, int width, int height) => VisibleRows(bgra, width, height) is var (top, bottom) && bottom >= 0 ? top : -1;

    private static (int Top, int Bottom) VisibleRows(byte[] bgra, int width, int height)
    {
        int top = int.MaxValue, bottom = -1;
        for (var y = 0; y < height; y++)
        {
            var row = (long)y * width * 4;
            for (var x = 0; x < width; x++)
                if (bgra[row + x * 4 + 3] > PetdexLayout.AlphaThreshold)
                {
                    if (y < top) top = y;
                    bottom = y;
                    break;
                }
        }
        return (top, bottom);
    }

    /// <summary>
    /// Where the cursor holds a carried pet, in image pixels from the top of the frame: just inside the top of the art in the
    /// frames shown while it is carried (<paramref name="tops"/>, -1 = blank or unreadable), the way Shimeji-ee holds a pet
    /// 8 px below the top of a 128 px frame. -1 when no frame could be measured.
    /// </summary>
    public static int HoldY(IEnumerable<int> tops, int frameHeight)
    {
        var visible = tops.Where(t => t >= 0).ToList();
        if (visible.Count == 0) return -1;
        return Math.Min(frameHeight - 1, visible.Min() + Math.Max(2, (int)Math.Round(frameHeight * 0.04)));
    }

    /// <summary>The visible height of a PNG, or 0 when it can't be decoded.</summary>
    public static int VisibleHeightOf(byte[] png)
    {
        try
        {
            using var ms = new MemoryStream(png);
            var decoder = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var converted = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
            var (w, h) = (converted.PixelWidth, converted.PixelHeight);
            var pixels = new byte[w * h * 4];
            converted.CopyPixels(pixels, w * 4, 0);
            return VisibleHeight(pixels, w, h);
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or InvalidOperationException or IOException or ArgumentException)
        {
            return 0;
        }
    }

    /// <summary>
    /// The pack's standing height: the tallest visible height among the frames its stand animation shows (a pet that bobs
    /// while idle is measured at its tallest). <paramref name="readFrame"/> returns a frame's PNG bytes, or null if missing.
    /// </summary>
    public static int StandHeight(PetAnimations animations, Func<int, byte[]?> readFrame)
    {
        var best = 0;
        foreach (var frame in animations.Stand.Select(p => p.Frame).Distinct())
            if (readFrame(frame) is { } bytes) best = Math.Max(best, VisibleHeightOf(bytes));
        return best;
    }
}
