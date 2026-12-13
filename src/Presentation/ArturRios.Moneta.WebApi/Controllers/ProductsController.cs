using ArturRios.Mediator.Command;
using ArturRios.Mediator.Query;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.Security;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using ArturRios.Util.WebApi.Security.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>
///     A seller's products (UC-16): read by any member; created, renamed and archived by its Owners and Admins. A
///     product's kind, plan or one-off, never changes.
/// </summary>
[Route("api/sellers/{sellerId:guid}/products")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class ProductsController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    private Guid Caller => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>Every product of the seller, archived ones included, oldest first.</summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<ProductsQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<ProductsQueryOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<ProductsQueryOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<ProductsQueryOutput?>>> List(Guid sellerId) =>
        (await queryMediator.ExecuteQueryAsync<ListProductsQuery, ProductsQueryOutput>(
            new ListProductsQuery { SellerId = sellerId, IdentityId = Caller }, HttpContext.RequestAborted))
        .ToActionResult(statusMap: ProductMessageMap.StatusCodes);

    /// <summary>
    ///     Creates a product: a name of at most 200 characters, an optional description, and its kind, <c>Plan</c> or
    ///     <c>OneOff</c>. Owners and Admins of an active seller; 400 naming each invalid field.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<DataOutput<ProductCommandOutput>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<ProductCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<ProductCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<ProductCommandOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<ProductCommandOutput?>>> Create(Guid sellerId,
        [FromBody] CreateProductCommand command)
    {
        command.SellerId = sellerId;
        command.ActingIdentityId = Caller;

        return (await commandMediator.ExecuteCommandAsync<CreateProductCommand, ProductCommandOutput>(command))
            .ToActionResult(statusMap: ProductMessageMap.StatusCodes);
    }

    /// <summary>
    ///     Changes the product's name and description; a <c>kind</c> other than its own is refused with 400.
    /// </summary>
    [HttpPut("{productId:guid}")]
    [ProducesResponseType<DataOutput<ProductCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<ProductCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<ProductCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<ProductCommandOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<ProductCommandOutput?>>> Update(Guid sellerId, Guid productId,
        [FromBody] UpdateProductCommand command)
    {
        command.SellerId = sellerId;
        command.ProductId = productId;
        command.ActingIdentityId = Caller;

        return (await commandMediator.ExecuteCommandAsync<UpdateProductCommand, ProductCommandOutput>(command))
            .ToActionResult(statusMap: ProductMessageMap.StatusCodes);
    }

    /// <summary>
    ///     Archives the product: it is left out of new checkouts, and its subscriptions continue. Archiving it again
    ///     changes nothing.
    /// </summary>
    [HttpPost("{productId:guid}/archive")]
    [ProducesResponseType<DataOutput<ProductCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<ProductCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<ProductCommandOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<ProductCommandOutput?>>> Archive(Guid sellerId, Guid productId) =>
        (await commandMediator.ExecuteCommandAsync<ArchiveProductCommand, ProductCommandOutput>(
            new ArchiveProductCommand
            {
                SellerId = sellerId,
                ProductId = productId,
                ActingIdentityId = Caller
            })).ToActionResult(statusMap: ProductMessageMap.StatusCodes);
}
