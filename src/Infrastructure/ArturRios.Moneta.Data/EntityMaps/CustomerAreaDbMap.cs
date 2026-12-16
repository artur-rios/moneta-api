using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

/// <summary>System Requirements Document §4.13: session links and customer sessions, kept by their tokens' hashes.</summary>
public static class CustomerAreaDbMap
{
    public static void Configure(this EntityTypeBuilder<SessionLink> link)
    {
        link.ToTable("session_link");
        link.HasKey(x => x.Id);
        link.Property(x => x.TokenHash).IsRequired();
        link.HasIndex(x => x.TokenHash).IsUnique();
        link.Property(x => x.ReturnUrl).HasMaxLength(Checkout.UrlMaxLength);
        link.Property(x => x.ExpiresAt).IsRequired();
        link.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
    }

    public static void Configure(this EntityTypeBuilder<CustomerSession> session)
    {
        session.ToTable("customer_session");
        session.HasKey(x => x.Id);
        session.Property(x => x.PublicId).IsRequired();
        session.HasIndex(x => x.PublicId).IsUnique();
        session.Property(x => x.TokenHash).IsRequired();
        session.HasIndex(x => x.TokenHash).IsUnique();
        session.Property(x => x.LastSeenAt).IsRequired();
        session.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
    }
}
