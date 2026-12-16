namespace ArturRios.Moneta.WebApi.Security;

/// <summary>The API's surfaces (IR-03), each authenticated its own way.</summary>
public enum ApiSurface
{
    /// <summary>Neither: the health check and the like, anonymous by their own attribute.</summary>
    None,

    /// <summary><c>/api/v1/</c>: the App API, for sellers' apps, with an API key.</summary>
    AppApi,

    /// <summary><c>/api/</c>: the UI API, for <c>moneta-ui</c>, with Heimdall's tokens or a customer session's.</summary>
    UiApi,

    /// <summary><c>/webhooks/</c>: the payment companies' notifications, anonymous and verified by each handler.</summary>
    Webhooks
}

public static class ApiSurfaces
{
    public static readonly PathString AppApiPrefix = "/api/v1";
    public static readonly PathString UiApiPrefix = "/api";
    public static readonly PathString WebhooksPrefix = "/webhooks";

    /// <summary>The surface <paramref name="path" /> is on, by its first segments, ignoring case.</summary>
    public static ApiSurface Of(PathString path) =>
        path.StartsWithSegments(AppApiPrefix, StringComparison.OrdinalIgnoreCase) ? ApiSurface.AppApi
        : path.StartsWithSegments(UiApiPrefix, StringComparison.OrdinalIgnoreCase) ? ApiSurface.UiApi
        : path.StartsWithSegments(WebhooksPrefix, StringComparison.OrdinalIgnoreCase) ? ApiSurface.Webhooks
        : ApiSurface.None;
}
