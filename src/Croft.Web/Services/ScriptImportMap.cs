using System.Text.Json;
using Microsoft.AspNetCore.StaticAssets;

namespace Croft.Web.Services;

/// <summary>
/// The text of the import map a static document carries: the plain path of each page module to its
/// fingerprinted one, which is cached as immutable, and the fingerprinted one's integrity digest.
/// The modules import each other by plain relative names, so without the map every page load would
/// revalidate them. It is one text for the whole process, built once from the static asset
/// endpoints, because the policy allows it by the hash of exactly that text
/// (ScriptSourcesCspContributor). Ordered ordinally by key, so that every pod of a build writes the
/// same text, and without line breaks, so that the HTML parser cannot change what was hashed.
/// Blazor's own &lt;ImportMap /&gt; is not used: it maps every asset of the app, the admin's too,
/// and its text is not ours to hash.
/// </summary>
public sealed class ScriptImportMap
{
    /// <summary>The modules <c>static-glue.js</c> and <c>post.js</c> import. ScriptImportMapTests
    /// reads the specifiers from those files and fails for one that is missing here.</summary>
    private static readonly string[] Modules =
    [
        "js/post.js",
        "js/shell.js",
        "lib/highlightjs/core.min.js",
        "lib/highlightjs/languages/bash.min.js",
        "lib/highlightjs/languages/csharp.min.js",
        "lib/highlightjs/languages/css.min.js",
        "lib/highlightjs/languages/javascript.min.js",
        "lib/highlightjs/languages/json.min.js",
        "lib/highlightjs/languages/sql.min.js",
        "lib/highlightjs/languages/typescript.min.js",
        "lib/highlightjs/languages/xml.min.js",
        "lib/highlightjs/languages/yaml.min.js",
    ];

    private string? _text;

    /// <summary>The import map's JSON text, exactly as the document must carry it.</summary>
    public string Text => _text ?? throw new InvalidOperationException("The import map is read before Initialize built it.");

    /// <summary>Builds the text, once, from the endpoints <c>MapStaticAssets</c> mapped. Program.cs
    /// calls it right after that, so that a module without a fingerprinted name or a digest stops
    /// start-up and not a reader's request. The application's own endpoint data source cannot be
    /// injected for this: it is empty until the request pipeline is built.</summary>
    public void Initialize(IEnumerable<EndpointDataSource> dataSources)
    {
        using var endpoints = new CompositeEndpointDataSource(dataSources);
        _text = Build(endpoints, new StaticAssetIntegrity(endpoints));
    }

    private static string Build(EndpointDataSource endpoints, StaticAssetIntegrity integrity)
    {
        // A fingerprinted endpoint names the plain path it stands for in its "label" property.
        Dictionary<string, string> fingerprinted = [with(StringComparer.Ordinal)];
        foreach (var endpoint in endpoints.Endpoints)
        {
            var asset = endpoint.Metadata.GetMetadata<StaticAssetDescriptor>();
            if (asset?.Properties.FirstOrDefault(property => property.Name == "label")?.Value is { } label)
            {
                fingerprinted.TryAdd(label, asset.Route);
            }
        }

        SortedDictionary<string, string> imports = [with(StringComparer.Ordinal)];
        SortedDictionary<string, string> digests = [with(StringComparer.Ordinal)];
        foreach (var module in Modules)
        {
            if (!fingerprinted.TryGetValue(module, out var route) || route == module)
            {
                throw new InvalidOperationException($"MapStaticAssets has no fingerprinted name for '{module}'.");
            }

            // Keys are served paths from the site's root (resolved against <base href="/">), not
            // the specifiers as the modules write them.
            imports.Add($"./{module}", $"./{route}");
            digests.Add($"./{route}", integrity.Of(route));
        }

        return JsonSerializer.Serialize(new { imports, integrity = digests });
    }
}
