using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class FormerMemberDbMap
{
    public static void Configure(this EntityTypeBuilder<FormerMember> former)
    {
        former.ToTable("former_member");
        former.HasKey(x => x.Id);
        // One per person and seller: ending a membership again moves its date (UC-06).
        former.HasIndex(x => new { x.SellerId, x.HeimdallIdentityId }).IsUnique();
        former.Property(x => x.EndedAt).IsRequired();
        former.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Cascade);
    }
}
