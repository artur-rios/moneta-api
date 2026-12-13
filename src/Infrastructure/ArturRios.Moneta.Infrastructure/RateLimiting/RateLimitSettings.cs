using ArturRios.Moneta.Infrastructure.Configuration;

namespace ArturRios.Moneta.Infrastructure.RateLimiting;

/// <summary>A budget of requests per fixed window.</summary>
public sealed record RateLimitBudget(int PermitLimit, TimeSpan Window);

/// <summary>
///     The rate limits of the anonymous endpoints (IR-10): the checkout, the customer sign-in link request and the
///     invitation check. From the <c>MONETA_RATE_LIMIT_*</c> settings, each optional with the default below.
/// </summary>
/// <remarks>
///     <list type="bullet">
///         <item>
///             <c>MONETA_RATE_LIMIT_ADDRESS_PERMIT_LIMIT</c> (20) per <c>MONETA_RATE_LIMIT_ADDRESS_WINDOW_SECONDS</c> (60):
///             requests from one address (an IPv4 address, or an IPv6 /56) to the anonymous endpoints.
///         </item>
///         <item>
///             <c>MONETA_RATE_LIMIT_TARGET_PERMIT_LIMIT</c> (5) per <c>MONETA_RATE_LIMIT_TARGET_WINDOW_SECONDS</c> (300):
///             requests naming one target (a checkout, an e-mail address, an invitation code), from any address.
///         </item>
///     </list>
/// </remarks>
public sealed class RateLimitSettings
{
    public const string Prefix = "MONETA_RATE_LIMIT_";

    public RateLimitBudget Address { get; init; } = new(20, TimeSpan.FromSeconds(60));

    public RateLimitBudget Target { get; init; } = new(5, TimeSpan.FromSeconds(300));

    public static RateLimitSettings Read(SettingsReader settings)
    {
        var defaults = new RateLimitSettings();

        return new RateLimitSettings
        {
            Address = ReadBudget(settings, "ADDRESS", defaults.Address),
            Target = ReadBudget(settings, "TARGET", defaults.Target)
        };
    }

    private static RateLimitBudget ReadBudget(SettingsReader settings, string name, RateLimitBudget fallback) => new(
        (int)settings.Number($"{Prefix}{name}_PERMIT_LIMIT", fallback.PermitLimit, 1, 100_000),
        TimeSpan.FromSeconds(settings.Number($"{Prefix}{name}_WINDOW_SECONDS", (long)fallback.Window.TotalSeconds, 1,
            86_400)));
}
