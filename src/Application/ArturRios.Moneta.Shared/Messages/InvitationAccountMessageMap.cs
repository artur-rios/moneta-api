using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

/// <summary>
///     <c>POST /api/invitations/{token}/account</c>: the invitation's messages, the sign-in's, and its own. Heimdall's
///     field errors are in none of them, and take the 400 default.
/// </summary>
public static class InvitationAccountMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = Build();

    private static Dictionary<string, int> Build()
    {
        var map = new Dictionary<string, int>(InvitationMessageMap.StatusCodes);

        foreach (var (message, status) in AuthMessageMap.StatusCodes)
        {
            map.TryAdd(message, status);
        }

        map[InvitationAccountMessages.AlreadyHasAccount] = HttpStatusCodes.Conflict;
        map[InvitationAccountMessages.CodeNotAccepted] = HttpStatusCodes.Conflict;
        map[InvitationAccountMessages.AddressNotAccepted] = HttpStatusCodes.BadRequest;
        map[InvitationAccountMessages.TooManyAttempts] = HttpStatusCodes.TooManyRequests;
        map[InvitationAccountMessages.Unavailable] = HttpStatusCodes.ServiceUnavailable;

        return map;
    }
}
