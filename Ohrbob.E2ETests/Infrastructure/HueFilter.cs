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
        var actual = await page.EvaluateAsync<double?>($@"() => {{
            const element = document.querySelector('{selector}');
            if (!element) return null;
            const value = getComputedStyle(element).filter;
            if (!value || value === 'none') return 0;
            const match = /hue-rotate\\((-?[\\d.]+)deg\\)/.exec(value);
            return match ? parseFloat(match[1]) : null;
        }}");

        Assert.That(actual, Is.Not.Null, $"{selector} should have a hue rotation");

        var delta = ((actual!.Value - expected) % 360 + 540) % 360 - 180;
        Assert.That(Math.Abs(delta), Is.LessThan(0.2),
            $"{selector} should rotate by {expected}°, was {actual}°");
    }
}
