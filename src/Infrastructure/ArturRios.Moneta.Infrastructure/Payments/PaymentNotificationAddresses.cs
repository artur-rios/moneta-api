using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Shared.Payments;

namespace ArturRios.Moneta.Infrastructure.Payments;

/// <summary><see cref="IPaymentNotificationAddresses" /> under <c>MONETA_API_PUBLIC_URL</c>.</summary>
public sealed class PaymentNotificationAddresses(PublicAddressSettings settings) : IPaymentNotificationAddresses
{
    public Uri For(PaymentAccount account) =>
        new(HeimdallSettings.WithTrailingSlash(settings.ApiPublicUrl),
            $"webhooks/{Uri.EscapeDataString(account.Company)}/{account.PublicId}");
}
