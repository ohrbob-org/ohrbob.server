using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Ohrbob.Server.Shared.Data;
using Ohrbob.Web.Services;

namespace Ohrbob.Web.Tests;

/// <summary>
/// The portrait folder is the source of truth: whatever images are installed at
/// startup become the catalogue, and anything else in the folder is ignored.
/// </summary>
public class PortraitCatalogTests
{
    private string _webRoot = null!;

    [SetUp]
    public void Setup()
    {
        _webRoot = Path.Combine(Path.GetTempPath(), "ohrbob-portraits-" + Guid.NewGuid());
        Directory.CreateDirectory(Path.Combine(_webRoot, "images", "portraits"));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_webRoot)) Directory.Delete(_webRoot, recursive: true);
    }

    private string WritePortrait(string fileName)
    {
        var path = Path.Combine(_webRoot, "images", "portraits", fileName);
        File.WriteAllText(path, "x");
        return path;
    }

    private PortraitCatalog CreateCatalog()
    {
        var environment = new Mock<IWebHostEnvironment>();
        environment.SetupGet(e => e.WebRootPath).Returns(_webRoot);
        environment.SetupGet(e => e.ContentRootPath).Returns(_webRoot);
        return new PortraitCatalog(environment.Object, NullLogger<PortraitCatalog>.Instance);
    }

    [Test]
    public void DiscoversInstalledImages_AndIgnoresEverythingElse()
    {
        WritePortrait("badger_00001_.webp");
        WritePortrait("arctic_fox_00001_.webp");
        WritePortrait("legacy.jpg");
        WritePortrait("prompts.json");
        WritePortrait("README.md");

        var catalog = CreateCatalog();

        Assert.That(catalog.Portraits, Is.EqualTo(new[]
        {
            "arctic_fox_00001_.webp",
            "badger_00001_.webp",
            "legacy.jpg"
        }));
    }

    [Test]
    public void ResolvesADefaultFromTheInstalledFiles()
    {
        WritePortrait("arctic_fox_00001_.webp");
        WritePortrait("badger_00001_.webp");

        var catalog = CreateCatalog();
        var profile = new Profile { Id = "profile-1" };

        var resolved = catalog.Resolve(profile);
        Assert.That(catalog.Portraits, Does.Contain(resolved));
        Assert.That(catalog.Url(profile), Is.EqualTo($"/images/portraits/{resolved}"));
    }

    [Test]
    public void RemovedFilesFallBackToAnInstalledPortrait()
    {
        WritePortrait("arctic_fox_00001_.webp");
        var catalog = CreateCatalog();

        var profile = new Profile { Id = "profile-1", Portrait = "deleted.webp" };

        Assert.That(catalog.Resolve(profile), Is.EqualTo("arctic_fox_00001_.webp"));
    }

    [Test]
    public void MissingFolderYieldsAnEmptyCatalogue()
    {
        Directory.Delete(Path.Combine(_webRoot, "images", "portraits"), recursive: true);

        var catalog = CreateCatalog();

        Assert.That(catalog.Portraits, Is.Empty);
        Assert.That(catalog.Resolve(new Profile { Id = "profile-1" }), Is.Null);
        Assert.That(catalog.Url(new Profile { Id = "profile-1" }),
            Is.EqualTo(ProfilePortraits.LogoPath), "an empty catalogue falls back to the logo");
    }
}
