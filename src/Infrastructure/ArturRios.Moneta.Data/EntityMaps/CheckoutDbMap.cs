using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class CheckoutDbMap
{
    public static void Configure(this EntityTypeBuilder<Customer> customer)
    {
        customer.ToTable("customer");
        customer.HasKey(x => x.Id);
        customer.Property(x => x.PublicId).IsRequired();
        customer.HasIndex(x => x.PublicId).IsUnique();
        customer.Property(x => x.Email).HasMaxLength(Customer.EmailMaxLength);
        customer.Property(x => x.NormalizedEmail).HasMaxLength(Customer.EmailMaxLength);
        customer.Property(x => x.Name).HasMaxLength(Customer.NameMaxLength);
        customer.Property(x => x.BillingCountry).IsRequired().HasMaxLength(2).IsFixedLength();
        customer.Property(x => x.Reference).HasMaxLength(Customer.ReferenceMaxLength);
        customer.Property(x => x.TaxNumber).HasMaxLength(TaxNumbers.MaxLength);
        customer.Property(x => x.TrialProducts).IsRequired();
        customer.Property(x => x.CreatedAt).IsRequired();
        customer.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);

        // FR-CU-01: one customer per email in a seller, ignoring case; an erased email frees it.
        customer.HasIndex(x => new { x.SellerId, x.NormalizedEmail }).IsUnique()
            .HasFilter("normalized_email IS NOT NULL");
        customer.HasIndex(x => new { x.SellerId, x.Reference });
    }

    public static void Configure(this EntityTypeBuilder<Checkout> checkout)
    {
        checkout.ToTable("checkout");
        checkout.HasKey(x => x.Id);
        checkout.Property(x => x.PublicId).IsRequired();
        checkout.HasIndex(x => x.PublicId).IsUnique();
        checkout.Property(x => x.Quantity).IsRequired();
        checkout.Property(x => x.Email).HasMaxLength(Customer.EmailMaxLength);
        checkout.Property(x => x.EmailFixed).IsRequired();
        checkout.Property(x => x.EmailCodeTriesLeft).IsRequired();
        checkout.Ignore(x => x.EmailCodeSent);
        checkout.Property(x => x.Reference).HasMaxLength(Customer.ReferenceMaxLength);
        checkout.Property(x => x.Metadata).IsRequired().HasColumnType("jsonb");
        checkout.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
        checkout.Property(x => x.State).IsRequired().HasConversion<string>().HasMaxLength(16);
        checkout.Property(x => x.SuccessUrl).IsRequired().HasMaxLength(Checkout.UrlMaxLength);
        checkout.Property(x => x.CancelUrl).IsRequired().HasMaxLength(Checkout.UrlMaxLength);
        checkout.Property(x => x.ExpiresAt).IsRequired();
        checkout.Property(x => x.CreatedAt).IsRequired();
        checkout.Ignore(x => x.MetadataEntries);
        checkout.Ignore(x => x.Totals);
        checkout.Property(x => x.CustomerName).HasMaxLength(Customer.NameMaxLength);
        checkout.Property(x => x.BillingCountry).HasMaxLength(2).IsFixedLength();
        checkout.Property(x => x.TaxNumber).HasMaxLength(TaxNumbers.MaxLength);
        checkout.Property(x => x.ConfirmationId).HasMaxLength(255);
        checkout.Property(x => x.FailureCode).HasMaxLength(100);
        checkout.Property(x => x.FailedAccountIds).IsRequired().HasColumnType("bigint[]").HasDefaultValueSql("'{}'");
        checkout.HasOne(x => x.PaymentAccount).WithMany().HasForeignKey(x => x.PaymentAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        checkout.HasOne(x => x.Subscription).WithMany().HasForeignKey(x => x.SubscriptionId)
            .OnDelete(DeleteBehavior.Restrict);
        checkout.HasOne(x => x.Bill).WithMany().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Restrict);
        checkout.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
        checkout.HasOne(x => x.Integration).WithMany().HasForeignKey(x => x.IntegrationId)
            .OnDelete(DeleteBehavior.Restrict);
        checkout.HasOne(x => x.Price).WithMany().HasForeignKey(x => x.PriceId).OnDelete(DeleteBehavior.Restrict);
        checkout.HasOne(x => x.Coupon).WithMany().HasForeignKey(x => x.CouponId).OnDelete(DeleteBehavior.Restrict);
        checkout.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        // The scheduler's expiry pass (FR-CK-28): the open checkouts past their expiry.
        checkout.HasIndex(x => new { x.State, x.ExpiresAt });
    }

    public static void Configure(this EntityTypeBuilder<IdempotencyRecord> record)
    {
        record.ToTable("idempotency_record");
        record.HasKey(x => x.Id);
        record.Property(x => x.Key).IsRequired().HasMaxLength(IdempotencyRecord.KeyMaxLength);
        record.Property(x => x.RequestHash).IsRequired();
        record.Property(x => x.StatusCode).IsRequired();
        record.Property(x => x.Response).IsRequired().HasColumnType("jsonb");
        record.Property(x => x.CreatedAt).IsRequired();
        record.Property(x => x.ExpiresAt).IsRequired();
        record.HasOne<Seller>().WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
        record.HasIndex(x => new { x.SellerId, x.Key }).IsUnique();
        record.HasIndex(x => x.ExpiresAt);
    }
}
