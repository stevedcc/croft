using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NUglify;

namespace Croft.Web.E2E;

/// <summary>
/// Brief 21b (issue #175): the published app.css and scoped CSS bundle are minified, before the
/// static web assets pipeline fingerprints and compresses them. Every row here is about the output of
/// a real <c>dotnet publish -c Release</c>, made from a copy of what the Web Dockerfile copies, so
/// the worktree's own obj/ is never touched. Opt-in (slow, and it runs the published app):
/// <c>dev/run-e2e.sh --published-css</c>, which stops the instance's Debug Web app and passes its
/// environment on.
/// </summary>
[Category("PublishedCss")]
public class PublishedCssTests : StaticReadingTest
{
    private const string AppCss = "app.css";
    private const string Bundle = "Croft.Web.styles.css";
    private static readonly string[] Stylesheets = [AppCss, Bundle];

    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string Work = Path.Combine(AppContext.BaseDirectory, "published-css");

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static Publication? _on;
    private static Publication? _off;

    /// <summary>A publish of its own copy of the tree.</summary>
    private sealed record Publication(string Tree, string Output)
    {
        public string Wwwroot => Path.Combine(Output, "wwwroot");

        public string SourceAppCss => Path.Combine(Tree, "src", "Croft.Web", "wwwroot", AppCss);

        /// <summary>The SDK's concatenated bundle, before any minification.</summary>
        public string ConcatenatedBundle => Path.Combine(Tree, "src", "Croft.Web", "obj", "Release", "net11.0", "scopedcss", "bundle", Bundle);

        public string Unminified(string name) => name == AppCss ? SourceAppCss : ConcatenatedBundle;

        public string Published(string name) => Path.Combine(Wwwroot, name);
    }

    [OneTimeTearDown]
    public void DeleteTheCopies()
    {
        _on = _off = null;
        if (Directory.Exists(Work))
        {
            Directory.Delete(Work, recursive: true);
        }
    }

    [Test]
    public async Task BothFiles_AreSmallerThanTheUnminifiedOnes_AndCarryNoComments()
    {
        var on = await PublishedWithTheStepAsync();

        foreach (var name in Stylesheets)
        {
            var source = await File.ReadAllTextAsync(on.Unminified(name));
            var published = await File.ReadAllTextAsync(on.Published(name));
            Assert.Multiple(() =>
            {
                Assert.That(source, Does.Contain("/*"), $"the premise: the unminified {name} has comments");
                Assert.That(published, Does.Not.Contain("/*"), $"{name} has no comments");
                Assert.That(published.Length, Is.LessThan(source.Length * 3 / 4), $"{name} is well under the unminified size");
                Assert.That(published.AsSpan().TrimEnd().Count('\n'), Is.Zero, $"{name} is one line");
            });
        }
    }

    [Test]
    public async Task NotOneDeclarationLost_InChromiumsCssom_NorInNUglifysReading()
    {
        var on = await PublishedWithTheStepAsync();
        await Page.GotoAsync("about:blank");

        foreach (var name in Stylesheets)
        {
            var source = await File.ReadAllTextAsync(on.Unminified(name));
            var published = await File.ReadAllTextAsync(on.Published(name));

            // Chromium's own reading: every rule in order, nested ones included (@container, :has,
            // & nesting), with the declarations it keeps.
            var expected = await CssomAsync(source);
            var actual = await CssomAsync(published);
            Assert.That(expected, Has.Length.GreaterThan(name == AppCss ? 40 : 300), $"the premise: Chromium read {name}'s rules");
            Assert.That(actual, Is.EqualTo(expected), $"{name}: the rules Chromium reads");

            // The CSSOM keeps only the last of two declarations of a property, so a lost fallback
            // (height: 100vh before height: 100dvh) is invisible to it. A second, unrelated parser
            // that keeps every declaration reads both files and normalises them the same way.
            var normalisedSource = Uglify.Css(source);
            var normalisedPublished = Uglify.Css(published);
            Assert.That(normalisedSource.HasErrors, Is.False, string.Join('\n', normalisedSource.Errors));
            Assert.That(normalisedPublished.HasErrors, Is.False, string.Join('\n', normalisedPublished.Errors));
            Assert.That(Comparable(normalisedPublished.Code), Is.EqualTo(Comparable(normalisedSource.Code)), $"{name}: every declaration");
        }

        // The features the brief names, present in the published bytes.
        var app = await File.ReadAllTextAsync(on.Published(AppCss));
        var bundle = await File.ReadAllTextAsync(on.Published(Bundle));
        var all = app + bundle;
        foreach (var feature in new[]
                 {
                     ":has(", "@container", "clamp(", "min(", "max(", "calc(", "color-mix(", "var(--", "&[open]", ":is(", ":where(",
                     "height:100vh;height:100dvh", "-webkit-line-clamp:", "[b-", "env(safe-area-inset-bottom)",
                 })
        {
            Assert.That(all, Does.Contain(feature), $"'{feature}' is still in the published CSS");
        }
    }

