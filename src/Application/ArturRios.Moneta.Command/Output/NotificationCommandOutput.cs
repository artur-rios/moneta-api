using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Output;

/// <summary>What a company's notification came to.</summary>
public class NotificationCommandOutput : CommandOutput
{
    /// <summary>Whether it is applied: once it is, a repeat changes nothing (FR-GW-13).</summary>
    public bool Applied { get; init; }
}
