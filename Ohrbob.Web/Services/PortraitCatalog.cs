using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Ohrbob.Server.Shared.Data;

namespace Ohrbob.Web.Services;

/// <summary>
/// The portraits the web frontend actually hosts. Discovered once at startup
/// from <c>wwwroot/images/portraits</c>, so replacing the folder's contents is
/// enough to change the catalogue: missing files never produce broken avatars.
/// </summary>
public class PortraitCatalog
{
    private readonly ILogger<PortraitCatalog> _logger;

    public PortraitCatalog(IWebHostEnvironment environment, ILogger<PortraitCatalog> logger)
    {
        _logger = logger;

        var root = environment.WebRootPath;
        if (string.IsNullOrEmpty(root))
        {
            root = Path.Combine(environment.ContentRootPath, "wwwroot");
        }

        var folder = Path.Combine(root, "images", "portraits");
        Portraits = Directory.Exists(folder)
            ? ProfilePortraits.Normalize(Directory.EnumerateFiles(folder).Select(Path.GetFileName))
            : Array.Empty<string>();

        _logger.LogInformation("Discovered {Count} portraits in {Folder}", Portraits.Count, folder);
    }

    private PortraitCatalog(IEnumerable<string> portraits, ILogger<PortraitCatalog> logger)
    {
        _logger = logger;
        Portraits = ProfilePortraits.Normalize(portraits);
    }

    /// <summary>Explicit catalogue, for tests and tools.</summary>
    public static PortraitCatalog ForTests(IEnumerable<string> portraits) =>
        new(portraits, NullLogger<PortraitCatalog>.Instance);

    /// <summary>Usable portrait file names, sorted ordinally.</summary>
    public IReadOnlyList<string> Portraits { get; }

    /// <summary>The portrait a profile exposes, or null when the catalogue is empty.</summary>
    public string? Resolve(Profile? profile) => ProfilePortraits.Resolve(profile, Portraits);

    /// <summary>Root-relative URL for a profile's portrait; the logo when none are installed.</summary>
    public string Url(Profile? profile) =>
        ProfilePortraits.RelativeUrl(Resolve(profile)) ?? ProfilePortraits.LogoPath;

    /// <summary>Root-relative URL for a catalogue entry; the logo when there is none.</summary>
    public string UrlFor(string? fileName) =>
        ProfilePortraits.RelativeUrl(fileName) ?? ProfilePortraits.LogoPath;
}
