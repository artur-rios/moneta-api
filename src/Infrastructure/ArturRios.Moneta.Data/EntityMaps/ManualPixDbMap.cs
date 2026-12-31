using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class ManualPixDbMap
{
    public static void Configure(this EntityTypeBuilder<ManualPix> manualPix)
    {
        manualPix.ToTable("manual_pix");
        // §4.5: the seller is the key, so a seller has one at most; it is never generated.
        manualPix.HasKey(x => x.Id);
        manualPix.Property(x => x.Id).HasColumnName("seller_id").ValueGeneratedNever();
        manualPix.Property(x => x.PixKey).IsRequired();
        manualPix.Property(x => x.ReceiverName).IsRequired();
        manualPix.Property(x => x.ReceiverCity).IsRequired();
        manualPix.Property(x => x.On).IsRequired();
        manualPix.HasOne(x => x.Seller).WithOne().HasForeignKey<ManualPix>(x => x.Id)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
