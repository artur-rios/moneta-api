using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>A member's role in a seller (BR-05, System Requirements Document §4.4 and §7).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MemberRole>))]
public enum MemberRole
{
    /// <summary>Manages everything, the team and the payment accounts included.</summary>
    Owner,

    /// <summary>Runs the catalogue, the customers and the refunds.</summary>
    Admin,

    /// <summary>Reads.</summary>
    Viewer
}
