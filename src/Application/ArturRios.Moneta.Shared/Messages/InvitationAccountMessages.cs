namespace ArturRios.Moneta.Shared.Messages;

/// <summary>
///     Creating an account from an invitation (FR-AU-14; UC-02 AF-09 to AF-12). A success answers as a sign-in does,
///     with <see cref="AuthMessages" />; Heimdall's own field errors (the name, the password rules) pass through as
///     they are, as 400.
/// </summary>
public static class InvitationAccountMessages
{
    public const string AlreadyHasAccount = "This address already has an account. Sign in instead.";
    public const string CodeNotAccepted = "This invitation can no longer create an account. Ask for a new one.";
    public const string AddressNotAccepted = "This invitation's address cannot have an account. Ask for a new invitation.";

    /// <summary>
    ///     Heimdall unreachable, limiting Moneta, refusing Moneta's application, or refusing the registration for
    ///     another reason (UC-02 AF-12): a 503 that says nothing of the address.
    /// </summary>
    public const string Unavailable = "Account creation is unavailable right now. Try again later.";

    /// <summary>The invitation's own budget of attempts is spent (IR-10): a 429 with <c>Retry-After</c>.</summary>
    public const string TooManyAttempts = "Too many attempts with this invitation. Try again later.";
}
