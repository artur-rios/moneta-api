using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A business that bills through Moneta (System Requirements Document §4.2). It exists only through an accepted
///     seller invitation (BR-02), and has no plan, fee or charge of its own (FR-PL-09).
/// </summary>
public class Seller : Entity<long>
{
    public const int NameMaxLength = 100;

    public Guid PublicId { get; init; } = Guid.NewGuid();

    /// <summary>The name shown to customers and in emails.</summary>
    [MaxLength(NameMaxLength)]
    public string Name { get; set; } = string.Empty;

    /// <summary>ISO 3166-1 alpha-2, upper case (<see cref="Countries" />).</summary>
    [MaxLength(2)]
    public string Country { get; set; } = string.Empty;

    /// <summary>A CNPJ or CPF when the country is Brazil; required while invoices are on.</summary>
    public string? TaxNumber { get; set; }

    public SellerState State { get; set; } = SellerState.Active;

    /// <summary>How long a subscription stays Suspended, 1 to 90 days (FR-ST-04).</summary>
    public int SuspensionDays { get; set; } = 30;

    /// <summary>How long fiscal records are kept, at least 5 years (FR-ST-06).</summary>
    public int RetentionYears { get; set; } = 5;

    /// <summary>
    ///     UC-42 (FR-CU-09): records made before this instant are past retention. The period counts from the end of the
    ///     year a record was made, in UTC: with 5 years, what was made in 2021 is deleted from 1 January 2027.
    /// </summary>
    public DateTimeOffset RetentionCutoff(DateTimeOffset now) =>
        new(now.UtcDateTime.Year - RetentionYears, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Whether customers may type coupon codes (FR-ST-07).</summary>
    public bool CustomerCouponCodes { get; set; }

    /// <summary>Whether Tabularius is asked for NFS-e (FR-IV-01).</summary>
    public bool InvoicesOn { get; set; }

    /// <summary>The receipt sequence (FR-IV-03).</summary>
    public long NextReceiptNumber { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; init; }

    public List<Member> Members { get; init; } = [];

    /// <summary>The seller's change history; only the entries being added are loaded with it.</summary>
    public List<ChangeEntry> Changes { get; init; } = [];

    /// <summary>A new seller, active, with the name trimmed and the country in upper case (FR-PL-06, FR-PL-09).</summary>
    public static Seller Create(string name, string country, DateTimeOffset now) => new()
    {
        Name = name.Trim(),
        Country = country.Trim().ToUpperInvariant(),
        CreatedAt = now
    };

    /// <summary>
    ///     Suspends or reactivates the seller for the platform admin <paramref name="actor" /> (FR-PL-11), recording the
    ///     change in its history (FR-RP-06). False, with nothing changed or recorded, when it is already in that state.
    /// </summary>
    public bool ChangeState(SellerState state, Guid actor, DateTimeOffset now)
    {
        if (State == state)
        {
            return false;
        }

        Changes.Add(new ChangeEntry
        {
            Seller = this,
            Actor = actor,
            RecordKind = ChangeRecordKind.SellerState,
            RecordId = PublicId,
            Before = StateJson(State),
            After = StateJson(state),
            At = now
        });
        State = state;

        return true;
    }

    /// <summary>Gives <paramref name="member" /> another role, recorded with who and when (FR-MB-06, FR-RP-04); false when
    ///     they already have it. Whether the seller keeps an Owner is checked by the caller, under a lock (FR-MB-09).</summary>
    public bool ChangeRole(Member member, MemberRole role, Guid actor, DateTimeOffset now)
    {
        if (member.Role == role)
        {
            return false;
        }

        Changes.Add(MemberChange(member, actor, now, RoleJson(member.Role), RoleJson(role)));
        member.Role = role;

        return true;
    }

    /// <summary>Removes <paramref name="member" />, who was removed or left (FR-MB-07, FR-MB-08), recorded with who and
    ///     when.</summary>
    public void EndMembership(Member member, Guid actor, DateTimeOffset now)
    {
        Changes.Add(MemberChange(member, actor, now,
            JsonSerializer.Serialize(new { role = member.Role.ToString(), email = member.Email }), null));
        Members.Remove(member);
    }

    private ChangeEntry MemberChange(Member member, Guid actor, DateTimeOffset now, string? before, string? after) =>
        new()
        {
            Seller = this,
            Actor = actor,
            RecordKind = ChangeRecordKind.Member,
            RecordId = member.PublicId,
            Before = before,
            After = after,
            At = now
        };

    /// <summary>
    ///     Applies the settings an Owner or Admin saved (FR-ST-01 to FR-ST-07), validated by the caller, recorded with
    ///     who and when (FR-RP-04); false when nothing changed. A new suspension period applies to subscriptions suspended
    ///     from then on, which read it when they are suspended (FR-ST-05).
    /// </summary>
    public bool ChangeSettings(SellerSettings settings, Guid actor, DateTimeOffset now)
    {
        var after = settings with
        {
            Name = settings.Name.Trim(),
            Country = settings.Country.Trim().ToUpperInvariant(),
            TaxNumber = string.IsNullOrWhiteSpace(settings.TaxNumber)
                ? null
                : TaxNumbers.Normalize(settings.TaxNumber, settings.Country.Trim().ToUpperInvariant())
        };
        var before = Settings;

        if (after == before)
        {
            return false;
        }

        Changes.Add(new ChangeEntry
        {
            Seller = this,
            Actor = actor,
            RecordKind = ChangeRecordKind.Settings,
            RecordId = PublicId,
            Before = JsonSerializer.Serialize(before, s_settingsJson),
            After = JsonSerializer.Serialize(after, s_settingsJson),
            At = now
        });
        Name = after.Name;
        Country = after.Country;
        TaxNumber = after.TaxNumber;
        SuspensionDays = after.SuspensionDays;
        RetentionYears = after.RetentionYears;
        CustomerCouponCodes = after.CustomerCouponCodes;

        return true;
    }

    /// <summary>The settings an Owner or Admin changes (UC-07).</summary>
    public SellerSettings Settings =>
        new(Name, Country, TaxNumber, SuspensionDays, RetentionYears, CustomerCouponCodes);

    private static readonly JsonSerializerOptions s_settingsJson = new(JsonSerializerDefaults.Web);

    private static string RoleJson(MemberRole role) => JsonSerializer.Serialize(new { role = role.ToString() });

    private static string StateJson(SellerState state) => JsonSerializer.Serialize(new { state = state.ToString() });
}
