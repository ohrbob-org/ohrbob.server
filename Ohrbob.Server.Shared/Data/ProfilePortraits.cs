using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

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
    /// Deterministic fallback used when a profile has not picked a portrait yet.
    /// Derived from the profile id so profiles stay stable without a migration;
    /// null when no portraits are available.
    /// </summary>
    public static string? DefaultFor(string? profileId, IReadOnlyList<string>? catalogue)
    {
        if (catalogue is null || catalogue.Count == 0) return null;

        // FNV-1a: string.GetHashCode is randomised per process, so it would hand
        // out a different portrait on every deploy.
        unchecked
        {
            var hash = 2166136261u;
            foreach (var value in Encoding.UTF8.GetBytes(profileId ?? string.Empty))
            {
                hash ^= value;
                hash *= 16777619u;
            }

            return catalogue[(int)(hash % (uint)catalogue.Count)];
        }
    }

    /// <summary>The portrait a profile exposes: its valid pick, else its default.</summary>
    public static string? Resolve(Profile? profile, IReadOnlyList<string>? catalogue) =>
        Contains(catalogue, profile?.Portrait)
            ? profile!.Portrait
            : DefaultFor(profile?.Id, catalogue);

    /// <summary>Root-relative URL for a portrait file, or null when there is none.</summary>
    public static string? RelativeUrl(string? fileName) =>
        IsSupportedFile(fileName) ? $"{Folder}/{Uri.EscapeDataString(fileName!)}" : null;

    /// <summary>
    /// Absolute URL for clients that only know the player API. <paramref name="webBaseUrl"/>
    /// is the public web origin (OhrbobPlayer:WebPublicUrl).
    /// </summary>
    public static string? AbsoluteUrl(string? webBaseUrl, Profile? profile, IReadOnlyList<string>? catalogue)
    {
        var relative = RelativeUrl(Resolve(profile, catalogue));
        return string.IsNullOrWhiteSpace(webBaseUrl) || relative is null
            ? null
            : webBaseUrl.TrimEnd('/') + relative;
    }
}
