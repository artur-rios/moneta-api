namespace ArturRios.Moneta.Shared.Links;

/// <summary>The UI's addresses that Moneta's emails and answers link to, under <c>MONETA_UI_BASE_URL</c>.</summary>
public interface IUiLinks
{
    /// <summary>The page that reads and accepts a seller or member invitation (UC-02, UC-05).</summary>
    Uri Invitation(string token);

    /// <summary>A checkout's page, where the customer pays (FR-CK-05, FR-AU-13).</summary>
    Uri Checkout(Guid checkoutId);

    /// <summary>A bill's pay link, which opens that bill alone (FR-SB-17, §5.8).</summary>
    Uri Bill(Guid billId);

    /// <summary>
    ///     A session link's page, which opens the customer area with the link's token (FR-CA-01, FR-CA-03). It names the
    ///     seller too, so a link no longer usable can offer to email another (UC-38 AF-02).
    /// </summary>
    Uri CustomerAreaLink(string token, Guid sellerId);
}
