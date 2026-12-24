namespace ArturRios.Moneta.Domain.Enums;

/// <summary>What came of a code the checkout page sent back for its email (FR-CK-37).</summary>
public enum EmailCodeChecks
{
    /// <summary>The code was right: the email is confirmed.</summary>
    Confirmed,

    /// <summary>The code was wrong, and the code sent still has tries left, or has just used its last.</summary>
    Wrong,

    /// <summary>No code is waiting: none was sent, it expired, or its tries are used up.</summary>
    Spent
}
