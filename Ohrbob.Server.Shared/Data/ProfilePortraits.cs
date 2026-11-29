using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Ohrbob.Server.Shared.Data;

/// <summary>
/// The portrait catalogue. Portraits are square avatars hosted by the web
/// frontend; a profile stores only a stable key (for example
/// <c>portrait-042</c>), so the very same key can be turned into a URL by the
/// web frontend and by the player API on behalf of a device.
///
/// Files live in <c>Ohrbob.Web/wwwroot/images/portraits/portrait-NNN.jpg</c>.
/// </summary>
public static class ProfilePortraits
{
    /// <summary>Number of portraits bundled with the web frontend.</summary>
    public const int Count = 100;

    /// <summary>Root-relative folder that serves the portraits.</summary>
    public const string Folder = "/images/portraits";

    /// <summary>File extension used by every portrait.</summary>
    public const string Extension = ".jpg";

    /// <summary>Every valid key, in catalogue order.</summary>
    public static IReadOnlyList<string> Keys { get; } =
        Enumerable.Range(0, Count).Select(KeyAt).ToArray();

    /// <summary>The key for a zero-based catalogue index.</summary>
    public static string KeyAt(int zeroBasedIndex) => $"portrait-{zeroBasedIndex + 1:000}";

    /// <summary>True when <paramref name="key"/> names a bundled portrait.</summary>
    public static bool IsValid(string? key) =>
        !string.IsNullOrWhiteSpace(key) && Keys.Contains(key, StringComparer.Ordinal);

    /// <summary>
    /// Deterministic fallback used when a profile has not picked a portrait yet.
    /// Derived from the profile id so existing profiles get a stable portrait
    /// without a data migration, and two profiles rarely share one.
    /// </summary>
    public static string DefaultFor(string? profileId)
    {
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

            return KeyAt((int)(hash % Count));
        }
    }

    /// <summary>The portrait a profile exposes: its explicit pick, else its default.</summary>
    public static string Resolve(Profile? profile) =>
        IsValid(profile?.Portrait) ? profile!.Portrait! : DefaultFor(profile?.Id);

    public static string FileName(string key) => key + Extension;

    /// <summary>Root-relative URL, for the web frontend.</summary>
    public static string RelativeUrl(string key) => $"{Folder}/{FileName(key)}";

    /// <summary>
    /// Absolute URL for clients that only know the player API. <paramref name="webBaseUrl"/>
    /// is the public web origin (OhrbobPlayer:WebPublicUrl); null when it is not configured.
    /// </summary>
    public static string? AbsoluteUrl(string? webBaseUrl, Profile? profile) =>
        string.IsNullOrWhiteSpace(webBaseUrl)
            ? null
            : webBaseUrl.TrimEnd('/') + RelativeUrl(Resolve(profile));
}
