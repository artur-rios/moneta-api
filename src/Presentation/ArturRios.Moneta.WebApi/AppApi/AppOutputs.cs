using ArturRios.Output;

namespace ArturRios.Moneta.WebApi.AppApi;

public static class AppOutputs
{
    /// <summary>
    ///     The same answer with <c>data</c> mapped: the App API answers with its objects themselves (System Requirements
    ///     Document §5.11), where the handlers return them inside their outputs.
    /// </summary>
    public static DataOutput<TOut?> Select<TIn, TOut>(this DataOutput<TIn?> output, Func<TIn, TOut?> map)
        where TIn : class
    {
        var mapped = new DataOutput<TOut?>
        {
            Data = output.Data is null ? default : map(output.Data),
            Timestamp = output.Timestamp
        };
        mapped.AddMessages(output.Messages);
        mapped.AddErrors(output.Errors);

        return mapped;
    }
}
