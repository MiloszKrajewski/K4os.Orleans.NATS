using Calc.Contracts;
using Orleans.Runtime;
using Orleans.Streams;

namespace Calc.Silo;

[GenerateSerializer]
public class CalcState
{
    [Id(0)] public List<decimal> Stack { get; set; } = [];
}

public class CalculatorGrain: Grain, ICalculatorGrain
{
    private readonly IPersistentState<CalcState> _state;
    private readonly ILocalSiloDetails _silo;
    private IAsyncStream<CalcEvent> _events = null!;

    public CalculatorGrain(
        [PersistentState("stack", CalcConstants.GrainStorage)] IPersistentState<CalcState> state,
        ILocalSiloDetails silo)
    {
        _state = state;
        _silo = silo;
    }

    private string Key => this.GetPrimaryKeyString();
    private List<decimal> Stack => _state.State.Stack;

    public override Task OnActivateAsync(CancellationToken cancellationToken)
    {
        var provider = this.GetStreamProvider(CalcConstants.StreamProvider);
        _events = provider.GetStream<CalcEvent>(StreamId.Create(CalcConstants.StreamNamespace, Key));
        return Task.CompletedTask;
    }

    public Task<CalcResponse> Push(decimal value) =>
        Commit("push", [..Stack, value], value);


    public Task<CalcResponse> Pop()
    {
        var top = RequireTop();
        return Commit("pop", Stack[..^1], top);
    }

    public Task<CalcResponse> Peek() =>
        Task.FromResult(Respond(RequireTop()));

    public Task<CalcResponse> Add() => Arithmetic("add", (l, r) => l + r);
    public Task<CalcResponse> Sub() => Arithmetic("sub", (l, r) => l - r);
    public Task<CalcResponse> Mul() => Arithmetic("mul", (l, r) => l * r);

    public Task<CalcResponse> Div() => Arithmetic("div", (l, r) =>
        r == 0 ? throw new CalcRejectedException("Division by zero") : l / r);

    public async Task<CalcResponse> Copy(string otherKey)
    {
        // self-copy must not call own grain: the call would wait for this very call
        var value = otherKey == Key
            ? RequireTop()
            : (await GrainFactory.GetGrain<ICalculatorGrain>(otherKey).Peek()).Value!.Value;
        return await Commit("copy", [..Stack, value], value);
    }

    private Task<CalcResponse> Arithmetic(string operation, Func<decimal, decimal, decimal> function)
    {
        if (Stack.Count < 2)
            throw new CalcRejectedException($"'{operation}' needs two values, stack has {Stack.Count}");
        var result = function(Stack[^2], Stack[^1]);
        return Commit(operation, [..Stack[..^2], result], result);
    }

    private decimal RequireTop() =>
        Stack.Count > 0 ? Stack[^1] : throw new CalcRejectedException("Stack is empty");

    private CalcResponse Respond(decimal? value) =>
        new(_silo.SiloAddress.ToString(), value, [.. Stack]);

    // all validation happens before this point, so a rejected operation never reaches it
    private async Task<CalcResponse> Commit(string operation, List<decimal> next, decimal value)
    {
        var previous = _state.State.Stack;
        _state.State.Stack = next;
        try { await _state.WriteStateAsync(); }
        catch { _state.State.Stack = previous; throw; }

        var response = Respond(value);
        await _events.OnNextAsync(new CalcEvent(Key, operation, value, response.Silo, DateTimeOffset.UtcNow));
        return response;
    }
}
