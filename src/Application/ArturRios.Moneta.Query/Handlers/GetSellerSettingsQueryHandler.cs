using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>UC-07 step 1: any member reads the seller's settings; a Viewer sees them read-only (AF-01).</summary>
public class GetSellerSettingsQueryHandler(SellerAccess access)
    : IQueryHandlerAsync<GetSellerSettingsQuery, SellerSettingsQueryOutput>
{
    public async Task<DataOutput<SellerSettingsQueryOutput?>> HandleAsync(GetSellerSettingsQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<SellerSettingsQueryOutput?>.New;

        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        return allowed.Allowed
            ? output.WithData(SellerSettingsQueryOutput.From(allowed.Member!.Seller))
                .WithMessage(SellerSettingsMessages.Retrieved)
            : output.WithErrors(allowed.Errors);
    }
}
