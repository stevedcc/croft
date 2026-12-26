namespace Croft.Shared.Contracts;

/// <summary>The upright natural size and the widths that exist, ascending. Null on a DTO: dimensions unknown.</summary>
public record ImageSizesDto(int Width, int Height, IReadOnlyList<int> VariantWidths);

/// <summary>The size of one image of a post's body.</summary>
public record PostImageDto(Guid Id, ImageSizesDto Sizes);
