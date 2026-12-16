using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class EventDbMap
{
    public static void Configure(this EntityTypeBuilder<Event> recorded)
    {
        recorded.ToTable("event");
        recorded.HasKey(x => x.Id);
        recorded.Property(x => x.PublicId).IsRequired();
        recorded.HasIndex(x => x.PublicId).IsUnique();
        recorded.Property(x => x.Type).IsRequired().HasMaxLength(EventTypes.MaxLength);
        recorded.Property(x => x.Payload).IsRequired().HasColumnType("jsonb");
        recorded.Property(x => x.CreatedAt).IsRequired();
        recorded.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
    }

    public static void Configure(this EntityTypeBuilder<WebhookDelivery> delivery)
    {
        delivery.ToTable("webhook_delivery");
        delivery.HasKey(x => x.Id);
        delivery.Property(x => x.PublicId).IsRequired();
        delivery.HasIndex(x => x.PublicId).IsUnique();
        delivery.Property(x => x.State).IsRequired().HasConversion<string>().HasMaxLength(16);
        delivery.Property(x => x.CreatedAt).IsRequired();
        delivery.Property(x => x.NextAttemptAt).IsRequired();
        delivery.HasOne(x => x.Event).WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Restrict);
        delivery.HasOne(x => x.Integration).WithMany().HasForeignKey(x => x.IntegrationId)
            .OnDelete(DeleteBehavior.Restrict);

        // The delivery job's claim: the due pending deliveries, oldest first.
        delivery.HasIndex(x => new { x.State, x.NextAttemptAt });
        // An integration's deliveries, newest first (FR-EV-10).
        delivery.HasIndex(x => new { x.IntegrationId, x.CreatedAt });
    }

    public static void Configure(this EntityTypeBuilder<CompanyNotification> notification)
    {
        notification.ToTable("company_notification");
        notification.HasKey(x => x.Id);
        notification.Property(x => x.CompanyEventId).IsRequired().HasMaxLength(CompanyNotification.EventIdMaxLength);
        notification.Property(x => x.ReceivedAt).IsRequired();
        notification.HasOne(x => x.PaymentAccount).WithMany().HasForeignKey(x => x.PaymentAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        // FR-GW-13: each company event once per account.
        notification.HasIndex(x => new { x.PaymentAccountId, x.CompanyEventId }).IsUnique();
    }
}
