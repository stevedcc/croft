namespace Croft.Shared.Contracts;

public record BannerRefDto(string Url, string? AltText, ImageSizesDto? Sizes = null);
