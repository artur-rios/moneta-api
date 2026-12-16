using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>Heimdall's answer to the registration invitation sent with a seller or member invitation (FR-PL-02).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<HeimdallInvitationResult>))]
public enum HeimdallInvitationResult
{
    /// <summary>Heimdall sent the address a registration invitation to Moneta's scope.</summary>
    Sent,

    /// <summary>The address already has an account in Moneta's scope: the invitee signs in instead.</summary>
    AlreadyRegistered
}
