using Croft.Shared.Enums;

namespace Croft.Api.Models;

public class MediaAsset
{
    public Guid Id { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string OriginalName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public string? AltText { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public DateTime UploadedAt { get; set; }
    public string UploadedBy { get; set; } = string.Empty;
    public MediaAssetScope Scope { get; set; }

    public Guid? PostId { get; set; }
    public Post? Post { get; set; }

    /// <summary>The upright natural size of the image; null until processed, or when the header cannot be read.</summary>
    public int? Width { get; set; }
    public int? Height { get; set; }

    /// <summary>Set once the variants are made (or decided against); null means the asset is still to do.</summary>
    public DateTime? VariantsProcessedAt { get; set; }

    /// <summary>When an instance last took the asset; a claim older than ten minutes is abandoned.</summary>
    public DateTime? VariantsClaimedAt { get; set; }

    public int VariantAttempts { get; set; }

    public ICollection<MediaVariant> Variants { get; set; } = [];
}