    [Test]
    public async Task TheFingerprintChanges_AndOtherStylesheetsDoNot()
    {
        var on = await PublishedWithTheStepAsync();
        var off = await PublishedWithoutTheStepAsync();

        foreach (var name in Stylesheets)
        {
            Assert.Multiple(() =>
            {
                Assert.That(FingerprintedRoute(on, name), Is.Not.EqualTo(FingerprintedRoute(off, name)), $"{name}'s fingerprinted URL");
                Assert.That(ETag(on, name), Is.Not.EqualTo(ETag(off, name)), $"{name}'s ETag");
                Assert.That(ETag(on, FingerprintedRoute(on, name)), Is.EqualTo(Sha256ETag(File.ReadAllBytes(on.Published(name)))),
                    $"the fingerprinted {name}'s ETag is the SHA-256 of the published bytes");
                foreach (var compressed in new[] { ".br", ".gz" })
                {
                    Assert.That(Decompress(on.Published(name) + compressed), Is.EqualTo(File.ReadAllBytes(on.Published(name))),
                        $"{name}{compressed} holds the minified bytes");
                }
            });
        }

        foreach (var untouched in new[] { "_content/MudBlazor/MudBlazor.min.css", "css/highlight-theme.css" })
        {
            Assert.That(ETag(on, untouched), Is.EqualTo(ETag(off, untouched)), $"{untouched} is left alone");
        }
    }

    [Test]
    public async Task ASecondPublishRewritesNothing_AndEditingAScopedStylesheetChangesTheBundle()
    {
        var copy = await PublishCopyAsync("incremental");
        string[] outputs =
        [
            .. Stylesheets.SelectMany(name => new[] { copy.Published(name), copy.Published(name) + ".br", copy.Published(name) + ".gz" }),
        ];

        // Deterministic: a second clean build of the same sources, in another folder, gives the same bytes.
        var on = await PublishedWithTheStepAsync();
        foreach (var name in Stylesheets)
        {
            Assert.That(await File.ReadAllBytesAsync(copy.Published(name)), Is.EqualTo(await File.ReadAllBytesAsync(on.Published(name))),
                $"two clean builds give the same {name}");
        }

        var before = outputs.Select(File.GetLastWriteTimeUtc).ToArray();
        var minified = MinifiedFiles(copy);
        var minifiedBefore = minified.Select(File.GetLastWriteTimeUtc).ToArray();

        await PublishIntoAsync(copy);

        Assert.That(minified.Select(File.GetLastWriteTimeUtc), Is.EqualTo(minifiedBefore), "the step did not run again");
        Assert.That(outputs.Select(File.GetLastWriteTimeUtc), Is.EqualTo(before), "a second publish rewrites none of the files");

        var scoped = Path.Combine(copy.Tree, "src", "Croft.Web", "Components", "Layout", "TopBar.razor.css");
        await File.AppendAllTextAsync(scoped, "\n.published-css-probe { order: 7; }\n");
        await PublishIntoAsync(copy);

        var bundle = await File.ReadAllBytesAsync(copy.Published(Bundle));
        Assert.That(Encoding.UTF8.GetString(bundle), Does.Contain(".published-css-probe[b-").And.Contain("{order:7}"));
        Assert.That(Decompress(copy.Published(Bundle) + ".br"), Is.EqualTo(bundle), "the .br followed");
        Assert.That(Decompress(copy.Published(Bundle) + ".gz"), Is.EqualTo(bundle), "the .gz followed");
    }

