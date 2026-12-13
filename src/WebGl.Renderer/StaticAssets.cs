using System.Reflection;

namespace WebGl.Renderer;

/// <summary>
/// Where this package's JS modules are served from, and the URL each is imported by. The Razor SDK serves a library's
/// wwwroot at <c>_content/$(PackageId)/</c>, so <see cref="BasePath"/> follows the package id
/// (<c>StaticAssetsTests</c> holds the two together). It was <c>_content/WebGl.Renderer</c> until 2.1.
/// </summary>
internal static class StaticAssets
{
    public const string BasePath = "_content/SharpAstro.WebGl";

    /// <summary>
    /// <paramref name="file"/> under <see cref="BasePath"/>, with this assembly's informational version as a query, so a
    /// browser that cached a module from an older package fetches the new one after a deploy (the path itself is not
    /// fingerprinted; see webgl-renderer.js).
    /// </summary>
    public static string Versioned(string file) => $"{BasePath}/{file}?v={Version}";

    private static readonly string Version = Uri.EscapeDataString(
        typeof(StaticAssets).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0");
}
