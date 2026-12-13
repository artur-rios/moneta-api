namespace ArturRios.Moneta.Infrastructure.Configuration;

/// <summary>
///     Where Moneta is reached (Operations &amp; Infrastructure Document §3): the web app's address, for the links in
///     emails and checkouts, and the API's public address, for the inbound webhook addresses shown to sellers.
/// </summary>
public sealed record PublicAddressSettings(Uri UiBaseUrl, Uri ApiPublicUrl)
{
    public const string UiBaseUrlVariable = "MONETA_UI_BASE_URL";
    public const string ApiPublicUrlVariable = "MONETA_API_PUBLIC_URL";

    public static PublicAddressSettings Read(SettingsReader settings) =>
        new(settings.RequiredHttpUri(UiBaseUrlVariable), settings.RequiredHttpUri(ApiPublicUrlVariable));
}

/// <summary>
///     The scheduler (IR-09): whether it runs, and how often. Functional tests turn it off and run one pass by hand.
/// </summary>
public sealed record SchedulerSettings(bool Enabled, TimeSpan Interval)
{
    public const string EnabledVariable = "MONETA_SCHEDULER_ENABLED";
    public const string IntervalVariable = "MONETA_SCHEDULER_INTERVAL_SECONDS";

    public static SchedulerSettings Read(SettingsReader settings) =>
        new(settings.Flag(EnabledVariable, true), TimeSpan.FromSeconds(settings.Number(IntervalVariable, 60, 1, 3600)));
}

/// <summary>When Pix charges are created ahead of a renewal, and when yearly renewals are announced.</summary>
public sealed record BillingTimingSettings(int PixChargeDaysAhead, int YearlyRenewalReminderDays)
{
    public const string PixChargeDaysAheadVariable = "MONETA_PIX_CHARGE_DAYS_AHEAD";
    public const string YearlyRenewalReminderDaysVariable = "MONETA_YEARLY_RENEWAL_REMINDER_DAYS";

    public static BillingTimingSettings Read(SettingsReader settings) =>
        new((int)settings.Number(PixChargeDaysAheadVariable, 5, 1, 30),
            (int)settings.Number(YearlyRenewalReminderDaysVariable, 7, 1, 60));
}

/// <summary>Deliveries of Moneta's events to apps: how long one waits, and for how long a failed one is retried.</summary>
public sealed record WebhookDeliverySettings(TimeSpan Timeout, TimeSpan RetryWindow)
{
    public const string TimeoutVariable = "MONETA_WEBHOOK_TIMEOUT_SECONDS";
    public const string RetryHoursVariable = "MONETA_WEBHOOK_RETRY_HOURS";

    public static WebhookDeliverySettings Read(SettingsReader settings) =>
        new(TimeSpan.FromSeconds(settings.Number(TimeoutVariable, 10, 1, 60)),
            TimeSpan.FromHours(settings.Number(RetryHoursVariable, 72, 1, 168)));
}

/// <summary>How long an idempotency key is remembered: at least 24 hours.</summary>
public sealed record IdempotencySettings(TimeSpan Retention)
{
    public const string RetentionHoursVariable = "MONETA_IDEMPOTENCY_RETENTION_HOURS";

    public static IdempotencySettings Read(SettingsReader settings) =>
        new(TimeSpan.FromHours(settings.Number(RetentionHoursVariable, 24, 24, 720)));
}

/// <summary>The bounds of every typed client's calls (IR-06): how long a call may take, and how large an answer may be.</summary>
public sealed record OutboundHttpSettings(TimeSpan Timeout, long MaxResponseBytes)
{
    public const string TimeoutVariable = "MONETA_HTTP_TIMEOUT_SECONDS";
    public const string MaxResponseBytesVariable = "MONETA_HTTP_MAX_RESPONSE_BYTES";

    public static OutboundHttpSettings Read(SettingsReader settings) =>
        new(TimeSpan.FromSeconds(settings.Number(TimeoutVariable, 10, 1, 120)),
            settings.Number(MaxResponseBytesVariable, 1_048_576, 1024, 104_857_600));
}
