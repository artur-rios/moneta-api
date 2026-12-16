using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Emails;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.RateLimiting;
using ArturRios.Output;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-37 steps 2 and 3 (FR-CA-01): an app asks for a session link for one of its seller's customers, and gets the
///     address that opens their customer area once, within 15 minutes (FR-AU-10). The token lives only in the address;
///     Moneta keeps its hash. Another seller's customer is answered as unknown (FR-AU-06).
/// </summary>
public class CreateSessionLinkCommandHandler(
    AppAccess access,
    IAsyncReadOnlyRepository<Customer, long> customers,
    IAsyncRepository<SessionLink, long> links,
    IValidator<CreateSessionLinkCommand> validator,
    IUiLinks uiLinks,
    CustomerSessionLimits limits,
    TimeProvider clock) : ICommandHandlerAsync<CreateSessionLinkCommand, SessionLinkCommandOutput>
{
    public async Task<DataOutput<SessionLinkCommandOutput?>> HandleAsync(CreateSessionLinkCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<SessionLinkCommandOutput?>.New;

        // AF-01, AF-04.
        var allowed = await access.CheckAsync(command.IntegrationId, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        // Step 3, AF-02.
        var sellerId = allowed.Integration!.Seller.PublicId;
        var customer = await customers.Query()
            .FirstOrDefaultAsync(x => x.PublicId == command.CustomerId && x.Seller.PublicId == sellerId &&
                                      x.DeletedAt == null, cancellationToken);

        if (customer is null)
        {
            return output.WithError(CustomerAreaMessages.CustomerNotFound);
        }

        var now = clock.GetUtcNow();
        var (link, token) = SessionLink.Create(customer, command.ReturnUrl, limits.LinkLifetime, now);
        var created = await links.CreateAsync(link, cancellationToken);

        if (!created.Success)
        {
            return output.WithErrors(created.Errors);
        }

        return output.WithData(new SessionLinkCommandOutput
        {
            Link = new AppSessionLinkView(uiLinks.CustomerAreaLink(token, sellerId), link.ExpiresAt)
        })
            .WithMessage(CustomerAreaMessages.LinkCreated);
    }
}

/// <summary>
///     UC-37 step 4 and UC-38 (FR-CA-03, FR-AU-10): the customer area opens a session from a link's token, once. A used,
///     expired or unknown link, or one whose customer was deleted, is refused, all alike (AF-03).
/// </summary>
public class OpenCustomerSessionCommandHandler(
    IAsyncReadOnlyRepository<SessionLink, long> links,
    ICustomerSessions sessions,
    TimeProvider clock) : ICommandHandlerAsync<OpenCustomerSessionCommand, CustomerSessionCommandOutput>
{
    public async Task<DataOutput<CustomerSessionCommandOutput?>> HandleAsync(OpenCustomerSessionCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CustomerSessionCommandOutput?>.New;

        if (!InvitationTokens.IsWellFormed(command.Token))
        {
            return output.WithError(CustomerAreaMessages.LinkRefused);
        }

        var hash = InvitationTokens.Hash(command.Token!);
        var now = clock.GetUtcNow();
        var link = await links.Query().Include(x => x.Customer).ThenInclude(x => x.Seller)
            .FirstOrDefaultAsync(x => x.TokenHash.SequenceEqual(hash), cancellationToken);

        if (link is null || !link.OpensAt(now) || link.Customer.DeletedAt is not null ||
            await sessions.OpenAsync(link, now, cancellationToken) is not { } token)
        {
            return output.WithError(CustomerAreaMessages.LinkRefused);
        }

        var customer = link.Customer;

        return output.WithData(new CustomerSessionCommandOutput
        {
            Session = new CustomerSessionView(token, customer.PublicId, customer.Name, customer.Email,
                customer.Seller.PublicId, customer.Seller.Name, link.ReturnUrl)
        })
            .WithMessage(CustomerAreaMessages.SessionOpened);
    }
}

/// <summary>
///     UC-38 steps 1 to 3 (FR-CA-02): a customer asks the seller's customer area for a sign-in link with their email. The
///     answer is the same whether or not the email is a customer's (AF-01), and comes as soon: a customer's link is
///     saved with its email, encrypted as every queued email is, and handed to Hermes in the background once the answer
///     is on its way, then retried should Hermes not take it (FR-EM-10). Each email has its own budget of requests, as
///     each address has (NFR-11).
/// </summary>
public class RequestSessionLinkCommandHandler(
    IAsyncReadOnlyRepository<Customer, long> customers,
    IAsyncRepository<SessionLink, long> links,
    IAsyncRepository<OutgoingEmail, long> emails,
    IEmailOutbox outbox,
    IEmailDispatcher dispatcher,
    IValidator<RequestSessionLinkCommand> validator,
    ITargetRateLimiter limiter,
    IUiLinks uiLinks,
    CustomerSessionLimits limits,
    ITransactions transactions,
    TimeProvider clock) : ICommandHandlerAsync<RequestSessionLinkCommand, SessionLinkCommandOutput>
{
    public const string RateLimitScope = "customer-link";

    public async Task<DataOutput<SessionLinkCommandOutput?>> HandleAsync(RequestSessionLinkCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<SessionLinkCommandOutput?>.New;

        // AF-03.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        if (!limiter.TryAcquire(RateLimitScope, command.Email!))
        {
            return output.WithError(CustomerAreaMessages.TooManyRequests);
        }

        // Step 2, AF-01.
        var normalized = Customer.Normalize(command.Email!);
        var customer = await customers.Query().Include(x => x.Seller)
            .FirstOrDefaultAsync(x => x.Seller.PublicId == command.SellerId && x.NormalizedEmail == normalized &&
                                      x.DeletedAt == null, cancellationToken);

        if (customer is not null)
        {
            await SendAsync(customer, cancellationToken);
        }

        return output.WithMessage(CustomerAreaMessages.LinkRequested);
    }

    /// <summary>Step 3: the link and its email, saved together, then handed to Hermes without waiting for it (AF-01).</summary>
    private async Task SendAsync(Customer customer, CancellationToken cancellationToken)
    {
        var (link, token) = SessionLink.Create(customer, null, limits.LinkLifetime, clock.GetUtcNow());
        var email = outbox.Queue(CustomerAreaEmails.SignInLink(customer,
            uiLinks.CustomerAreaLink(token, customer.Seller.PublicId), limits.LinkLifetime));

        var saved = await transactions.RunAsync(async () =>
            (await links.CreateAsync(link, CancellationToken.None)).Success &&
            (await emails.CreateAsync(email, CancellationToken.None)).Success, cancellationToken);

        if (saved)
        {
            dispatcher.Dispatch(email);
        }
    }
}

/// <summary>
///     UC-39 step 3 (FR-CA-06): the session's customer corrects their name, billing country and CPF or CNPJ. A customer
///     in Brazil of a seller with invoices on keeps a CPF or CNPJ, as at checkout. Their subscriptions keep their
///     currency; only new checkouts follow the new country (AF-04).
/// </summary>
public class UpdateCustomerDetailsCommandHandler(
    IAsyncRepository<Customer, long> customers,
    IValidator<UpdateCustomerDetailsCommand> validator)
    : ICommandHandlerAsync<UpdateCustomerDetailsCommand, CustomerDetailsCommandOutput>
{
    public async Task<DataOutput<CustomerDetailsCommandOutput?>> HandleAsync(UpdateCustomerDetailsCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CustomerDetailsCommandOutput?>.New;

        // AF-02.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        var customer = await customers.Query().Include(x => x.Seller)
            .FirstOrDefaultAsync(x => x.PublicId == command.CustomerId && x.DeletedAt == null, cancellationToken);

        if (customer is null)
        {
            return output.WithError(CustomerAreaMessages.CustomerNotFound);
        }

        var country = command.BillingCountry!.Trim().ToUpperInvariant();

        if (country == "BR" && string.IsNullOrWhiteSpace(command.TaxNumber) && customer.Seller.InvoicesOn)
        {
            return output.WithError(CustomerAreaMessages.TaxNumberRequired);
        }

        customer.ChangeDetails(command.Name!, country, command.TaxNumber);
        await customers.UpdateAsync(customer, cancellationToken);

        return output.WithData(new CustomerDetailsCommandOutput { Details = CustomerDetailsView.From(customer) })
            .WithMessage(CustomerAreaMessages.DetailsSaved);
    }
}

/// <summary>
///     UC-39 step 5 (FR-CA-08, FR-AU-11): the customer signs out, and the session's token stops working. Signing out of
///     a session that already ended keeps the time it ended.
/// </summary>
public class EndCustomerSessionCommandHandler(IAsyncRepository<CustomerSession, long> sessions, TimeProvider clock)
    : ICommandHandlerAsync<EndCustomerSessionCommand, EndCustomerSessionCommandOutput>
{
    public async Task<DataOutput<EndCustomerSessionCommandOutput?>> HandleAsync(EndCustomerSessionCommand command,
        CancellationToken cancellationToken = default)
    {
        var session = await sessions.Query()
            .FirstOrDefaultAsync(x => x.PublicId == command.SessionId, cancellationToken);

        if (session is { EndedAt: null })
        {
            session.End(clock.GetUtcNow());
            await sessions.UpdateAsync(session, cancellationToken);
        }

        return DataOutput<EndCustomerSessionCommandOutput?>.New.WithMessage(CustomerAreaMessages.SignedOut);
    }
}
