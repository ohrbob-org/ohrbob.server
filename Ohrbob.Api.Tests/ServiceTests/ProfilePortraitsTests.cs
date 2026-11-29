using NUnit.Framework;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Api.Tests.ServiceTests;

/// <summary>
/// The portrait catalogue is shared by the web frontend and the player API, so
/// its keys, fallback assignment and URL construction are part of the contract.
/// </summary>
public class ProfilePortraitsTests
{
    [Test]
    public void Catalogue_Has100NumberedKeys()
    {
        Assert.That(ProfilePortraits.Count, Is.EqualTo(100));
        Assert.That(ProfilePortraits.Keys, Has.Count.EqualTo(100));
        Assert.That(ProfilePortraits.Keys.First(), Is.EqualTo("portrait-001"));
        Assert.That(ProfilePortraits.Keys.Last(), Is.EqualTo("portrait-100"));
        Assert.That(ProfilePortraits.Keys, Is.Unique);
    }

    [Test]
    public void IsValid_AcceptsCatalogueKeys_AndRejectsAnythingElse()
    {
        Assert.That(ProfilePortraits.IsValid("portrait-001"), Is.True);
        Assert.That(ProfilePortraits.IsValid("portrait-100"), Is.True);
        Assert.That(ProfilePortraits.IsValid("portrait-101"), Is.False);
        Assert.That(ProfilePortraits.IsValid("portrait-1"), Is.False);
        Assert.That(ProfilePortraits.IsValid("../portrait-001"), Is.False);
        Assert.That(ProfilePortraits.IsValid(null), Is.False);
        Assert.That(ProfilePortraits.IsValid(string.Empty), Is.False);
    }

    [Test]
    public void DefaultFor_IsDeterministic_AndAlwaysInTheCatalogue()
    {
        var id = Guid.NewGuid().ToString();
        var first = ProfilePortraits.DefaultFor(id);

        Assert.That(ProfilePortraits.DefaultFor(id), Is.EqualTo(first));
        Assert.That(ProfilePortraits.IsValid(first), Is.True);
        Assert.That(ProfilePortraits.IsValid(ProfilePortraits.DefaultFor(string.Empty)), Is.True);
    }

    [Test]
    public void DefaultFor_SpreadsProfilesAcrossTheCatalogue()
    {
        var assigned = Enumerable.Range(0, 200)
            .Select(_ => ProfilePortraits.DefaultFor(Guid.NewGuid().ToString()))
            .Distinct()
            .Count();

        Assert.That(assigned, Is.GreaterThan(60), "200 profile ids should not collapse onto a few portraits");
    }

    [Test]
    public void Resolve_PrefersTheExplicitChoice()
    {
        var profile = new Profile { Id = "profile-1", Portrait = "portrait-042" };

        Assert.That(ProfilePortraits.Resolve(profile), Is.EqualTo("portrait-042"));
        Assert.That(ProfilePortraits.Resolve(new Profile { Id = "profile-1" }),
            Is.EqualTo(ProfilePortraits.DefaultFor("profile-1")));
        Assert.That(ProfilePortraits.Resolve(null), Is.EqualTo(ProfilePortraits.DefaultFor(null)));
    }

    [Test]
    public void Urls_AreRootRelative_AndAbsoluteWhenTheWebOriginIsKnown()
    {
        var profile = new Profile { Id = "profile-1", Portrait = "portrait-007" };

        Assert.That(ProfilePortraits.FileName("portrait-007"), Is.EqualTo("portrait-007.jpg"));
        Assert.That(ProfilePortraits.RelativeUrl("portrait-007"), Is.EqualTo("/images/portraits/portrait-007.jpg"));
        Assert.That(ProfilePortraits.AbsoluteUrl("https://ohrbob.example", profile),
            Is.EqualTo("https://ohrbob.example/images/portraits/portrait-007.jpg"));
        Assert.That(ProfilePortraits.AbsoluteUrl("https://ohrbob.example/", profile),
            Is.EqualTo("https://ohrbob.example/images/portraits/portrait-007.jpg"));
    }

    [Test]
    public void AbsoluteUrl_IsNull_WhenTheWebOriginIsNotConfigured()
    {
        var profile = new Profile { Id = "profile-1" };

        Assert.That(ProfilePortraits.AbsoluteUrl(null, profile), Is.Null);
        Assert.That(ProfilePortraits.AbsoluteUrl("  ", profile), Is.Null);
    }
}
