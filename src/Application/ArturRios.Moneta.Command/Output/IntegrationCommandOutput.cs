using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Apps;

namespace ArturRios.Moneta.Command.Output;

/// <summary>An integration as created or deleted.</summary>
public class IntegrationCommandOutput : CommandOutput
{
    public IntegrationView? Integration { get; init; }
}

/// <summary>An API key as created, with the key itself shown this once (FR-IN-02), or as revoked.</summary>
public class ApiKeyCommandOutput : CommandOutput
{
    public ApiKeyView? Key { get; init; }

    /// <summary>The key, only in the answer that creates it.</summary>
    public string? Secret { get; init; }
}
