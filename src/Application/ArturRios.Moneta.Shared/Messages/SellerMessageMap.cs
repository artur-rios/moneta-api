using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

public static class SellerMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>
        {
            [SellerMessages.MembershipsRetrieved] = HttpStatusCodes.Ok
        });
}