    [TestCase("src/Croft.Web/wwwroot/app.css", "a { color: red")]
    [TestCase("src/Croft.Web/Components/Layout/TopBar.razor.css", "a { color red; }")]
    public async Task AStylesheetTheToolRejects_FailsTheBuild(string file, string broken)
    {
        var copy = CopyTree($"broken-{Path.GetFileName(file)}");
        await File.AppendAllTextAsync(Path.Combine(copy.Tree, file), $"\n{broken}\n");

        var (exitCode, log) = await RunPublishAsync(copy);

        Assert.That(exitCode, Is.Not.Zero, $"the publish must fail:\n{log}");
        Assert.That(log, Does.Contain("CSS minification failed"), log);
    }

    [TestCase("BeforeTargets=\"ResolveProjectStaticWebAssets\"", "app.css")]
    [TestCase("BeforeTargets=\"ResolveBundledCssAssets\"", "Croft.Web.styles.css")]
    public async Task AHookTheSdkNoLongerCalls_FailsTheBuildAndThePublish(string hook, string stylesheet)
    {
        var copy = CopyTree($"renamed-{stylesheet}");
        await EditTargetsAsync(copy, targets =>
        {
            Assert.That(targets, Does.Contain(hook), "the premise: the targets file hangs the step off this name");
            return targets.Replace(hook, "BeforeTargets=\"CroftATargetTheSdkRenamed\"", StringComparison.Ordinal);
        });

        // A plain publish, then a build followed by a publish that does not build again.
        string[][] commands =
        [
            ["publish", "-o", copy.Output],
            ["build"],
            ["publish", "--no-build", "-o", copy.Output],
        ];
        foreach (var command in commands)
        {
            var (exitCode, log) = await RunDotnetAsync(copy, command);

            Assert.That(exitCode, Is.Not.Zero, $"dotnet {string.Join(' ', command)} must fail:\n{log}");
            Assert.That(log, Does.Contain($"W-108: the static web asset for {stylesheet} is not the minified copy"), log);
        }
    }

    [Test]
    public async Task ABuildFollowedByAPublishThatDoesNotBuild_CarriesTheMinifiedStylesheets()
    {
        var on = await PublishedWithTheStepAsync();
        var copy = CopyTree("no-build");

        foreach (var command in (string[][])[["build"], ["publish", "--no-build", "-o", copy.Output]])
        {
            var (exitCode, log) = await RunDotnetAsync(copy, command);
            Assert.That(exitCode, Is.Zero, log);
        }

        foreach (var name in Stylesheets)
        {
            Assert.That(await File.ReadAllBytesAsync(copy.Published(name)), Is.EqualTo(await File.ReadAllBytesAsync(on.Published(name))), name);
        }
    }

    [Test]
    public async Task ABinaryThatIsNotThePinnedOne_FailsTheBuild()
    {
        var copy = CopyTree("wrong-hash");
        var pins = 0;
        await EditTargetsAsync(copy, targets => Regex.Replace(targets, "Sha256=\"[0-9a-f]{64}\"", _ =>
        {
            pins++;
            return $"Sha256=\"{new string('0', 64)}\"";
        }));

        var (exitCode, log) = await RunPublishAsync(copy);

        Assert.That(exitCode, Is.Not.Zero, $"the publish must fail:\n{log}");
        Assert.That(log, Does.Contain("does not match the pinned SHA-256"), log);
        Assert.That(pins, Is.EqualTo(6), "one pin for each platform the targets file selects");
    }

    [Test]
    public async Task AnotherBinaryInAWarmTree_MinifiesAgain_HoweverOldItsFileIs()
    {
        var copy = await PublishCopyAsync("another-binary");
        var minified = MinifiedFiles(copy);
        var before = minified.Select(File.GetLastWriteTimeUtc).ToArray();

        // The same bytes under another name, keeping the package's old time stamp: what a version
        // bump looks like to an incremental build, whose new binary is older than the outputs.
        var (exitCode, binary) = await RunDotnetAsync(copy, ["msbuild", "src/Croft.Web/Croft.Web.csproj", "-getProperty:_CroftEsbuild"], project: false);
        Assert.That(exitCode, Is.Zero, binary);
        var other = Path.Combine(copy.Tree, "another-esbuild");
        File.Copy(binary.Trim(), other);
        File.SetLastWriteTimeUtc(other, File.GetLastWriteTimeUtc(binary.Trim()));

        await PublishIntoAsync(copy, $"-p:_CroftEsbuild={other}");

        var after = minified.Select(File.GetLastWriteTimeUtc).ToArray();
        for (var i = 0; i < minified.Length; i++)
        {
            Assert.That(after[i], Is.GreaterThan(before[i]), $"{minified[i]} was minified again");
        }
    }

