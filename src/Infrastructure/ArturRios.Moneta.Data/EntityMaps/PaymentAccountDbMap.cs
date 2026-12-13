using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class PaymentAccountDbMap
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.General);

    public static void Configure(this EntityTypeBuilder<PaymentAccount> account)
    {
        account.ToTable("payment_account");
        account.HasKey(x => x.Id);
        account.Property(x => x.PublicId).IsRequired();
        account.HasIndex(x => x.PublicId).IsUnique();
        account.Property(x => x.Company).IsRequired().HasMaxLength(32);
        // One active account per company and seller (FR-PA-02); a removed one may be connected again (UC-10).
        account.HasIndex(x => new { x.SellerId, x.Company }).IsUnique()
            .HasFilter($"state = '{nameof(PaymentAccountState.Active)}'");
        account.Property(x => x.Credentials).IsRequired();
        account.Property(x => x.KeyVersion).IsRequired();
        account.Property(x => x.CredentialHints).IsRequired().HasColumnType("jsonb")
            .HasConversion(
                hints => JsonSerializer.Serialize(hints, s_json),
                json => JsonSerializer.Deserialize<Dictionary<string, string>>(json, s_json) ?? new Dictionary<string, string>(),
                new ValueComparer<Dictionary<string, string>>(
                    (left, right) => left!.Count == right!.Count && !left.Except(right).Any(),
                    hints => hints.Aggregate(0, (hash, pair) => HashCode.Combine(hash, pair.Key, pair.Value)),
                    hints => new Dictionary<string, string>(hints)));
        account.PrimitiveCollection(x => x.Methods).IsRequired().ElementType().HasConversion<string>();
        account.PrimitiveCollection(x => x.Currencies).IsRequired();
        account.Property(x => x.State).IsRequired().HasConversion<string>().HasMaxLength(16);
        account.Property(x => x.ConnectedAt).IsRequired();
        account.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal static class PaymentOrderEntryDbMap
{
    public static void Configure(this EntityTypeBuilder<PaymentOrderEntry> entry)
    {
        entry.ToTable("payment_order_entry", table =>
        {
            table.HasCheckConstraint("ck_payment_order_entry_position", "position >= 1");
            table.HasCheckConstraint("ck_payment_order_entry_currency",
                "currency IN ('BRL', 'USD') AND (method <> 'Pix' OR currency = 'BRL')");
        });
        entry.HasKey(x => x.Id);
        entry.Property(x => x.Method).IsRequired().HasConversion<string>().HasMaxLength(16);
        entry.Property(x => x.Currency).IsRequired().HasMaxLength(3).IsFixedLength();
        // §4.5: one place per account in an order, and one account per place.
        entry.HasIndex(x => new { x.PaymentAccountId, x.Method, x.Currency }).IsUnique();
        entry.HasIndex(x => new { x.SellerId, x.Method, x.Currency, x.Position }).IsUnique();
        entry.HasOne(x => x.PaymentAccount).WithMany().HasForeignKey(x => x.PaymentAccountId)
            .OnDelete(DeleteBehavior.Cascade);
        entry.HasOne<Seller>().WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
    }
}
