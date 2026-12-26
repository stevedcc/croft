using Croft.Api.Data;
using Croft.Api.Models;
using Croft.Shared;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace Croft.Api.Services;

/// <summary>
/// Makes the smaller WebP copies of uploaded images (brief 22a): at start, when an upload nudges it and every five minutes it
/// works through the assets with no <see cref="MediaAsset.VariantsProcessedAt"/>, oldest first. That is both the backfill of
/// existing images and the normal path; the upload request does not wait for it.
/// <para>
/// One asset at a time per instance and one variant alive at a time, because of the memory a decoded image takes. An asset
/// is claimed under the job lock, and the attempt is committed before anything is decoded, so an image that kills the
/// process (out of memory, a native crash) is tried at most three times. A process killed between writing the files and
/// saving the rows leaves unreferenced files behind.
/// </para>
/// </summary>
public sealed partial class MediaVariantService(
    IServiceScopeFactory scopeFactory,
    ILogger<MediaVariantService> logger,
    TimeProvider time,
    IFileStorage storage,
    IMediaVariantWakeup wakeup,
    ICacheNotifier cacheNotifier) : BackgroundService
{
    public static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(5);

    /// <summary>A claim older than this is abandoned: the instance that made it died.</summary>
    private static readonly TimeSpan ClaimTimeout = TimeSpan.FromMinutes(10);

    private const int MaxAttempts = 3;

    /// <summary>The longest wait for an interrupted save to end; only the test of running out of it sets it.</summary>
    internal TimeSpan LookTimeout { get; set; } = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            // Captured before the tick: an upload during the tick completes it, so the sleep ends at once.
            var nextWake = wakeup.Next;

            try
            {
                await ProcessPendingAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogTickFailed(logger, ex);
            }

            using var sleep = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            var timer = Task.Delay(TickInterval, time, sleep.Token);
            var completed = await Task.WhenAny(timer, nextWake);
            sleep.Cancel();
            await completed;
        }
    }

    /// <summary>Makes the variants of every asset that is due, oldest first.</summary>
    public async Task ProcessPendingAsync(CancellationToken ct = default)
    {
        while (await ClaimAsync(ct) is { } claimed)
        {
            try
            {
                await ProcessAsync(claimed.Id, claimed.FilePath, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The claim stays: the asset is taken again when it runs out, at most MaxAttempts times in all.
                LogAssetFailed(logger, claimed.Id, ex.GetType().Name);
            }
        }
    }

    private sealed record Claim(Guid Id, string FilePath);

    private sealed record Variant(int Width, int Height, string FilePath);

    private async Task<Claim?> ClaimAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var now = time.GetUtcNow().UtcDateTime;
        var abandoned = now - ClaimTimeout;
        Claim? claim = null;

        // Nothing is claimed while another instance holds the lock; it claims the next asset itself.
        await BackgroundJobLock.TryRunAsync(db, BackgroundJobIds.MediaVariants, async token =>
        {
            var asset = await db.MediaAssets
                .Where(a => a.VariantsProcessedAt == null
                    && a.VariantAttempts < MaxAttempts
                    && (a.VariantsClaimedAt == null || a.VariantsClaimedAt < abandoned))
                .OrderBy(a => a.UploadedAt)
                .ThenBy(a => a.Id)
                .FirstOrDefaultAsync(token);
            if (asset is null)
                return;

            asset.VariantsClaimedAt = now;
            asset.VariantAttempts++;
            await db.SaveChangesAsync(token);
            claim = new Claim(asset.Id, asset.FilePath);
        }, ct);

        return claim;
    }

    private async Task ProcessAsync(Guid id, string filePath, CancellationToken ct)
    {
        Stream original;
        try
        {
            original = storage.OpenRead(filePath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Gone for good (a lost volume, a manual delete): nothing to retry.
            await SaveAsync(id, null, [], ct);
            return;
        }

        byte[] bytes;
        await using (original)
        {
            using var buffer = new MemoryStream();
            await original.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        using var data = SKData.CreateCopy(bytes);
        var header = await OnDedicatedThreadAsync(() => ImageVariants.ReadHeader(data));

        // The files that nothing refers to unless the save says so.
        List<Variant> written = [];
        var saved = false;
        try
        {
            if (header is { Eligible: true })
                await WriteVariantsAsync(id, data, bytes.Length, header, written, ct);

            saved = await SaveAsync(id, header, written, ct);
        }
        finally
        {
            // The asset was deleted meanwhile, or nothing could be saved: the files are nobody's.
            if (!saved)
                DeleteFiles(id, written);
        }
    }

    private async Task WriteVariantsAsync(
        Guid id, SKData data, int originalLength, ImageHeader header, List<Variant> written, CancellationToken ct)
    {
        var targets = ImageVariants.Targets(header.Width, header.Height);
        if (targets.Count == 0)
            return;

        using var source = await OnDedicatedThreadAsync(() => ImageVariants.Decode(data));
        if (source is null)
            return;

        foreach (var size in targets)
        {
            ct.ThrowIfCancellationRequested();
            var encoded = await OnDedicatedThreadAsync(() =>
            {
                using var bitmap = ImageVariants.Resize(source, size);
                return ImageVariants.Encode(bitmap, header.Format);
            });

            // A copy that saves nothing is not worth offering.
            if (encoded.Length >= originalLength)
                continue;

            var path = await storage.SaveAsync(new MemoryStream(encoded), $"{size.Width}.webp", "image/webp", $"variants/{id:N}", ct);
            written.Add(new Variant(size.Width, size.Height, path));
        }
    }

    /// <summary>Skia's calls are synchronous and can take seconds: they get a thread of their own, not one of the pool's.</summary>
    private static Task<T> OnDedicatedThreadAsync<T>(Func<T> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>
    /// Records the outcome; false when there is nothing to record it on (deleted, or another instance finished it). The save
    /// is done once the commit returns. When the commit throws it may still have been applied, so
    /// <paramref name="variants"/> is cut down to the files that are safe to delete.
    /// </summary>
    private async Task<bool> SaveAsync(Guid id, ImageHeader? header, List<Variant> variants, CancellationToken ct)
    {
        var committing = false;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);

            // Locked, like the delete paths lock it: either the delete sees the variants or this finds no asset.
            var assets = await db.MediaAssets.FromSql($"""SELECT * FROM "MediaAssets" WHERE "Id" = {id} FOR UPDATE""").ToListAsync(ct);
            if (assets is not [{ VariantsProcessedAt: null } asset])
                return false;

            asset.Width = header?.Width;
            asset.Height = header?.Height;
            asset.VariantsProcessedAt = time.GetUtcNow().UtcDateTime;
            db.MediaVariants.AddRange(variants.Select(v => new MediaVariant { MediaAssetId = id, Width = v.Width, Height = v.Height, FilePath = v.FilePath }));

            // The sizes travel inside post DTOs, so every cached read is stale now.
            await cacheNotifier.SaveAndNotifyAsync(db, CacheGroup.All, ct);
            committing = true;
            await transaction.CommitAsync(CancellationToken.None);
        }
        // By here the transaction and its context are disposed, so the look does not wait for a lock of our own. A failure
        // to dispose them arrives here too, instead of the commit's.
        catch when (committing)
        {
            await KeepReferencedFilesAsync(id, variants);
            throw;
        }

        await cacheNotifier.TryInvalidateLocalAsync(CacheGroup.All, logger);
        return true;
    }

    /// <summary>
    /// Takes the files that a row refers to out of <paramref name="variants"/>, looking on the primary with a fresh context.
    /// All of them when the rows cannot be read: an orphaned file is harmless, a row without its file is not.
    /// </summary>
    private async Task KeepReferencedFilesAsync(Guid id, List<Variant> variants)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
            db.Database.SetCommandTimeout(LookTimeout);
            // Not the tick's token anywhere here: a shutdown may be what broke the commit.
            await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);
            // The server may still be applying the save, which holds the row FOR UPDATE: this waits for it to commit or
            // roll back. No row means the asset is gone, and its variant rows with it.
            await db.Database.ExecuteSqlAsync($"""SELECT 1 FROM "MediaAssets" WHERE "Id" = {id} FOR SHARE""", CancellationToken.None);
            var referenced = await db.MediaVariants.AsNoTracking()
                .Where(v => v.MediaAssetId == id)
                .Select(v => v.FilePath)
                .ToListAsync(CancellationToken.None);
            variants.RemoveAll(v => referenced.Contains(v.FilePath));
        }
        catch (Exception ex)
        {
            LogKeptVariantFiles(logger, ex, id);
            variants.Clear();
        }
    }

    private void DeleteFiles(Guid id, IEnumerable<Variant> variants)
    {
        foreach (var variant in variants)
        {
            try
            {
                storage.Delete(variant.FilePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogFailedToDeleteVariant(logger, ex, variant.FilePath, id);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The variant files of media asset {AssetId} are kept: its rows could not be read after a failed commit.")]
    private static partial void LogKeptVariantFiles(ILogger logger, Exception exception, Guid assetId);

    [LoggerMessage(Level = LogLevel.Error, Message = "The media variant service failed.")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No variants for media asset {AssetId}: {ExceptionType}")]
    private static partial void LogAssetFailed(ILogger logger, Guid assetId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to delete variant file {FilePath} of media asset {AssetId}")]
    private static partial void LogFailedToDeleteVariant(ILogger logger, Exception exception, string filePath, Guid assetId);
}
