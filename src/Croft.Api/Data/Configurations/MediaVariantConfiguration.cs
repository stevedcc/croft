using Croft.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Croft.Api.Data.Configurations;

public class MediaVariantConfiguration : IEntityTypeConfiguration<MediaVariant>
{
    public void Configure(EntityTypeBuilder<MediaVariant> builder)
    {
        builder.HasKey(x => new { x.MediaAssetId, x.Width });
        builder.Property(x => x.Width).ValueGeneratedNever();
        builder.Property(x => x.FilePath).HasMaxLength(1024).IsRequired();
    }
}
