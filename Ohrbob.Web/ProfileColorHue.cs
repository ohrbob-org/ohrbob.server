using System;
using System.Globalization;

namespace Ohrbob.Web;

/// <summary>
/// The hue of a profile colour in degrees. Portraits rotate all of their colours
/// by this amount (<c>hue-rotate()</c>), so the avatar follows the profile colour
/// without collapsing the artwork to a single colour.
/// </summary>
public static class ProfileColorHue
{
    public static double For(string? color)
    {
        var value = color?.TrimStart('#');
        if (string.IsNullOrEmpty(value) || value.Length != 6 ||
            !int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return 0;
        }

        var r = ((rgb >> 16) & 0xFF) / 255.0;
        var g = ((rgb >> 8) & 0xFF) / 255.0;
        var b = (rgb & 0xFF) / 255.0;

        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        if (delta <= 0)
        {
            return 0;
        }

        var hue = max == r
            ? ((g - b) / delta) % 6
            : max == g
                ? (b - r) / delta + 2
                : (r - g) / delta + 4;

        hue *= 60;
        if (hue < 0) hue += 360;

        return Math.Round(hue, 1);
    }
}
