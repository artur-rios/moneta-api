using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class MemberInvitationDbMap
{
    public static void Configure(this EntityTypeBuilder<MemberInvitation> invitation)
    {
        invitation.ToTable("member_invitation");
        invitation.HasKey(x => x.Id);
        invitation.Property(x => x.PublicId).IsRequired();
        invitation.HasIndex(x => x.PublicId).IsUnique();
        invitation.Property(x => x.Email).IsRequired().HasMaxLength(Invitation.EmailMaxLength);
        // FR-MB-02: one open invitation per address and seller, held here when two requests race past the handler's
        // check.
        invitation.HasIndex(x => new { x.SellerId, x.Email }).IsUnique().HasFilter("state = 'Open'");
        invitation.Property(x => x.Role).IsRequired().HasConversion<string>().HasMaxLength(16);
        invitation.Property(x => x.TokenHash).IsRequired();
        invitation.HasIndex(x => x.TokenHash).IsUnique();
        invitation.Property(x => x.State).IsRequired().HasConversion<string>().HasMaxLength(16);
        invitation.Property(x => x.HeimdallResult).IsRequired().HasConversion<string>().HasMaxLength(32);
        invitation.Property(x => x.InvitedBy).IsRequired();
        invitation.Property(x => x.CreatedAt).IsRequired();
        invitation.Property(x => x.ExpiresAt).IsRequired();
        invitation.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
        invitation.HasOne(x => x.OutgoingEmail).WithMany().HasForeignKey(x => x.OutgoingEmailId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
