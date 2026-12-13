using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class MemberDbMap
{
    public static void Configure(this EntityTypeBuilder<Member> member)
    {
        member.ToTable("member");
        member.HasKey(x => x.Id);
        member.Property(x => x.PublicId).IsRequired();
        member.HasIndex(x => x.PublicId).IsUnique();
        // One membership per person and seller (§4.4).
        member.HasIndex(x => new { x.SellerId, x.HeimdallIdentityId }).IsUnique();
        // A person's sellers are read by their identity at every sign-in and seller choice (FR-AU-04).
        member.HasIndex(x => x.HeimdallIdentityId);
        member.Property(x => x.Email).IsRequired().HasMaxLength(SellerInvitation.EmailMaxLength);
        member.Property(x => x.Role).IsRequired().HasConversion<string>().HasMaxLength(16);
        member.Property(x => x.JoinedAt).IsRequired();
    }
}
