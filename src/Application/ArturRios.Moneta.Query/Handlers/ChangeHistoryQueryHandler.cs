using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.History;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>
///     UC-44 (FR-RP-05): the seller's change history for every member, newest first, at most <see cref="Limit" />
///     entries. Entries past the retention period were deleted (UC-42) and so are not listed (AF-03).
/// </summary>
public class ChangeHistoryQueryHandler(
    SellerAccess access,
    IAsyncReadOnlyRepository<ChangeEntry, long> entries,
    IAsyncReadOnlyRepository<Member, long> members)
    : IQueryHandlerAsync<ChangeHistoryQuery, ChangeHistoryQueryOutput>
{
    public const int Limit = 200;

    public async Task<DataOutput<ChangeHistoryQueryOutput?>> HandleAsync(ChangeHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ChangeHistoryQueryOutput?>.New;
        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        ChangeRecordKind? kind = null;

        if (query.Kind is { } name)
        {
            // AF-02: a name only; Enum.TryParse would also take a number.
            var known = Enum.GetNames<ChangeRecordKind>()
                .FirstOrDefault(x => string.Equals(x, name.Trim(), StringComparison.OrdinalIgnoreCase));

            if (known is null)
            {
                return output.WithError(ChangeHistoryMessages.KindUnknown);
            }

            kind = Enum.Parse<ChangeRecordKind>(known);
        }

        if (query is { From: { } first, To: { } last } && last < first)
        {
            return output.WithError(ChangeHistoryMessages.PeriodInvalid);
        }

        var sellerId = query.SellerId;
        var matching = entries.Query().AsNoTracking().Where(x => x.Seller.PublicId == sellerId);

        if (kind is { } recordKind)
        {
            matching = matching.Where(x => x.RecordKind == recordKind);
        }

        if (query.Member is { } member)
        {
            matching = matching.Where(x => x.Actor == member);
        }

        if (query.From is { } from)
        {
            var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            matching = matching.Where(x => x.At >= start);
        }

        if (query.To is { } to)
        {
            var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            matching = matching.Where(x => x.At < end);
        }

        var found = await matching.OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(Limit + 1)
            .ToListAsync(cancellationToken);
        var people = await members.Query().AsNoTracking().Where(x => x.Seller.PublicId == sellerId)
            .Select(x => new { x.HeimdallIdentityId, x.Name, x.Email })
            .ToDictionaryAsync(x => x.HeimdallIdentityId, cancellationToken);

        return output.WithData(new ChangeHistoryQueryOutput
        {
            Entries =
                [
                    ..found.Take(Limit).Select(x =>
                    {
                        var person = people.GetValueOrDefault(x.Actor);

                        return new ChangeHistoryEntry(x.At, x.Actor, person?.Name, person?.Email, x.RecordKind,
                            x.RecordId, x.Before, x.After);
                    })
                ],
            More = found.Count > Limit
        })
            .WithMessage(ChangeHistoryMessages.Retrieved);
    }
}
