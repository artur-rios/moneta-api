using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class IntegrationDbMap
{
    public static void Configure(this EntityTypeBuilder<Integration> integration)
    {
        integration.ToTable("integration");
        integration.HasKey(x => x.Id);
        integration.Property(x => x.PublicId).IsRequired();
        integration.HasIndex(x => x.PublicId).IsUnique();
        integration.Property(x => x.Name).IsRequired().HasMaxLength(Integration.NameMaxLength);
        integration.Property(x => x.NormalizedName).IsRequired().HasMaxLength(Integration.NameMaxLength);
        // A deleted integration's name may be used again (UC-13 AF-02 counts the live ones).
        integration.HasIndex(x => new { x.SellerId, x.NormalizedName }).IsUnique().HasFilter("deleted_at IS NULL");
        integration.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
        integration.Ignore(x => x.ActiveKeys);
        integration.HasMany(x => x.ApiKeys).WithOne(x => x.Integration).HasForeignKey(x => x.IntegrationId)
            .OnDelete(DeleteBehavior.Restrict);
        // Removed with the integration's endpoint, or the integration (UC-14 step 5, FR-IN-08).
        integration.HasOne(x => x.Endpoint).WithOne(x => x.Integration)
            .HasForeignKey<WebhookEndpoint>(x => x.IntegrationId).OnDelete(DeleteBehavior.Cascade);
    }

    public static void Configure(this EntityTypeBuilder<WebhookEndpoint> endpoint)
    {
        endpoint.ToTable("webhook_endpoint");
        endpoint.HasKey(x => x.IntegrationId);
        endpoint.Property(x => x.IntegrationId).ValueGeneratedNever();
        endpoint.Property(x => x.Url).IsRequired().HasMaxLength(WebhookEndpoint.UrlMaxLength);
        endpoint.Property(x => x.Secret).IsRequired();
        endpoint.Property(x => x.KeyVersion).IsRequired();
        endpoint.Property(x => x.SecretSetAt).IsRequired();
    }

    public static void Configure(this EntityTypeBuilder<ApiKey> key)
    {
        key.ToTable("api_key");
        key.HasKey(x => x.Id);
        key.Property(x => x.PublicId).IsRequired();
        key.HasIndex(x => x.PublicId).IsUnique();
        key.Property(x => x.Prefix).IsRequired().HasMaxLength(ApiKey.PrefixLength);
        key.HasIndex(x => x.Prefix).IsUnique();
        key.Property(x => x.Hash).IsRequired();
        key.HasIndex(x => x.Hash).IsUnique();
        key.Property(x => x.CreatedAt).IsRequired();
    }
}
