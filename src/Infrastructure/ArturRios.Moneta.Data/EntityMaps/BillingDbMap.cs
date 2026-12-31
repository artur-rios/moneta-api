using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class BillingDbMap
{
    public static void Configure(this EntityTypeBuilder<PaymentMethod> method)
    {
        method.ToTable("payment_method");
        method.HasKey(x => x.Id);
        method.Property(x => x.PublicId).IsRequired();
        method.HasIndex(x => x.PublicId).IsUnique();
        method.Property(x => x.Kind).IsRequired().HasConversion<string>().HasMaxLength(16);
        method.Property(x => x.Token).IsRequired().HasMaxLength(255);
        method.Property(x => x.CompanyCustomerToken).IsRequired().HasMaxLength(255);
        method.Property(x => x.CardIssuerCountry).HasMaxLength(2).IsFixedLength();
        method.Property(x => x.CardBrand).HasMaxLength(32);
        method.Property(x => x.CardLast4).HasMaxLength(4).IsFixedLength();
        method.Property(x => x.CardExpiry).HasMaxLength(7).IsFixedLength();
        method.Property(x => x.State).IsRequired().HasConversion<string>().HasMaxLength(16);
        method.Property(x => x.CreatedAt).IsRequired();
        method.Property(x => x.RemovalDue).IsRequired().HasDefaultValue(false);
        method.HasIndex(x => x.RemovalDue).HasFilter("removal_due");
        method.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        method.HasOne(x => x.PaymentAccount).WithMany().HasForeignKey(x => x.PaymentAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    public static void Configure(this EntityTypeBuilder<Subscription> subscription)
    {
        subscription.ToTable("subscription");
        subscription.HasKey(x => x.Id);
        subscription.Property(x => x.PublicId).IsRequired();
        subscription.HasIndex(x => x.PublicId).IsUnique();
        subscription.Property(x => x.Quantity).IsRequired();
        subscription.Property(x => x.Currency).IsRequired().HasMaxLength(3).IsFixedLength();
        subscription.Property(x => x.State).IsRequired().HasConversion<string>().HasMaxLength(16);
        subscription.Property(x => x.AnchorDay).IsRequired();
        subscription.Property(x => x.CurrentPeriodStart).IsRequired();
        subscription.Property(x => x.CurrentPeriodEnd).IsRequired();
        subscription.Property(x => x.CancelAtPeriodEnd).IsRequired();
        subscription.Property(x => x.PaysByPixEachPeriod).IsRequired();
        subscription.Property(x => x.Metadata).IsRequired().HasColumnType("jsonb");
        subscription.Property(x => x.CreatedAt).IsRequired();
        subscription.Ignore(x => x.GivesAccess);
        subscription.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
        subscription.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);
        subscription.HasOne(x => x.Price).WithMany().HasForeignKey(x => x.PriceId).OnDelete(DeleteBehavior.Restrict);
        subscription.HasOne(x => x.Coupon).WithMany().HasForeignKey(x => x.CouponId).OnDelete(DeleteBehavior.Restrict);
        subscription.HasOne(x => x.DefaultMethod).WithMany().HasForeignKey(x => x.DefaultMethodId)
            .OnDelete(DeleteBehavior.Restrict);
        subscription.HasOne(x => x.BackupMethod).WithMany().HasForeignKey(x => x.BackupMethodId)
            .OnDelete(DeleteBehavior.Restrict);
        subscription.HasOne(x => x.ScheduledPrice).WithMany().HasForeignKey(x => x.ScheduledPriceId)
            .OnDelete(DeleteBehavior.Restrict);
        subscription.HasOne(x => x.Integration).WithMany().HasForeignKey(x => x.IntegrationId)
            .OnDelete(DeleteBehavior.Restrict);

        // The renewal pass (FR-SB-03): the periods ending.
        subscription.HasIndex(x => new { x.State, x.CurrentPeriodEnd });
    }

    public static void Configure(this EntityTypeBuilder<Bill> bill)
    {
        bill.ToTable("bill");
        bill.HasKey(x => x.Id);
        bill.Property(x => x.PublicId).IsRequired();
        bill.HasIndex(x => x.PublicId).IsUnique();
        bill.Property(x => x.Reason).IsRequired().HasConversion<string>().HasMaxLength(16);
        bill.Property(x => x.Currency).IsRequired().HasMaxLength(3).IsFixedLength();
        bill.Property(x => x.Total).IsRequired();
        bill.Property(x => x.DueAt).IsRequired();
        bill.Property(x => x.State).IsRequired().HasConversion<string>().HasMaxLength(16);
        bill.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
        bill.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        bill.HasOne(x => x.Subscription).WithMany().HasForeignKey(x => x.SubscriptionId)
            .OnDelete(DeleteBehavior.Restrict);
        bill.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Cascade);
        bill.ToTable(table => table.HasCheckConstraint("ck_bill_total_not_negative", "total >= 0"));

        bill.Property(x => x.Attempts).IsRequired();

        // UC-27: the retries due.
        bill.HasIndex(x => x.NextRetryAt).HasFilter("next_retry_at IS NOT NULL");

        // A subscription's bills, of every reason (the unique index below covers renewals only).
        bill.HasIndex(x => x.SubscriptionId);

        // UC-26 AF-09: one renewal bill per subscription and period, so two scheduler instances never both bill it.
        bill.HasIndex(x => new { x.SubscriptionId, x.PeriodStart }).IsUnique()
            .HasFilter("reason = 'Renewal'");

        // UC-28: the terms a change bill pays for, and one change awaiting its payment per subscription at a time.
        bill.HasOne(x => x.ChangePrice).WithMany().HasForeignKey(x => x.ChangePriceId)
            .OnDelete(DeleteBehavior.Restrict);
        bill.Property(x => x.ChangeStartsPeriod).IsRequired().HasDefaultValue(false);
        bill.HasIndex(x => x.SubscriptionId, "ix_bill_subscription_id_open_change").IsUnique()
            .HasFilter("reason = 'Change' AND state = 'Open'").HasDatabaseName("ix_bill_subscription_id_open_change");

        // UC-30: the customer's current card attempt on an overdue bill, and the accounts that failed it.
        bill.HasOne(x => x.PayAccount).WithMany().HasForeignKey(x => x.PayAccountId).OnDelete(DeleteBehavior.Restrict);
        bill.Property(x => x.PayConfirmationId).HasMaxLength(255);
        bill.Property(x => x.PayFailedAccountIds).IsRequired().HasColumnType("bigint[]").HasDefaultValueSql("'{}'");
    }

    /// <summary>UC-31: a card being added for a subscription, found again by its confirmation (FR-GW-17).</summary>
    public static void Configure(this EntityTypeBuilder<MethodSetup> setup)
    {
        setup.ToTable("method_setup");
        setup.HasKey(x => x.Id);
        setup.Property(x => x.PublicId).IsRequired();
        setup.HasIndex(x => x.PublicId).IsUnique();
        setup.Property(x => x.Currency).IsRequired().HasMaxLength(3).IsFixedLength();
        setup.Property(x => x.ConfirmationId).HasMaxLength(255);
        setup.HasIndex(x => x.ConfirmationId);
        setup.Property(x => x.FailedAccountIds).IsRequired().HasColumnType("bigint[]").HasDefaultValueSql("'{}'");
        setup.Property(x => x.CreatedAt).IsRequired();
        setup.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        setup.HasOne(x => x.Subscription).WithMany().HasForeignKey(x => x.SubscriptionId)
            .OnDelete(DeleteBehavior.Restrict);
        setup.HasOne(x => x.PaymentAccount).WithMany().HasForeignKey(x => x.PaymentAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        setup.HasOne(x => x.PaymentMethod).WithMany().HasForeignKey(x => x.PaymentMethodId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    public static void Configure(this EntityTypeBuilder<BillLine> line)
    {
        line.ToTable("bill_line");
        line.HasKey(x => x.Id);
        line.Property(x => x.Description).IsRequired().HasMaxLength(300);
        line.Property(x => x.Quantity).IsRequired();
        line.Property(x => x.Amount).IsRequired();
    }

    public static void Configure(this EntityTypeBuilder<Payment> payment)
    {
        // UC-24: a manual Pix payment is taken at no payment account, and leaves Pending only by a member's answer
        // (FR-CK-20).
        payment.ToTable("payment", table =>
        {
            table.HasCheckConstraint("ck_payment_manual_pix_account",
                "method <> 'ManualPix' OR payment_account_id IS NULL");
            table.HasCheckConstraint("ck_payment_manual_pix_member",
                "method <> 'ManualPix' OR state = 'Pending' OR confirmed_by IS NOT NULL");
        });
        payment.HasKey(x => x.Id);
        payment.Property(x => x.PublicId).IsRequired();
        payment.HasIndex(x => x.PublicId).IsUnique();
        payment.Property(x => x.Method).IsRequired().HasConversion<string>().HasMaxLength(16);
        payment.Property(x => x.CompanyReference).HasMaxLength(255);
        payment.Property(x => x.IdempotencyKey).IsRequired();
        payment.HasIndex(x => x.IdempotencyKey).IsUnique();
        payment.Property(x => x.Amount).IsRequired();
        payment.Property(x => x.State).IsRequired().HasConversion<string>().HasMaxLength(16);
        payment.Property(x => x.FailureKind).HasConversion<string>().HasMaxLength(16);
        payment.Property(x => x.FailureReason).HasMaxLength(500);
        payment.Property(x => x.Attempt).IsRequired();
        payment.Property(x => x.CreatedAt).IsRequired();
        payment.HasOne(x => x.Bill).WithMany().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Restrict);
        payment.HasOne(x => x.PaymentAccount).WithMany().HasForeignKey(x => x.PaymentAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        payment.HasOne(x => x.PaymentMethod).WithMany().HasForeignKey(x => x.PaymentMethodId)
            .OnDelete(DeleteBehavior.Restrict);

        // FR-GW-13 and the company's notifications: one payment per company reference in an account.
        payment.HasIndex(x => x.BillId);

        // UC-27: two scheduler instances never charge one card twice in the same attempt at a bill. The customer's own
        // payments (UC-30, attempt 0) may try a card again.
        payment.HasIndex(x => new { x.BillId, x.Attempt, x.PaymentMethodId }).IsUnique()
            .HasFilter("payment_method_id IS NOT NULL AND attempt > 0");

        // UC-30: one payment of the customer's own awaits its outcome per bill, so two attempts at once never both charge.
        payment.HasIndex(x => x.BillId, "ix_payment_bill_id_pending_by_customer").IsUnique()
            .HasFilter("attempt = 0 AND state = 'Pending'").HasDatabaseName("ix_payment_bill_id_pending_by_customer");
        payment.HasIndex(x => new { x.PaymentAccountId, x.CompanyReference }).IsUnique()
            .HasFilter("company_reference IS NOT NULL");

        // UC-24: the manual Pix payments waiting for a member's answer, which the seller area lists; one per bill.
        payment.HasIndex(x => x.BillId, "ix_payment_bill_id_pending_manual_pix").IsUnique()
            .HasFilter("method = 'ManualPix' AND state = 'Pending'")
            .HasDatabaseName("ix_payment_bill_id_pending_manual_pix");
        payment.Ignore(x => x.IsManualPix);
        payment.Ignore(x => x.ReturnOutsideMoneta);
        payment.Ignore(x => x.Refundable);
        payment.Ignore(x => x.HasOpenDispute);
    }

    public static void Configure(this EntityTypeBuilder<Dispute> dispute)
    {
        dispute.ToTable("dispute");
        dispute.HasKey(x => x.Id);
        dispute.Property(x => x.PublicId).IsRequired();
        dispute.HasIndex(x => x.PublicId).IsUnique();
        dispute.Property(x => x.CompanyReference).IsRequired().HasMaxLength(255);
        dispute.Property(x => x.Amount).IsRequired();
        dispute.Property(x => x.Reason).HasMaxLength(255);
        dispute.Property(x => x.State).IsRequired().HasConversion<string>().HasMaxLength(16);
        dispute.Property(x => x.CompanyUrl).HasMaxLength(512);
        dispute.Property(x => x.OpenedAt).IsRequired();

        // At most one per payment (§4.12).
        dispute.HasOne(x => x.Payment).WithOne(x => x.Dispute).HasForeignKey<Dispute>(x => x.PaymentId)
            .OnDelete(DeleteBehavior.Restrict);
        dispute.HasIndex(x => x.PaymentId).IsUnique();
    }

    public static void Configure(this EntityTypeBuilder<Receipt> receipt)
    {
        receipt.ToTable("receipt");
        receipt.HasKey(x => x.Id);
        receipt.Property(x => x.PublicId).IsRequired();
        receipt.HasIndex(x => x.PublicId).IsUnique();
        receipt.Property(x => x.Number).IsRequired();
        receipt.Property(x => x.Content).IsRequired().HasColumnType("jsonb");
        receipt.Property(x => x.IssuedAt).IsRequired();

        // One receipt per paid bill, and numbers unique within the seller (FR-IV-03): two issuers at once never both
        // save one.
        receipt.HasOne(x => x.Bill).WithOne(x => x.Receipt).HasForeignKey<Receipt>(x => x.BillId)
            .OnDelete(DeleteBehavior.Restrict);
        receipt.HasIndex(x => x.BillId).IsUnique();
        receipt.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
        receipt.HasIndex(x => new { x.SellerId, x.Number }).IsUnique();
    }

    public static void Configure(this EntityTypeBuilder<Refund> refund)
    {
        refund.ToTable("refund");
        refund.HasKey(x => x.Id);
        refund.Property(x => x.PublicId).IsRequired();
        refund.HasIndex(x => x.PublicId).IsUnique();
        refund.Property(x => x.Amount).IsRequired();
        refund.Property(x => x.Kind).IsRequired().HasConversion<string>().HasMaxLength(32);
        refund.Property(x => x.State).IsRequired().HasConversion<string>().HasMaxLength(16);
        refund.Property(x => x.RequestedBy).IsRequired().HasMaxLength(64);
        refund.Property(x => x.CompanyReference).HasMaxLength(255);
        refund.Property(x => x.IdempotencyKey).IsRequired();
        refund.HasIndex(x => x.IdempotencyKey).IsUnique();
        refund.Property(x => x.CreatedAt).IsRequired();
        refund.HasOne(x => x.Payment).WithMany(x => x.Refunds).HasForeignKey(x => x.PaymentId)
            .OnDelete(DeleteBehavior.Restrict);
        refund.HasIndex(x => x.PaymentId);

        // The company's notifications find a refund by its id; a call still unanswered has none yet (FR-RF-08).
        refund.HasIndex(x => x.CompanyReference).HasFilter("company_reference IS NOT NULL");
        refund.Property(x => x.AskedAt).IsRequired();

        // One refund of a payment awaits its company at a time, so two never return more than the payment took.
        refund.HasIndex(x => x.PaymentId, "ix_refund_payment_id_pending").IsUnique().HasFilter("state = 'Pending'")
            .HasDatabaseName("ix_refund_payment_id_pending");
    }
}
