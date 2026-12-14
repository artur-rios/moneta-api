using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Customers;

namespace ArturRios.Moneta.Command.Output;

/// <summary>A session link made for an app; the controller answers with it as <c>data</c>.</summary>
public class SessionLinkCommandOutput : CommandOutput
{
    public AppSessionLinkView? Link { get; init; }
}

/// <summary>A customer session opened from a link.</summary>
public class CustomerSessionCommandOutput : CommandOutput
{
    public CustomerSessionView? Session { get; init; }
}

/// <summary>The customer's billing details as saved (UC-39 step 3).</summary>
public class CustomerDetailsCommandOutput : CommandOutput
{
    public CustomerDetailsView? Details { get; init; }
}

/// <summary>Nothing: the session ended (UC-39 step 5).</summary>
public class EndCustomerSessionCommandOutput : CommandOutput;
