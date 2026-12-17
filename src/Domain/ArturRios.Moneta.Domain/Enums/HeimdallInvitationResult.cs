using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>
///     Heimdall's answer to the registration invitation the API sent with a seller or member invitation until FR-PL-02
///     was withdrawn; every invitation since records <see cref="NotAsked" />, and the invitee creates their account on
///     the invitation's page (FR-AU-14).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<HeimdallInvitationResult>))]
public enum HeimdallInvitationResult
{
    /// <summary>Heimdall sent the address a registration invitation to Moneta's scope.</summary>
    Sent,

    /// <summary>The address already has an account in Moneta's scope: the invitee signs in instead.</summary>
    AlreadyRegistered,

    /// <summary>Heimdall was not asked: the invitee creates their account, if they have none, from the invitation.</summary>
    NotAsked
}
