using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Command.Emails;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Email;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-36 steps 1 and 2: every paid bill gets a receipt, numbered in sequence within its seller (FR-IV-03), emailed
///     to the customer and kept in the customer area (FR-IV-04, FR-EM-05). An email Hermes does not take is retried by
///     the sending job, the receipt already kept (AF-05, FR-EM-10). The invoice steps come with NFS-e in a later
///     release.
/// </summary>
public sealed class Receipts(
    IAsyncRepository<Bill, long> bills,
    IAsyncRepository<Payment, long> payments,
    IAsyncRepository<Receipt, long> receipts,
    IAsyncRepository<Seller, long> sellers,
    IAsyncRepository<OutgoingEmail, long> emails,
    IEmailOutbox outbox,
    ITransactions transactions,
    TimeProvider clock)
{
    /// <summary>Up to <paramref name="batchSize" /> paid bills without a receipt, the earliest paid first.</summary>
    public async Task<IReadOnlyList<Bill>> DueAsync(int batchSize, CancellationToken cancellationToken) =>
        await bills.Query()
            .Include(x => x.Seller)
            .Include(x => x.Customer)
            .Include(x => x.Lines)
            .Where(x => x.State == BillState.Paid && x.Receipt == null)
            .OrderBy(x => x.PaidAt).ThenBy(x => x.Id)
            .Take(batchSize).ToListAsync(cancellationToken);

    /// <summary>Issues the bill's receipt and emails it.</summary>
    /// <returns>Whether it was saved; one that was not waits for the next run.</returns>
    public async Task<bool> IssueAsync(Bill bill, CancellationToken cancellationToken)
    {
        var billId = bill.Id;
        var payment = await payments.Query()
            .Include(x => x.PaymentMethod)
            .Where(x => x.Bill.Id == billId && x.State == PaymentState.Succeeded)
            .OrderBy(x => x.SettledAt).ThenBy(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var receipt = Receipt.Issue(bill, payment, clock.GetUtcNow());
        var email = bill.Customer.Email is null ? null : outbox.Queue(ReceiptEmails.Issued(receipt));

        // The seller's next number and the receipt are saved together: a receipt saved meanwhile under the same
        // number refuses this one (its unique index), and the bill waits for the next run.
        var saved = await transactions.RunAsync(async () =>
            (await receipts.CreateAsync(receipt, CancellationToken.None)).Success &&
            (await sellers.UpdateAsync(bill.Seller, CancellationToken.None)).Success &&
            (email is null || (await emails.CreateAsync(email, CancellationToken.None)).Success),
            CancellationToken.None);

        if (!saved)
        {
            bill.Receipt = null;
            bill.Seller.NextReceiptNumber = receipt.Number;

            return false;
        }

        if (email is not null)
        {
            await outbox.TrySendAsync(email, CancellationToken.None);
        }

        return true;
    }
}
