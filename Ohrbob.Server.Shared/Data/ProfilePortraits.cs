using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ohrbob.Server.Shared.Data;

/// <summary>
/// Portraits are square avatars served from the web frontend's
/// <c>wwwroot/images/portraits</c> folder. The catalogue is whatever the folder
/// actually contains at startup: a profile stores the chosen file name, and the
/// web and the player both resolve defaults against the published catalogue.
/// </summary>
public static class ProfilePortraits
{
    /// <summary>Root-relative folder that serves the portraits.</summary>
    public const string Folder = "/images/portraits";

    /// <summary>Avatar used when the frontend has no portraits installed.</summary>
    public const string LogoPath = "/images/ohrbob-logo.svg";

    /// <summary>File extensions the web frontend serves as portraits.</summary>
    public static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".webp" };

    /// <summary>
    /// True when the value looks like a portrait file name and cannot escape the
    /// portraits folder. Membership in the catalogue is checked separately.
    /// </summary>
    public static bool IsSupportedFile(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        if (fileName != Path.GetFileName(fileName)) return false;
        if (fileName is "." or "..") return false;

        return Extensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Filters a folder listing down to the usable portraits, in a stable order.</summary>
    public static IReadOnlyList<string> Normalize(IEnumerable<string>? fileNames) =>
        (fileNames ?? Enumerable.Empty<string>())
            .Where(IsSupportedFile)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

    /// <summary>True when the catalogue contains the file name.</summary>
    public static bool Contains(IReadOnlyList<string>? catalogue, string? fileName) =>
        !string.IsNullOrEmpty(fileName) && catalogue is not null &&
        catalogue.Contains(fileName, StringComparer.Ordinal);

    /// <summary>
    /// The fallback for profiles that have not picked a portrait: the first
    /// installed image. Null when the catalogue is empty.
    /// </summary>
    public static string? Default(IReadOnlyList<string>? catalogue) =>
        catalogue is { Count: > 0 } ? catalogue[0] : null;

    /// <summary>The portrait a profile exposes: its valid pick, else the first image.</summary>
    public static string? Resolve(Profile? profile, IReadOnlyList<string>? catalogue) =>
        Contains(catalogue, profile?.Portrait)
            ? profile!.Portrait
            : Default(catalogue);

    /// <summary>Root-relative URL for a portrait file, or null when there is none.</summary>
    public static string? RelativeUrl(string? fileName) =>
        IsSupportedFile(fileName) ? $"{Folder}/{Uri.EscapeDataString(fileName!)}" : null;

    /// <summary>
    /// Absolute URL for clients that only know the player API. <paramref name="webBaseUrl"/>
    /// is the public web origin (OhrbobPlayer:WebPublicUrl).
    /// </summary>
    public static string? AbsoluteUrl(string? webBaseUrl, Profile? profile, IReadOnlyList<string>? catalogue)
    {
        if (string.IsNullOrWhiteSpace(webBaseUrl)) return null;

        // No portraits installed: devices get the ohrbob logo instead of nothing.
        var relative = RelativeUrl(Resolve(profile, catalogue)) ?? LogoPath;
        return webBaseUrl.TrimEnd('/') + relative;
    }
}
