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
    public void DefaultFor_IsDeterministic_AndAlwaysInTheCatalogue()
    {
        var id = Guid.NewGuid().ToString();
        var first = ProfilePortraits.DefaultFor(id, Catalogue);

        Assert.That(ProfilePortraits.DefaultFor(id, Catalogue), Is.EqualTo(first));
        Assert.That(ProfilePortraits.Contains(Catalogue, first), Is.True);
    }

    [Test]
    public void DefaultFor_IsNull_WhenNoPortraitsAreInstalled()
    {
        Assert.That(ProfilePortraits.DefaultFor("profile-1", Array.Empty<string>()), Is.Null);
        Assert.That(ProfilePortraits.DefaultFor("profile-1", null), Is.Null);
    }

    [Test]
    public void DefaultFor_SpreadsProfilesAcrossTheCatalogue()
    {
        var catalogue = ProfilePortraits.Normalize(
            Enumerable.Range(1, 108).Select(i => $"animal_{i:00000}_.webp"));

        var assigned = Enumerable.Range(0, 200)
            .Select(_ => ProfilePortraits.DefaultFor(Guid.NewGuid().ToString(), catalogue))
            .Distinct()
            .Count();

        Assert.That(assigned, Is.GreaterThan(80), "200 profile ids should not collapse onto a few portraits");
    }

    [Test]
    public void Resolve_PrefersAValidPick_AndFallsBackForUnknownFiles()
    {
        Assert.That(ProfilePortraits.Resolve(new Profile { Id = "p", Portrait = "arctic_fox_00001_.webp" }, Catalogue),
            Is.EqualTo("arctic_fox_00001_.webp"));

        // A pick whose file has been removed falls back to the default.
        Assert.That(ProfilePortraits.Resolve(new Profile { Id = "p", Portrait = "removed.webp" }, Catalogue),
            Is.EqualTo(ProfilePortraits.DefaultFor("p", Catalogue)));

        // The old key format is no longer a valid file name.
        Assert.That(ProfilePortraits.Resolve(new Profile { Id = "p", Portrait = "portrait-042" }, Catalogue),
            Is.EqualTo(ProfilePortraits.DefaultFor("p", Catalogue)));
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
    public void AbsoluteUrl_IsNull_WithoutAWebOriginOrCatalogue()
    {
        var profile = new Profile { Id = "profile-1" };

        Assert.That(ProfilePortraits.AbsoluteUrl(null, profile, Catalogue), Is.Null);
        Assert.That(ProfilePortraits.AbsoluteUrl("  ", profile, Catalogue), Is.Null);
        Assert.That(ProfilePortraits.AbsoluteUrl("https://ohrbob.example", profile, Array.Empty<string>()), Is.Null);
    }
}
