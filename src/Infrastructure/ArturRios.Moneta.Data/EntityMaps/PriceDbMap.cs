using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class PriceDbMap
{
    public static void Configure(this EntityTypeBuilder<Price> price)
    {
        price.ToTable("price", table =>
        {
            table.HasCheckConstraint("ck_price_amount",
                "(amount_brl IS NOT NULL OR amount_usd IS NOT NULL) AND (amount_brl IS NULL OR amount_brl > 0) " +
                "AND (amount_usd IS NULL OR amount_usd > 0)");
            table.HasCheckConstraint("ck_price_trial_days",
                $"trial_days IS NULL OR trial_days BETWEEN {Price.MinTrialDays} AND {Price.MaxTrialDays}");
        });
        price.HasKey(x => x.Id);
        price.Property(x => x.PublicId).IsRequired();
        price.HasIndex(x => x.PublicId).IsUnique();
        price.Property(x => x.Interval).HasConversion<string>().HasMaxLength(16);
        price.Property(x => x.PerSeat).IsRequired();
        price.Ignore(x => x.Terms);
        price.Ignore(x => x.Frozen);
        price.HasIndex(x => x.ProductId);
        price.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}
