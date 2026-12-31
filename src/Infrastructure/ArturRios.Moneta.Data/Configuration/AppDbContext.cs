using ArturRios.Data.Relational.Core.Configuration;
using ArturRios.Moneta.Data.EntityMaps;
using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Data.Configuration;

/// <summary>
///     Moneta's database (System Requirements Document §4): PostgreSQL, with snake_case names (Technology Stack
///     Document §5). Each use case adds the entities it needs and their migration.
/// </summary>
/// <remarks>
///     Sensitive data logging and detailed errors are never turned on: the rows will hold what IR-27 forbids logging,
///     and a parameter value in a log line is a logged value.
/// </remarks>
public class AppDbContext(DbContextOptions options) : BaseDbContext(options)
{
    public DbSet<SellerInvitation> SellerInvitations => Set<SellerInvitation>();

    public DbSet<OutgoingEmail> OutgoingEmails => Set<OutgoingEmail>();

    public DbSet<Seller> Sellers => Set<Seller>();

    public DbSet<Member> Members => Set<Member>();

    public DbSet<MemberInvitation> MemberInvitations => Set<MemberInvitation>();

    public DbSet<ChangeEntry> ChangeEntries => Set<ChangeEntry>();

    public DbSet<FormerMember> FormerMembers => Set<FormerMember>();

    public DbSet<PaymentAccount> PaymentAccounts => Set<PaymentAccount>();

    public DbSet<PaymentOrderEntry> PaymentOrderEntries => Set<PaymentOrderEntry>();

    public DbSet<ManualPix> ManualPixes => Set<ManualPix>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<Price> Prices => Set<Price>();

    public DbSet<Coupon> Coupons => Set<Coupon>();

    public DbSet<Integration> Integrations => Set<Integration>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    public DbSet<WebhookEndpoint> WebhookEndpoints => Set<WebhookEndpoint>();

    public DbSet<Event> Events => Set<Event>();

    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();

    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<Checkout> Checkouts => Set<Checkout>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    public DbSet<PaymentMethod> PaymentMethods => Set<PaymentMethod>();

    public DbSet<MethodSetup> MethodSetups => Set<MethodSetup>();

    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    public DbSet<Bill> Bills => Set<Bill>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<Refund> Refunds => Set<Refund>();

    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<Dispute> Disputes => Set<Dispute>();

    public DbSet<CompanyNotification> CompanyNotifications => Set<CompanyNotification>();

    public DbSet<SessionLink> SessionLinks => Set<SessionLink>();

    public DbSet<CustomerSession> CustomerSessions => Set<CustomerSession>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<SellerInvitation>().Configure();
        modelBuilder.Entity<OutgoingEmail>().Configure();
        modelBuilder.Entity<Seller>().Configure();
        modelBuilder.Entity<Member>().Configure();
        modelBuilder.Entity<MemberInvitation>().Configure();
        modelBuilder.Entity<ChangeEntry>().Configure();
        modelBuilder.Entity<FormerMember>().Configure();
        modelBuilder.Entity<PaymentAccount>().Configure();
        modelBuilder.Entity<PaymentOrderEntry>().Configure();
        modelBuilder.Entity<ManualPix>().Configure();
        modelBuilder.Entity<Product>().Configure();
        modelBuilder.Entity<Price>().Configure();
        modelBuilder.Entity<Coupon>().Configure();
        modelBuilder.Entity<Integration>().Configure();
        modelBuilder.Entity<ApiKey>().Configure();
        modelBuilder.Entity<WebhookEndpoint>().Configure();
        modelBuilder.Entity<Event>().Configure();
        modelBuilder.Entity<WebhookDelivery>().Configure();
        modelBuilder.Entity<Customer>().Configure();
        modelBuilder.Entity<Checkout>().Configure();
        modelBuilder.Entity<IdempotencyRecord>().Configure();
        modelBuilder.Entity<PaymentMethod>().Configure();
        modelBuilder.Entity<Subscription>().Configure();
        modelBuilder.Entity<Bill>().Configure();
        modelBuilder.Entity<BillLine>().Configure();
        modelBuilder.Entity<Payment>().Configure();
        modelBuilder.Entity<Refund>().Configure();
        modelBuilder.Entity<Receipt>().Configure();
        modelBuilder.Entity<Dispute>().Configure();
        modelBuilder.Entity<MethodSetup>().Configure();
        modelBuilder.Entity<CompanyNotification>().Configure();
        modelBuilder.Entity<SessionLink>().Configure();
        modelBuilder.Entity<CustomerSession>().Configure();
    }
}
