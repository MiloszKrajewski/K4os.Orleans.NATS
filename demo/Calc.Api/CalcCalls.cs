using Calc.Contracts;

namespace Calc.Api;

public static class CalcCalls
{
    /// <summary>Runs a grain call, mapping a rejected operation to HTTP 400.</summary>
    public static async Task<IResult> Run(Func<Task<CalcResponse>> call)
    {
        try { return Results.Ok(await call()); }
        catch (CalcRejectedException e) { return Results.Problem(e.Message, statusCode: 400); }
    }
}
