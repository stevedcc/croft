using System.IO.Compression;
using System.Text;
using AwesomeAssertions;
using Croft.Api.Tests.Fixtures;
using DotNet.Testcontainers.Builders;

namespace Croft.Api.Tests;

/// <summary>
/// Brief 21b: the stylesheets inside the built Web image are the minified ones, with compressed
/// copies of exactly those bytes. The image is built from its Dockerfile, so this also shows the
/// minifier's binary runs in the SDK stage.
/// </summary>
[Trait("Category", "Container")]
public class WebImageMinifiedCssContainerTests
{
    [Fact]
    public async Task TheWebImage_CarriesMinifiedStylesheets_AndCompressedCopiesOfThem()
    {
        var image = new ImageFromDockerfileBuilder()
            .WithName($"croft-css-test/web:{Guid.NewGuid():N}")
            .WithDockerfileDirectory(RepoRoot())
            .WithDockerfile("src/Croft.Web/Dockerfile")
            // WORKAROUND(W-103, Testcontainers): the base-image pre-pull reads FROM --platform=$BUILDPLATFORM literally
            .WithHostBuildPlatform()
            // END WORKAROUND(W-103)
            .WithDeleteIfExists(true)
            .Build();
        await image.CreateAsync();
        try
        {
            await using var container = new ContainerBuilder(image).WithEntrypoint("sleep", "300").Build();
            await container.StartAsync();

            foreach (var (name, source) in new[]
                     {
                         ("app.css", File.ReadAllText(Path.Combine(RepoRoot(), "src", "Croft.Web", "wwwroot", "app.css"))),
                         ("Croft.Web.styles.css", null),
                     })
            {
                var bytes = await container.ReadFileAsync($"/app/wwwroot/{name}");
                var text = Encoding.UTF8.GetString(bytes);

                text.Should().NotContain("/*", $"{name} has no comments");
                text.TrimEnd().Should().NotContain("\n", $"{name} is one line");
                text.Should().Contain("{", $"{name} holds rules");
                if (source is not null)
                {
                    text.Length.Should().BeLessThan(source.Length / 2, $"{name} is well under the source's size");
                }

                using var compressed = new MemoryStream(await container.ReadFileAsync($"/app/wwwroot/{name}.br"));
                await using var brotli = new BrotliStream(compressed, CompressionMode.Decompress);
                using var decompressed = new MemoryStream();
                await brotli.CopyToAsync(decompressed, TestContext.Current.CancellationToken);
                decompressed.ToArray().Should().Equal(bytes, $"{name}.br holds the minified bytes");
            }
        }
        finally
        {
            await image.DeleteAsync();
        }
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root (global.json) not found.");
    }
}
