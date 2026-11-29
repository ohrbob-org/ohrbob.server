using NUnit.Framework;
using Ohrbob.Web;

namespace Ohrbob.Web.Tests;

/// <summary>
/// Portraits rotate all colours by the profile colour's hue, so the hue helper
/// has to match the HSL definition exactly.
/// </summary>
public class ProfileColorHueTests
{
    [Test]
    public void PaletteColours_ReturnTheirHslHue()
    {
        Assert.That(ProfileColorHue.For("#ff0000"), Is.EqualTo(0));
        Assert.That(ProfileColorHue.For("#00ff00"), Is.EqualTo(120));
        Assert.That(ProfileColorHue.For("#0000ff"), Is.EqualTo(240));
        Assert.That(ProfileColorHue.For("#3b82f6"), Is.EqualTo(217.2));
    }

    [Test]
    public void GreyAndUnknownValues_ReturnZero()
    {
        Assert.That(ProfileColorHue.For("#000000"), Is.EqualTo(0));
        Assert.That(ProfileColorHue.For("#ffffff"), Is.EqualTo(0));
        Assert.That(ProfileColorHue.For(null), Is.EqualTo(0));
        Assert.That(ProfileColorHue.For("not-a-colour"), Is.EqualTo(0));
    }
}
