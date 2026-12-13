using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>A seller or member invitation's state (System Requirements Document §4.3).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InvitationState>))]
public enum InvitationState
{
    /// <summary>Its link works until it expires.</summary>
    Open,

    /// <summary>Used: the seller was created, or the member joined.</summary>
    Accepted,

    /// <summary>Revoked by whoever may revoke it; its link stopped working at once.</summary>
    Revoked,

    /// <summary>Past its seven days while still open. Read from the expiry, never written.</summary>
    Expired
}
