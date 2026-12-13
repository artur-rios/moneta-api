using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>Where a queued email stands (FR-EM-01, NFR-16).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OutgoingEmailState>))]
public enum OutgoingEmailState
{
    /// <summary>Waiting for its next attempt.</summary>
    Pending,

    /// <summary>Hermes accepted it.</summary>
    Sent,

    /// <summary>Hermes refused it, or it was still unsent after <see cref="Entities.OutgoingEmail.GiveUpAfter" />.</summary>
    GivenUp
}
