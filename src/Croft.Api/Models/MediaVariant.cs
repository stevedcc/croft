namespace Croft.Api.Models;

/// <summary>One smaller WebP copy of an image, keyed by the asset and its width.</summary>
public class MediaVariant
{
    public Guid MediaAssetId { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string FilePath { get; set; } = string.Empty;
}
