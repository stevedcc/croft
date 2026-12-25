using Croft.Api.Data;
using Croft.Api.Identity;
using Croft.Api.Models;
using Croft.Api.Services;
using Croft.Shared.Contracts;
using Croft.Shared.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Croft.Api.Controllers;

[ApiController]
[Route("api/media")]
public partial class MediaController(
    IMediaService mediaService, IFileStorage fileStorage, BlogDbContext db, ILogger<MediaController> logger, IConfiguration configuration) : ControllerBase
{
    [HttpPost]
    [Authorize(Roles = "Admin")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 10 * 1024 * 1024)]
    public async Task<IActionResult> Upload(
        IFormFile file,
        [FromForm] Guid? postId,
        [FromForm] MediaAssetScope scope = MediaAssetScope.Global,
        CancellationToken ct = default)
    {
        var userId = User.GetUserId();
        var userName = User.GetUserName();
        var asset = await mediaService.UploadAsync(file, postId, scope, userId, userName, ct);
        return Created($"/api/media/{asset.Id}", asset);
    }

    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> List(int? page, int? pageSize, string? q, CancellationToken ct)
    {
        // With any of page/pageSize/q this is the paged contract (PagedResult, newest first);
        // without them the legacy full array (seed scripts and raw callers parse it).
        if (page.HasValue || pageSize.HasValue || q is not null)
            return Ok(await mediaService.ListGlobalAsync(page ?? 1, pageSize ?? 10, q, ct));

        var assets = await mediaService.ListGlobalAsync(ct);
        return Ok(assets);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(Guid id, UpdateMediaRequest request, CancellationToken ct)
    {
        var asset = await mediaService.UpdateAsync(id, request, ct);
        return asset is null ? NotFound() : Ok(asset);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var deleted = await mediaService.DeleteAsync(id, ct);
        return deleted ? NoContent() : NotFound();
    }

    [HttpGet("{id:guid}")]
    [AllowAnonymous]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var asset = await db.MediaAssets.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, ct);
        if (asset is null)
            return NotFound();

        var access = await CheckAccessAsync(asset, ct);
        return access.Refused ? Forbid() : ServeFile(asset.Id, asset.FilePath, asset.ContentType, access.IsPublic);
    }

    /// <summary>A smaller WebP copy of an image (brief 22a), guarded exactly like the original. An unknown width, or an
    /// image without that variant, is a 404: never the original.</summary>
    [HttpGet("{id:guid}/{width:int}.webp")]
    [AllowAnonymous]
    public async Task<IActionResult> GetVariant(Guid id, int width, CancellationToken ct)
    {
        var asset = await db.MediaAssets.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, ct);
        if (asset is null)
            return NotFound();

        var access = await CheckAccessAsync(asset, ct);
        if (access.Refused)
            return Forbid();

        var path = await FindVariantPathAsync(id, width, ct);
        if (path is null && PublicReadRequest.IsAnonymousRead(HttpContext) && !string.IsNullOrWhiteSpace(configuration["Database:ReadHost"]))
        {
            // The replica may not have replayed the rows yet, and a browser does not fall back from srcset to src.
            using (PrimaryRefill.Begin())
                path = await FindVariantPathAsync(id, width, ct);
        }

        return path is null ? NotFound() : ServeFile(id, path, "image/webp", access.IsPublic);
    }

    private Task<string?> FindVariantPathAsync(Guid id, int width, CancellationToken ct) =>
        db.MediaVariants.AsNoTracking()
            .Where(v => v.MediaAssetId == id && v.Width == width)
            .Select(v => v.FilePath)
            .FirstOrDefaultAsync(ct);

    /// <summary>Who may see the files of an asset, and whether a shared cache may keep them.</summary>
    private sealed record MediaAccess(bool Refused, bool IsPublic);

    private async Task<MediaAccess> CheckAccessAsync(MediaAsset asset, CancellationToken ct)
    {
        // Only the owning post's status decides who may see the file: a projection, not the Post
        // row with its Markdown (up to 200,000 characters) and search vector, on every image request.
        PostStatus? ownerStatus = null;
        if (asset.Scope == MediaAssetScope.PostSpecific)
        {
            ownerStatus = await db.Posts.AsNoTracking()
                .Where(p => p.Id == asset.PostId)
                .Select(p => (PostStatus?)p.Status)
                .FirstOrDefaultAsync(ct);
            if (ownerStatus is { } status && status != PostStatus.Published)
            {
                if (!User.IsInRole("Admin") && !User.IsInRole("Editor"))
                    return new MediaAccess(Refused: true, IsPublic: false);
            }
        }

        var isPublic = asset.Scope == MediaAssetScope.Global
            || ownerStatus == PostStatus.Published;
        return new MediaAccess(Refused: false, isPublic);
    }

    private IActionResult ServeFile(Guid assetId, string filePath, string contentType, bool isPublic)
    {
        Stream stream;
        try
        {
            stream = fileStorage.OpenRead(filePath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // A row without its file (a lost volume, a manual delete): a missing image, not a server
            // fault. A Warning so an operator notices; never an Error. Only reached once the access
            // rules above have passed, so a caller who may not see the asset learns nothing.
            LogFileMissing(assetId, filePath);
            return NotFound();
        }

        Response.Headers["X-Content-Type-Options"] = "nosniff";

        Response.Headers.CacheControl = isPublic
            ? "public, max-age=86400"
            : "no-store";

        return File(stream, contentType);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Media asset {AssetId} has no file at {FilePath}")]
    private partial void LogFileMissing(Guid assetId, string filePath);
}

[ApiController]
[Route("api/posts/{postId:guid}/media")]
public class PostMediaController(IMediaService mediaService) : ControllerBase
{
    [HttpGet]
    [Authorize(Roles = "Admin,Editor")]
    public async Task<IActionResult> List(Guid postId, int? page, int? pageSize, string? q, CancellationToken ct)
    {
        // With any of page/pageSize/q this is the paged contract (PagedResult, newest first);
        // without them the legacy full listing in upload order.
        if (page.HasValue || pageSize.HasValue || q is not null)
            return Ok(await mediaService.ListForPostAsync(postId, page ?? 1, pageSize ?? 10, q, ct));

        var assets = await mediaService.ListForPostAsync(postId, ct);
        return Ok(assets);
    }
}
