using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class ProductDbMap
{
    public static void Configure(this EntityTypeBuilder<Product> product)
    {
        product.ToTable("product");
        product.HasKey(x => x.Id);
        product.Property(x => x.PublicId).IsRequired();
        product.HasIndex(x => x.PublicId).IsUnique();
        product.Property(x => x.Name).IsRequired().HasMaxLength(Product.NameMaxLength);
        product.Property(x => x.Description).HasMaxLength(Product.DescriptionMaxLength);
        product.Property(x => x.Kind).IsRequired().HasConversion<string>().HasMaxLength(16);
        product.HasIndex(x => x.SellerId);
        product.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
    }
}
