using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Croft.Web.Tests;

/// <summary>
/// Brief 23a item 2: a static document carries an import map that sends the page modules' plain
/// paths to their fingerprinted (immutably cached) ones, with an integrity digest for each, and the
/// policy allows exactly that text by its hash. The expectations are read from the rendered page,
/// the module files and the bytes served, not from the code that builds the map.
/// </summary>
public class ScriptImportMapTests
{
    private static readonly Regex ImportMapElement = new("<script type=\"importmap\">(?<text>.*?)</script>", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex ImportSpecifier = new("""(?:\bfrom\s+|\bimport\s+|\bimport\(\s*)["'](?<specifier>[^"']+)["']""", RegexOptions.Compiled);
    private static readonly Uri Site = new("http://site.invalid/");

    [Theory]
    [InlineData("/")]
    [InlineData("/not-found")]
    public async Task TheImportMapsText_HashesToASourceInThePagesScriptSrc(string path)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync(path);
        var text = MapText(await response.Content.ReadAsStringAsync());

        text.Should().NotContain("\r", "the HTML parser would normalise a carriage return after it was hashed");
        var hash = $"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)))}'";
        ScriptSources(response).Should().Contain(hash, "the policy allows the import map by the hash of its exact text");
    }

    [Theory]
    [InlineData("js/static-glue.js")]
    [InlineData("js/shell.js")]
    [InlineData("js/post.js")]
    public async Task EveryModuleTheFileImports_HasAnImportEntry_AndAnIntegrityEntry(string file)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var (imports, integrity) = await MapAsync(client);
        var source = await File.ReadAllTextAsync(Path.Combine(RepoRoot.Find(), "src", "Croft.Web", "wwwroot", file));

        var specifiers = ImportSpecifier.Matches(source).Select(match => match.Groups["specifier"].Value).ToList();
        if (file == "js/shell.js")
        {
            specifiers.Should().BeEmpty("shell.js imports nothing; if it starts to, its modules belong in the map");
            return;
        }

        specifiers.Should().NotBeEmpty($"{file} imports modules");
        // The browser asks for the specifier resolved against the importing module, and looks a
        // key up resolved against <base href="/">: both sides are compared as paths.
        var keys = imports.ToDictionary(entry => new Uri(Site, entry.Key).AbsolutePath, entry => entry.Value);
        foreach (var specifier in specifiers)
        {
            var requested = new Uri(new Uri(Site, file), specifier).AbsolutePath;
            keys.Should().ContainKey(requested, $"{file} imports '{specifier}'");
            var target = keys[requested];
            new Uri(Site, target).AbsolutePath.Should().NotBe(requested, $"{requested} must be sent to its fingerprinted name");
            integrity.Should().ContainKey(target, $"the module at {target} is checked against a digest");
        }
    }

    [Fact]
    public async Task EveryIntegrityValue_IsTheDigestOfTheBytesServedAtThatUrl()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var (imports, integrity) = await MapAsync(client);

        integrity.Keys.Should().BeEquivalentTo(imports.Values, "every mapped module has a digest, and nothing else has one");
        foreach (var (url, declared) in integrity)
        {
            var bytes = await client.GetByteArrayAsync(new Uri(client.BaseAddress!, url));
            declared.Should().Be($"sha256-{Convert.ToBase64String(SHA256.HashData(bytes))}", url);
        }
    }

    [Fact]
    public async Task TheImportMap_ComesAfterBase_AndBeforeTheFirstModule()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync("/");

        var map = html.IndexOf("<script type=\"importmap\">", StringComparison.Ordinal);
        var baseElement = html.IndexOf("<base ", StringComparison.Ordinal);
        var module = html.IndexOf("type=\"module\"", StringComparison.Ordinal);
        var preload = html.IndexOf("rel=\"modulepreload\"", StringComparison.Ordinal);

        map.Should().BeGreaterThan(baseElement, "before <base> the keys would resolve against the page's own URL").And.BeGreaterThan(0);
        baseElement.Should().BeGreaterThan(0);
        module.Should().BeGreaterThan(map, "a module script before the map would ignore it");
        preload.Should().BeGreaterThan(map, "a module preload before the map would ignore it");
    }

    [Fact]
    public async Task TheModulePreload_IsShellsFingerprintedUrl_WithItsDigest()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync("/");
        var (imports, integrity) = await MapAsync(client);

        var preload = Regex.Match(html, "<link rel=\"modulepreload\" href=\"(?<href>[^\"]+)\" integrity=\"(?<integrity>[^\"]+)\"");
        preload.Success.Should().BeTrue("the static document preloads shell.js");
        var shell = imports["./js/shell.js"];
        new Uri(Site, preload.Groups["href"].Value).Should().Be(new Uri(Site, shell));
        WebUtility.HtmlDecode(preload.Groups["integrity"].Value).Should().Be(integrity[shell]);
        Regex.Matches(html, "rel=\"modulepreload\"").Should().ContainSingle("only shell.js is preloaded");
    }

    [Fact]
    public async Task AnInteractiveDocument_HasNoImportMap_NoPreload_AndNoNewHash()
    {
        using var factory = CspPolicySnapshotTests.CreateFactory(signedIn: true);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync("/admin/posts");
        var html = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().NotContain("importmap").And.NotContain("modulepreload");
        ScriptSources(response).Where(source => source.StartsWith("'sha256-", StringComparison.Ordinal))
            .Should().ContainSingle("the theme bootstrap's hash is the only one an interactive document carries");
    }

    private static string[] ScriptSources(HttpResponseMessage response) =>
        response.Headers.GetValues("Content-Security-Policy").Single()
            .Split("; ").Single(directive => directive.StartsWith("script-src ", StringComparison.Ordinal))
            .Split(' ')[1..];

    private static string MapText(string html)
    {
        var match = ImportMapElement.Match(html);
        match.Success.Should().BeTrue("the static document carries an import map");
        return match.Groups["text"].Value;
    }

    private static async Task<(Dictionary<string, string> Imports, Dictionary<string, string> Integrity)> MapAsync(HttpClient client)
    {
        using var map = JsonDocument.Parse(MapText(await client.GetStringAsync("/")));
        Dictionary<string, string> Entries(string name) =>
            map.RootElement.GetProperty(name).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        return (Entries("imports"), Entries("integrity"));
    }

    private static WebApplicationFactory<Program> CreateFactory() => CspPolicySnapshotTests.CreateFactory(signedIn: false);
}
