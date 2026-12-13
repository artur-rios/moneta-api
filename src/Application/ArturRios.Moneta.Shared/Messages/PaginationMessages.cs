namespace ArturRios.Moneta.Shared.Messages;

/// <summary>The paged lists' input messages, as heimdall-api words them.</summary>
public static class PaginationMessages
{
    public const string InvalidPageNumber = "Page number must be between 1 and 21474836.";

    public const string InvalidPageSize = "Page size must be between 1 and 100.";
}
