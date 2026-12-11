using Orleans.Concurrency;

namespace Calc.Contracts;

/// <summary>Stack based calculator, one instance per string key.</summary>
public interface ICalculatorGrain: IGrainWithStringKey
{
    Task<CalcResponse> Push(decimal value);
    Task<CalcResponse> Pop();

    /// <summary>Always interleaves, so peeking never waits behind a pending call of the same grain
    /// (this is what makes mutual <see cref="Copy"/> deadlock-free).</summary>
    [AlwaysInterleave]
    Task<CalcResponse> Peek();

    Task<CalcResponse> Add();
    Task<CalcResponse> Sub();
    Task<CalcResponse> Mul();
    Task<CalcResponse> Div();

    /// <summary>Peeks the top of another calculator and pushes it on this one.</summary>
    Task<CalcResponse> Copy(string otherKey);
}

/// <summary>Result of a calculator operation.</summary>
/// <param name="Silo">Silo which executed the operation.</param>
/// <param name="Value">Value returned by the operation (popped, peeked, pushed or computed).</param>
/// <param name="Stack">Content of the stack after the operation, bottom first.</param>
[GenerateSerializer, Immutable]
public record CalcResponse(
    [property: Id(0)] string Silo,
    [property: Id(1)] decimal? Value,
    [property: Id(2)] decimal[] Stack);

/// <summary>Event published on the stream after a successful state-changing operation.</summary>
[GenerateSerializer, Immutable]
public record CalcEvent(
    [property: Id(0)] string Key,
    [property: Id(1)] string Operation,
    [property: Id(2)] decimal? Value,
    [property: Id(3)] string Silo,
    [property: Id(4)] DateTimeOffset At);

/// <summary>Operation cannot be performed (empty stack, division by zero). State is left untouched.</summary>
[GenerateSerializer]
public class CalcRejectedException: Exception
{
    public CalcRejectedException() { }
    public CalcRejectedException(string message): base(message) { }
    public CalcRejectedException(string message, Exception inner): base(message, inner) { }
}

public static class CalcConstants
{
    // Orleans looks for pub/sub storage named like the stream provider first, then "PubSubStore",
    // so no grain storage may share this name
    public const string StreamProvider = "Streams";
    public const string StreamNamespace = "calc";
    /// <summary>Grain state storage. Must differ from <see cref="StreamProvider"/> and from "PubSubStore" (Orleans reserves it).</summary>
    public const string GrainStorage = "Grains";
}
