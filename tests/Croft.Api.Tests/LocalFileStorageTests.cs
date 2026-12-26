using AwesomeAssertions;
using Croft.Api.Services;

namespace Croft.Api.Tests;

/// <summary>
/// LocalFileStorage resolves a stored relative path under its base folder and refuses any path
/// that leaves it (brief 13e item 6, review M-11): by a <c>..</c> segment, by an absolute path, or
/// by naming a sibling folder whose name merely starts with the base folder's name. Paths come from
/// the database, so this is defence in depth.
/// </summary>
public class LocalFileStorageTests : IDisposable
{
    private readonly string _parent = Path.Combine(Path.GetTempPath(), $"blog-storage-{Guid.NewGuid():N}");

    public LocalFileStorageTests()
    {
        Directory.CreateDirectory(Path.Combine(_parent, "uploads", "global"));
        File.WriteAllText(Path.Combine(_parent, "uploads", "global", "inside.txt"), "inside");
        Directory.CreateDirectory(Path.Combine(_parent, "uploads-old"));
        File.WriteAllText(Path.Combine(_parent, "uploads-old", "secret.txt"), "secret");
        File.WriteAllText(Path.Combine(_parent, "outside.txt"), "outside");
    }

    public void Dispose()
    {
        Directory.Delete(_parent, recursive: true);
        GC.SuppressFinalize(this);
    }

    private LocalFileStorage Storage() => new(Path.Combine(_parent, "uploads"));

    [Fact]
    public async Task SaveAsync_ThatFailsPartWay_LeavesNoFile()
    {
        var save = () => Storage().SaveAsync(new FailsAfterOneByte(), "partial.webp", "image/webp", "variants");

        await save.Should().ThrowAsync<IOException>();
        Directory.GetFiles(Path.Combine(_parent, "uploads", "variants")).Should().BeEmpty(
            "nothing knows the name of a half-written file, so nothing could delete it later");
    }

    [Fact]
    public async Task SaveAsync_WhoseLastFlushFails_LeavesNoFile()
    {
        var storage = new LocalFileStorage(Path.Combine(_parent, "uploads")) { CreateFile = path => new FailsOnClose(path) };

        var save = () => storage.SaveAsync(new MemoryStream([1, 2, 3]), "partial.webp", "image/webp", "variants");

        await save.Should().ThrowAsync<IOException>();
        Directory.GetFiles(Path.Combine(_parent, "uploads", "variants")).Should().BeEmpty(
            "a file smaller than the buffer only reaches the disk when the stream is closed, so it may be truncated");
    }

    /// <summary>A file whose closing flush fails, as it does on a full disk.</summary>
    private sealed class FailsOnClose(string path) : FileStream(path, FileMode.Create, FileAccess.Write)
    {
        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            throw new IOException("No space left on device");
        }
    }

    /// <summary>A source that gives one byte and then fails, as a write does on a full disk.</summary>
    private sealed class FailsAfterOneByte : MemoryStream
    {
        private bool _given;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_given)
                throw new IOException("No space left on device");

            _given = true;
            buffer.Span[0] = 1;
            return ValueTask.FromResult(1);
        }

        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) =>
            CopyByReadingAsync(destination, cancellationToken);

        private async Task CopyByReadingAsync(Stream destination, CancellationToken cancellationToken)
        {
            var buffer = new byte[16];
            int read;
            while ((read = await ReadAsync(buffer, cancellationToken)) > 0)
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
    }

    [Fact]
    public void OpenRead_AFileInsideTheBase_Opens()
    {
        using var stream = Storage().OpenRead("global/inside.txt");

        new StreamReader(stream).ReadToEnd().Should().Be("inside");
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("global/../../outside.txt")]
    [InlineData("../uploads-old/secret.txt")]
    public void OpenRead_APathThatLeavesTheBase_IsRefused(string relativePath)
    {
        var open = () => Storage().OpenRead(relativePath);

        open.Should().Throw<InvalidOperationException>(
            "a path outside the base folder is refused before any file is touched, a sibling that shares the base's name prefix included");
    }

    [Fact]
    public void OpenRead_AnAbsolutePath_IsRefused()
    {
        var open = () => Storage().OpenRead(Path.Combine(_parent, "outside.txt"));

        open.Should().Throw<InvalidOperationException>("Path.Combine drops the base for a rooted path, so the check must catch it");
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    public void OpenRead_TheBaseFolderItself_IsRefused(string relativePath)
    {
        var open = () => Storage().OpenRead(relativePath);

        open.Should().Throw<InvalidOperationException>("the base folder is not a file under it");
    }

    [Fact]
    public void Delete_APathThatLeavesTheBase_IsRefused_AndTheFileSurvives()
    {
        var delete = () => Storage().Delete("../uploads-old/secret.txt");

        delete.Should().Throw<InvalidOperationException>();
        File.Exists(Path.Combine(_parent, "uploads-old", "secret.txt")).Should().BeTrue();
    }
}
