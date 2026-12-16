using ArturRios.Mediator.Query;
using ArturRios.Moneta.Shared.Payments;

namespace ArturRios.Moneta.Query.Output;

/// <summary>A seller's active payment accounts, oldest first, without secrets (FR-PA-05).</summary>
public class PaymentAccountsQueryOutput : QueryOutput
{
    public IReadOnlyList<PaymentAccountView> Accounts { get; init; } = [];
}

/// <summary>The companies Moneta can connect accounts at.</summary>
public class PaymentCompaniesQueryOutput : QueryOutput
{
    public IReadOnlyList<PaymentCompanyQueryOutput> Companies { get; init; } = [];
}

/// <summary>A company, and the credential fields an Owner gives to connect an account there, in its order.</summary>
public class PaymentCompanyQueryOutput
{
    public string Company { get; init; } = string.Empty;
    public IReadOnlyList<PaymentCredentialFieldQueryOutput> Fields { get; init; } = [];
}

/// <summary>A secret field is stored encrypted and only ever shown by its last four characters (FR-PA-05).</summary>
public class PaymentCredentialFieldQueryOutput
{
    public string Name { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public bool Secret { get; init; }
}

/// <summary>Every payment order the release keeps, each account first to last (FR-PA-09).</summary>
public class PaymentOrdersQueryOutput : QueryOutput
{
    public IReadOnlyList<PaymentOrderView> Orders { get; init; } = [];
}

/// <summary>A seller's products, archived ones included, oldest first.</summary>
public class ProductsQueryOutput : QueryOutput
{
    public IReadOnlyList<ArturRios.Moneta.Shared.Catalogue.ProductView> Products { get; init; } = [];
}

/// <summary>A seller's coupons, archived ones included, oldest first.</summary>
public class CouponsQueryOutput : QueryOutput
{
    public IReadOnlyList<ArturRios.Moneta.Shared.Catalogue.CouponView> Coupons { get; init; } = [];
}

/// <summary>A seller's integrations not deleted, oldest first, each with its active keys (FR-IN-06).</summary>
public class IntegrationsQueryOutput : QueryOutput
{
    public IReadOnlyList<ArturRios.Moneta.Shared.Apps.IntegrationView> Integrations { get; init; } = [];
}

public class DeliveriesQueryOutput : QueryOutput
{
    public IReadOnlyList<ArturRios.Moneta.Shared.Apps.WebhookDeliveryView> Deliveries { get; init; } = [];
}
