using System.Text.Json.Serialization;
using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Output;

/// <summary>What an invitation link invites to.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InvitationKind>))]
public enum InvitationKind
{
    /// <summary>To create a seller and become its first Owner (UC-02).</summary>
    Seller
}

/// <summary>An open invitation, as its link shows it before it is accepted (UC-02 step 1).</summary>
public class InvitationQueryOutput : QueryOutput
{
    public InvitationKind Kind { get; init; }

    /// <summary>The address it was sent to, which the person must sign in with (FR-PL-08).</summary>
    public string Email { get; init; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; init; }
}
