using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class OutgoingEmailDbMap
{
    public static void Configure(this EntityTypeBuilder<OutgoingEmail> email)
    {
        email.ToTable("outgoing_email");
        email.HasKey(x => x.Id);
        email.Property(x => x.PublicId).IsRequired();
        email.HasIndex(x => x.PublicId).IsUnique();
        email.Property(x => x.To).IsRequired().HasMaxLength(SellerInvitation.EmailMaxLength);
        email.Property(x => x.ReplyTo).HasMaxLength(SellerInvitation.EmailMaxLength);
        email.Property(x => x.ProtectedContent).IsRequired();
        email.Property(x => x.State).IsRequired().HasConversion<string>().HasMaxLength(16);
        email.Property(x => x.CreatedAt).IsRequired();
        email.Property(x => x.NextAttemptAt).IsRequired();

        // The sending job's claim: the due pending emails, oldest first.
        email.HasIndex(x => new { x.State, x.NextAttemptAt });
    }
}
