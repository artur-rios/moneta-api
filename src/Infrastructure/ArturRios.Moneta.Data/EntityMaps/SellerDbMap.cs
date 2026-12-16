using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class SellerDbMap
{
    public static void Configure(this EntityTypeBuilder<Seller> seller)
    {
        seller.ToTable("seller", table =>
        {
            // §4.2's ranges, held by the database as well as by the settings' validation (FR-ST-04, FR-ST-06).
            table.HasCheckConstraint("ck_seller_suspension_days", "suspension_days BETWEEN 1 AND 90");
            table.HasCheckConstraint("ck_seller_retention_years", "retention_years >= 5");
        });
        seller.HasKey(x => x.Id);
        seller.Property(x => x.PublicId).IsRequired();
        seller.HasIndex(x => x.PublicId).IsUnique();
        seller.Property(x => x.Name).IsRequired().HasMaxLength(Seller.NameMaxLength);
        seller.Property(x => x.Country).IsRequired().HasMaxLength(2).IsFixedLength();
        seller.Property(x => x.State).IsRequired().HasConversion<string>().HasMaxLength(16);
        seller.Property(x => x.CreatedAt).IsRequired();
        seller.HasMany(x => x.Members).WithOne(x => x.Seller).HasForeignKey(x => x.SellerId)
            .OnDelete(DeleteBehavior.Restrict);
        seller.HasMany(x => x.Changes).WithOne(x => x.Seller).HasForeignKey(x => x.SellerId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
