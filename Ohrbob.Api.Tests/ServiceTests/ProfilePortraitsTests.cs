using NUnit.Framework;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Api.Tests.ServiceTests;

/// <summary>
/// The portrait catalogue is discovered from the web frontend's folder and
/// shared with the player, so normalization, defaults and URL building are part
/// of the contract.
/// </summary>
public class ProfilePortraitsTests
{
    private static readonly string[] Catalogue = ProfilePortraits.Normalize(new[]
    {
        "badger_00002_.webp",
        "arctic_fox_00001_.webp",
        "axolotl_00001_.webp",
        "arctic_fox_00001_.webp", // duplicate
        "prompts.json",           // not an image
        "README.md",              // not an image
        "../evil.webp",           // traversal
        "nested/portrait.webp",   // not a bare file name
        "no-extension"            // not an image
    }).ToArray();

    [Test]
    public void Normalize_KeepsOnlySupportedImages_SortedAndUnique()
    {
        Assert.That(Catalogue, Is.EqualTo(new[]
        {
            "arctic_fox_00001_.webp",
            "axolotl_00001_.webp",
            "badger_00002_.webp"
        }));
    }

    [Test]
    public void Normalize_AcceptsEverySupportedExtension_CaseInsensitively()
    {
        var normalized = ProfilePortraits.Normalize(new[]
        {
            "a.JPG", "b.jpeg", "c.PnG", "d.WebP"
        });

        Assert.That(normalized, Has.Count.EqualTo(4));
    }

    [Test]
    public void IsSupportedFile_RejectsPathsAndUnknownTypes()
    {
        Assert.That(ProfilePortraits.IsSupportedFile("arctic_fox_00001_.webp"), Is.True);
        Assert.That(ProfilePortraits.IsSupportedFile("../evil.webp"), Is.False);
        Assert.That(ProfilePortraits.IsSupportedFile("nested/portrait.webp"), Is.False);
        Assert.That(ProfilePortraits.IsSupportedFile("portrait-042"), Is.False);
        Assert.That(ProfilePortraits.IsSupportedFile("evil.exe"), Is.False);
        Assert.That(ProfilePortraits.IsSupportedFile(null), Is.False);
        Assert.That(ProfilePortraits.IsSupportedFile(string.Empty), Is.False);
    }

    [Test]
    public void Contains_ChecksMembership()
    {
        Assert.That(ProfilePortraits.Contains(Catalogue, "arctic_fox_00001_.webp"), Is.True);
        Assert.That(ProfilePortraits.Contains(Catalogue, "arctic_fox_00009_.webp"), Is.False);
        Assert.That(ProfilePortraits.Contains(Catalogue, null), Is.False);
        Assert.That(ProfilePortraits.Contains(null, "arctic_fox_00001_.webp"), Is.False);
    }

    [Test]
    public void Default_IsTheFirstInstalledPortrait()
    {
        Assert.That(ProfilePortraits.Default(Catalogue), Is.EqualTo("arctic_fox_00001_.webp"));
    }

    [Test]
    public void Default_IsNull_WhenNoPortraitsAreInstalled()
    {
        Assert.That(ProfilePortraits.Default(Array.Empty<string>()), Is.Null);
        Assert.That(ProfilePortraits.Default(null), Is.Null);
    }

    [Test]
    public void Resolve_PrefersAValidPick_AndFallsBackForUnknownFiles()
    {
        Assert.That(ProfilePortraits.Resolve(new Profile { Id = "p", Portrait = "arctic_fox_00001_.webp" }, Catalogue),
            Is.EqualTo("arctic_fox_00001_.webp"));

        // A pick whose file has been removed falls back to the default.
        Assert.That(ProfilePortraits.Resolve(new Profile { Id = "p", Portrait = "removed.webp" }, Catalogue),
            Is.EqualTo(ProfilePortraits.Default(Catalogue)));

        // The old key format is no longer a valid file name.
        Assert.That(ProfilePortraits.Resolve(new Profile { Id = "p", Portrait = "portrait-042" }, Catalogue),
            Is.EqualTo(ProfilePortraits.Default(Catalogue)));
    }

    [Test]
    public void Urls_AreRootRelative_AndAbsoluteWhenTheWebOriginIsKnown()
    {
        var profile = new Profile { Id = "profile-1", Portrait = "arctic_fox_00001_.webp" };

        Assert.That(ProfilePortraits.RelativeUrl("arctic_fox_00001_.webp"),
            Is.EqualTo("/images/portraits/arctic_fox_00001_.webp"));
        Assert.That(ProfilePortraits.AbsoluteUrl("https://ohrbob.example", profile, Catalogue),
            Is.EqualTo("https://ohrbob.example/images/portraits/arctic_fox_00001_.webp"));
        Assert.That(ProfilePortraits.AbsoluteUrl("https://ohrbob.example/", profile, Catalogue),
            Is.EqualTo("https://ohrbob.example/images/portraits/arctic_fox_00001_.webp"));
        Assert.That(ProfilePortraits.RelativeUrl("../evil.webp"), Is.Null);
    }

    [Test]
    public void AbsoluteUrl_IsNull_WithoutAWebOrigin_AndFallsBackToTheLogo()
    {
        var profile = new Profile { Id = "profile-1" };

        Assert.That(ProfilePortraits.AbsoluteUrl(null, profile, Catalogue), Is.Null);
        Assert.That(ProfilePortraits.AbsoluteUrl("  ", profile, Catalogue), Is.Null);
        Assert.That(ProfilePortraits.AbsoluteUrl("https://ohrbob.example", profile, Array.Empty<string>()),
            Is.EqualTo("https://ohrbob.example/images/ohrbob-logo.svg"));
    }
}
