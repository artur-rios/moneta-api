using ArturRios.Moneta.Shared.Links;

namespace ArturRios.Moneta.Infrastructure.Configuration;

/// <summary><see cref="IUiLinks" /> under <c>MONETA_UI_BASE_URL</c>.</summary>
public sealed class UiLinks(PublicAddressSettings settings) : IUiLinks
{
    public Uri Invitation(string token) =>
        new(HeimdallSettings.WithTrailingSlash(settings.UiBaseUrl), $"invitations/{Uri.EscapeDataString(token)}");

    public Uri Checkout(Guid checkoutId) =>
        new(HeimdallSettings.WithTrailingSlash(settings.UiBaseUrl), $"checkout/{checkoutId}");

    public Uri Bill(Guid billId) =>
        new(HeimdallSettings.WithTrailingSlash(settings.UiBaseUrl), $"bills/{billId}");

    public Uri CustomerAreaLink(string token, Guid sellerId) =>
        new(HeimdallSettings.WithTrailingSlash(settings.UiBaseUrl),
            $"customer-area/link/{Uri.EscapeDataString(token)}?seller={sellerId}");
}
