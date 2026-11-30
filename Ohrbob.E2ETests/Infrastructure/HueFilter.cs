using Microsoft.Playwright;

namespace Ohrbob.E2ETests.Infrastructure;

/// <summary>
/// Compares a portrait's hue rotation without depending on how Chromium
/// serializes the filter: <c>hue-rotate(0deg)</c> becomes <c>none</c>, and
/// negative angles may be normalized.
/// </summary>
public static class HueFilter
{
    public static async Task AssertRotationAsync(IPage page, string selector, double expected)
    {
        var info = await page.EvaluateAsync<string[]>($@"() => {{
            const element = document.querySelector('{selector}');
            if (!element) return ['0', '', ''];
            const value = getComputedStyle(element).filter;
            if (!value || value === 'none') return ['1', value, '0'];
            const match = /hue-rotate\(\s*(-?[\d.]+)deg\s*\)/.exec(value);
            return ['1', value, match ? match[1] : ''];
        }}");

        Assert.That(info[0], Is.EqualTo("1"), $"{selector} was not found");
        Assert.That(info[2], Is.Not.Empty, $"{selector} has no hue rotation (filter: '{info[1]}')");

        var actual = double.Parse(info[2], System.Globalization.CultureInfo.InvariantCulture);
        var delta = ((actual - expected) % 360 + 540) % 360 - 180;
        Assert.That(Math.Abs(delta), Is.LessThan(0.2),
            $"{selector} should rotate by {expected}°, was {actual}° (filter: '{info[1]}')");
    }
}
