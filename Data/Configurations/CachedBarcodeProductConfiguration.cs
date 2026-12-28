using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Data.Configurations;

public sealed class CachedBarcodeProductConfiguration
    : IEntityTypeConfiguration<CachedBarcodeProduct>
{
    public void Configure(EntityTypeBuilder<CachedBarcodeProduct> builder)
    {
        builder.ToTable("CachedBarcodeProducts");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.NormalizedBarcode).IsRequired().HasMaxLength(64);
        builder.Property(x => x.Source).IsRequired().HasMaxLength(64);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(200);
        builder.Property(x => x.Brand).HasMaxLength(100);
        builder.Property(x => x.ModelNumber).HasMaxLength(100);
        builder.Property(x => x.Description).HasMaxLength(2000);
        builder.Property(x => x.SuggestedCategoryName).HasMaxLength(120);
        builder.Property(x => x.SuggestedUnit).HasMaxLength(32);
        builder.Property(x => x.ThumbnailUrl).HasMaxLength(1000);

        builder.Property(x => x.CreatedBy).IsRequired().HasMaxLength(256);
        builder.Property(x => x.ModifiedBy).IsRequired().HasMaxLength(256);

        builder.HasIndex(x => x.NormalizedBarcode).IsUnique();
        builder.HasIndex(x => x.ExpiresAt);
    }
}
