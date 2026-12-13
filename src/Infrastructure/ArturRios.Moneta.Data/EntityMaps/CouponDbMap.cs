using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class CouponDbMap
{
    public static void Configure(this EntityTypeBuilder<Coupon> coupon)
    {
        coupon.ToTable("coupon", table =>
        {
            table.HasCheckConstraint("ck_coupon_discount",
                "(percent_off IS NULL) <> (amount_off IS NULL) AND (percent_off IS NULL OR " +
                "(percent_off > 0 AND percent_off <= 100)) AND (amount_off IS NULL OR " +
                "(amount_off > 0 AND currency IS NOT NULL))");
        });
        coupon.HasKey(x => x.Id);
        coupon.Property(x => x.PublicId).IsRequired();
        coupon.HasIndex(x => x.PublicId).IsUnique();
        coupon.Property(x => x.Code).IsRequired().HasMaxLength(Coupon.CodeMaxLength);
        coupon.Property(x => x.NormalizedCode).IsRequired().HasMaxLength(Coupon.CodeMaxLength);
        coupon.HasIndex(x => new { x.SellerId, x.NormalizedCode }).IsUnique();
        coupon.Property(x => x.PercentOff).HasPrecision(5, 2);
        coupon.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
        coupon.Property(x => x.Duration).IsRequired().HasConversion<string>().HasMaxLength(16);
        coupon.Property(x => x.Uses).IsRequired();
        coupon.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
        coupon.HasMany(x => x.Products).WithMany().UsingEntity(
            "coupon_product",
            right => right.HasOne(typeof(Product)).WithMany().HasForeignKey("product_id")
                .OnDelete(DeleteBehavior.Restrict),
            left => left.HasOne(typeof(Coupon)).WithMany().HasForeignKey("coupon_id")
                .OnDelete(DeleteBehavior.Cascade),
            join => join.HasKey("coupon_id", "product_id"));
    }
}
