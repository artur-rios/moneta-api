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
