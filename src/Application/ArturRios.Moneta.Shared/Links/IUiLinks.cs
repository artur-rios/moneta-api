namespace ArturRios.Moneta.Shared.Links;

/// <summary>The UI's addresses that Moneta's emails link to, under <c>MONETA_UI_BASE_URL</c>.</summary>
public interface IUiLinks
{
    /// <summary>The page that reads and accepts a seller or member invitation (UC-02, UC-05).</summary>
    Uri Invitation(string token);
}