    [Test]
    public async Task ThePublishedApp_ServesTheMinifiedBytes_AndItsPagesLoadEveryStylesheet()
    {
        Assert.That(Environment.GetEnvironmentVariable("E2E_PUBLISHED_CSS"), Is.EqualTo("1"),
            "run this through dev/run-e2e.sh --published-css, which frees the instance's Web port and passes its environment on");
        var on = await PublishedWithTheStepAsync();
        var post = await PublishAsync($"Published css {Guid.NewGuid():N}", $"## Section\n\n{Sentence}\n\n```csharp\nvar x = 1;\n```");

        using var app = await StartPublishedAsync(on);
        try
        {
            using var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.None });
            foreach (var name in Stylesheets)
            {
                var url = $"{BaseUrl}/{FingerprintedRoute(on, name)}";
                var bytes = await File.ReadAllBytesAsync(on.Published(name));
                foreach (var encoding in new[] { "identity", "br", "gzip" })
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.Add("Accept-Encoding", encoding);
                    using var response = await http.SendAsync(request);
                    Assert.That((int)response.StatusCode, Is.EqualTo(200), url);
                    var body = await response.Content.ReadAsByteArrayAsync();
                    var sent = response.Content.Headers.ContentEncoding.SingleOrDefault() ?? "identity";
                    Assert.That(sent, Is.EqualTo(encoding), url);
                    Assert.That(Decompress(body, sent), Is.EqualTo(bytes), $"{url} ({encoding}) serves the minified bytes");
                    if (encoding == "identity")
                    {
                        Assert.That(response.Headers.ETag?.Tag, Is.EqualTo(Sha256ETag(body)), $"{url}'s ETag");
                    }
                }
            }

            var stylesheets = new List<(string Url, int Status)>();
            var errors = new List<string>();
            var probe = await CspViolationProbe.AttachAsync(Page);
            Page.Response += (_, response) =>
            {
                if (response.Request.ResourceType == "stylesheet")
                {
                    stylesheets.Add((response.Url, response.Status));
                }
            };
            Page.Console += (_, message) =>
            {
                if (message.Type == "error")
                {
                    errors.Add($"{Page.Url}: {message.Text}");
                }
            };
            Page.PageError += (_, error) => errors.Add($"{Page.Url}: {error}");

            async Task VisitAsync(string step, string path)
            {
                stylesheets.Clear();
                await probe.StepAsync(step);
                await Page.GotoAsync($"{BaseUrl}{path}");
                await Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
                await probe.DrainAsync();
                Assert.That(stylesheets.Where(sheet => sheet.Status != 200), Is.Empty, $"{step}: every stylesheet is 200");
                foreach (var name in Stylesheets)
                {
                    Assert.That(stylesheets.Select(sheet => sheet.Url), Has.Some.EqualTo($"{BaseUrl}/{FingerprintedRoute(on, name)}"),
                        $"{step}: the page asked for the minified {name}");
                }
            }

            await VisitAsync("home", "/");
            await Expect(Page.Locator(".post-card").First).ToBeVisibleAsync();
            await VisitAsync("post", $"/post/{post.Slug}");
            await Expect(Page.Locator("pre code.hljs").First).ToBeVisibleAsync();
            await LoginAsync("admin@example.com", "");
            await VisitAsync("staff page", "/admin/posts");
            await Expect(Page.GetByText("Posts").First).ToBeVisibleAsync();

            Assert.That(errors, Is.Empty, "no console error");
            Assert.That(probe.Violations, Is.Empty, CspViolationProbe.FormatFindings(probe.Violations, probe.ConsoleErrors));
            Assert.That(probe.ConsoleErrors, Is.Empty, CspViolationProbe.FormatFindings(probe.Violations, probe.ConsoleErrors));
        }
        finally
        {
            app.Kill(entireProcessTree: true);
            await app.WaitForExitAsync();
        }
    }

    /// <summary>NUglify's reading with the spellings it keeps apart made one: line breaks, and the two
    /// kinds of optional quotes esbuild drops, around url()'s argument (url("a.woff2") and
    /// url(a.woff2) are one value) and around an attribute selector's identifier value
    /// ([class*="mud-"] and [class*=mud-] are one selector).</summary>
    private static string Comparable(string normalised)
    {
        var oneLine = normalised.Replace("\n", "", StringComparison.Ordinal);
        var urls = Regex.Replace(oneLine, """url\(("|')([^"'()\s]*)\1\)""", "url($2)");
        return Regex.Replace(urls, """(\[[^\]"'=]+=)("|')(-?[A-Za-z_][\w-]*)\2\]""", "$1$3]");
    }

    /// <summary>Every rule Chromium reads from <paramref name="css"/>, flattened in order. A value with
    /// var() in it is kept as written, so runs of whitespace and the spaces around commas are made
    /// one spelling.</summary>
    private Task<string[]> CssomAsync(string css) => Page.EvaluateAsync<string[]>(
        """
        css => {
            const sheet = new CSSStyleSheet();
            sheet.replaceSync(css);
            const lines = [];
            const walk = (rules, depth) => {
                for (const rule of rules) {
                    const prelude = (rule.containerName ? rule.containerName + ' | ' : '')
                        + (rule.selectorText ?? rule.conditionText ?? rule.keyText ?? rule.name ?? rule.nameList?.join(',') ?? '');
                    const style = rule.style
                        ? Array.from(rule.style, property => property + ':' + rule.style.getPropertyValue(property).replace(/\s+/g, ' ').replace(/ ?, ?/g, ',').trim()
                            + (rule.style.getPropertyPriority(property) ? '!important' : '')).join(';')
                        : '';
                    lines.push(`${depth} ${rule.constructor.name} ${prelude} {${style}}`);
                    if (rule.cssRules) {
                        walk(rule.cssRules, depth + 1);
                    }
                }
            };
            walk(sheet.cssRules, 0);
            return lines;
        }
        """, css);

    private static async Task<Publication> PublishedWithTheStepAsync()
    {
        await Gate.WaitAsync();
        try
        {
            return _on ??= await PublishCopyAsync("on");
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<Publication> PublishedWithoutTheStepAsync()
    {
        await Gate.WaitAsync();
        try
        {
            return _off ??= await PublishCopyAsync("off", "-p:CroftMinifyCss=false");
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<Publication> PublishCopyAsync(string name, params string[] properties)
    {
        var copy = CopyTree(name);
        await PublishIntoAsync(copy, properties);
        return copy;
    }

    private static async Task PublishIntoAsync(Publication copy, params string[] properties)
    {
        var (exitCode, log) = await RunPublishAsync(copy, properties);
        Assert.That(exitCode, Is.Zero, $"dotnet publish must succeed:\n{log}");
    }

    private static Task<(int ExitCode, string Log)> RunPublishAsync(Publication copy, params string[] properties) =>
        RunDotnetAsync(copy, ["publish", "-o", copy.Output, .. properties]);

    /// <summary>A dotnet command in the copy, for the Web project in Release unless
    /// <paramref name="project"/> is false (then the arguments are the whole command).</summary>
    private static async Task<(int ExitCode, string Log)> RunDotnetAsync(Publication copy, string[] command, bool project = true)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = copy.Tree,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        string[] arguments = project
            ? [command[0], "src/Croft.Web/Croft.Web.csproj", "-c", "Release", "--disable-build-servers", "-m:2", .. command[1..]]
            : [.. command, "-p:Configuration=Release"];
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout + await stderr);
    }

    /// <summary>The two files the step wrote into the copy's obj/.</summary>
    private static string[] MinifiedFiles(Publication copy)
    {
        var minified = Directory.GetFiles(Path.Combine(copy.Tree, "src", "Croft.Web", "obj", "Release"), "*.css", SearchOption.AllDirectories)
            .Where(path => path.Contains($"{Path.DirectorySeparatorChar}mincss{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToArray();
        Assert.That(minified, Has.Length.EqualTo(2), "the step wrote one file per stylesheet");
        return minified;
    }

    private static async Task EditTargetsAsync(Publication copy, Func<string, string> edit)
    {
        var path = Path.Combine(copy.Tree, "src", "Croft.Web", "MinifyCss.targets");
        await File.WriteAllTextAsync(path, edit(await File.ReadAllTextAsync(path)));
    }

    /// <summary>What the Web Dockerfile copies, without any build output.</summary>
    private static Publication CopyTree(string name)
    {
        var tree = Path.Combine(Work, name, "tree");
        if (Directory.Exists(Path.Combine(Work, name)))
        {
            Directory.Delete(Path.Combine(Work, name), recursive: true);
        }

        Directory.CreateDirectory(tree);
        foreach (var file in new[] { "global.json", "Directory.Build.props", ".editorconfig" })
        {
            File.Copy(Path.Combine(RepoRoot, file), Path.Combine(tree, file));
        }

        foreach (var project in new[] { "src/Croft.Shared", "src/Croft.Web" })
        {
            Copy(new DirectoryInfo(Path.Combine(RepoRoot, project)), Path.Combine(tree, project));
        }

        return new Publication(tree, Path.Combine(Work, name, "publish"));

        static void Copy(DirectoryInfo from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var file in from.GetFiles())
            {
                file.CopyTo(Path.Combine(to, file.Name));
            }

            foreach (var directory in from.GetDirectories().Where(directory => directory.Name is not ("bin" or "obj")))
            {
                Copy(directory, Path.Combine(to, directory.Name));
            }
        }
    }

    /// <summary>The published app on the instance's Web port, with the environment the script passed
    /// on (what start-local.sh passes to the instance's own Web app).</summary>
    private async Task<Process> StartPublishedAsync(Publication publication)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        Assert.That(await IsReadyAsync(http), Is.False, $"{BaseUrl} is free: the instance's own Web app must be stopped");

        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = publication.Output,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("Croft.Web.dll");
        start.ArgumentList.Add("--urls");
        start.ArgumentList.Add(BaseUrl);
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        var process = Process.Start(start)!;
        var log = new StringBuilder();
        process.OutputDataReceived += (_, e) => Append(e.Data);
        process.ErrorDataReceived += (_, e) => Append(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await Poll.UntilAsync(TimeSpan.FromSeconds(120), async () => process.HasExited || await IsReadyAsync(http),
                "the published Web app to be ready", pollMs: 500);
            Assert.That(process.HasExited, Is.False, $"the published Web app exited:\n{log}");
        }
        catch
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return process;

        void Append(string? line)
        {
            lock (log)
            {
                log.AppendLine(line);
            }
        }
    }

    private async Task<bool> IsReadyAsync(HttpClient http)
    {
        try
        {
            using var response = await http.GetAsync($"{BaseUrl}/health/ready");
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    private static JsonElement[] Endpoints(Publication publication, string route)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(publication.Output, "Croft.Web.staticwebassets.endpoints.json")));
        return
        [
            .. manifest.RootElement.GetProperty("Endpoints").EnumerateArray()
                .Where(endpoint => endpoint.GetProperty("Route").GetString() == route
                    && endpoint.GetProperty("Selectors").GetArrayLength() == 0)
                .Select(endpoint => endpoint.Clone()),
        ];
    }

    private static string ETag(Publication publication, string route) =>
        Endpoints(publication, route).Single().GetProperty("ResponseHeaders").EnumerateArray()
            .Single(header => header.GetProperty("Name").GetString() == "ETag").GetProperty("Value").GetString()!;

    private static string FingerprintedRoute(Publication publication, string name)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(publication.Output, "Croft.Web.staticwebassets.endpoints.json")));
        return manifest.RootElement.GetProperty("Endpoints").EnumerateArray()
            .Where(endpoint => endpoint.GetProperty("AssetFile").GetString() == name
                && endpoint.GetProperty("Selectors").GetArrayLength() == 0
                && endpoint.GetProperty("EndpointProperties").EnumerateArray()
                    .Any(property => property.GetProperty("Name").GetString() == "fingerprint"))
            .Select(endpoint => endpoint.GetProperty("Route").GetString()!)
            .Single();
    }

    private static string Sha256ETag(byte[] body) => $"\"{Convert.ToBase64String(SHA256.HashData(body))}\"";

    private static byte[] Decompress(string path) => Decompress(File.ReadAllBytes(path), path.EndsWith(".br", StringComparison.Ordinal) ? "br" : "gzip");

    private static byte[] Decompress(byte[] data, string encoding)
    {
        if (encoding == "identity")
        {
            return data;
        }

        using var input = new MemoryStream(data);
        using Stream decompressor = encoding == "br"
            ? new BrotliStream(input, CompressionMode.Decompress)
            : new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        decompressor.CopyTo(output);
        return output.ToArray();
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root (global.json) not found.");
    }
}
