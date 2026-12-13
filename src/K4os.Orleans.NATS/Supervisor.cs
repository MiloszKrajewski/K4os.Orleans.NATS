namespace K4os.Orleans.NATS;

/// <summary>
/// Keeps a long-running (normally endless) routine alive: when it throws, or returns while not asked to
/// stop, the error is reported and the routine is started again after <see cref="RestartDelay"/>.
/// It is a safety net for "something went really wrong", not part of the normal flow: errors
/// the routine expects should be handled by the routine itself.
/// </summary>
internal class Supervisor: IDisposable
{
    internal static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(1);

    private readonly Task _task;
    private readonly CancellationTokenSource _cts;
    private readonly TaskCompletionSource _started;
    private readonly Action<Exception> _logger;

    public static Supervisor Create(
        Action<Exception>? logger,
        Func<CancellationToken, Task> func,
        CancellationToken token) =>
        new(logger, func, token);

    public static Supervisor Create<TContext>(
        Action<Exception>? logger,
        Func<CancellationToken, TContext, Task> func,
        TContext context,
        CancellationToken token) =>
        new(logger, t => func(t, context), token);

    private Supervisor(
        Action<Exception>? logger,
        Func<CancellationToken, Task> func,
        CancellationToken token = default)
    {
        _logger = logger ?? (_ => { });
        _cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        _started = new TaskCompletionSource();
        _task = Task.Run(() => Loop(func, _cts.Token));
    }

    private async Task Loop(Func<CancellationToken, Task> func, CancellationToken token)
    {
        try
        {
            await _started.Task.WaitAsync(token);

            while (!token.IsCancellationRequested)
            {
                try
                {
                    await func(token);
                    if (token.IsCancellationRequested) return;

                    throw new InvalidOperationException("Supervised routine stopped unexpectedly");
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception error)
                {
                    _logger(error);
                    await Task.Delay(RestartDelay, token);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // ignore
        }
    }

    public Supervisor Start()
    {
        _started.TrySetResult();
        return this;
    }

    public Supervisor Stop()
    {
        if (_cts.IsCancellationRequested) return this;
        _cts.Cancel();
        _started.TrySetCanceled(_cts.Token);
        return this;
    }

    public async Task<Supervisor> StopAsync()
    {
        Stop();
        await _task.ConfigureAwait(false);
        return this;
    }

    public Supervisor Wait()
    {
        _task.Wait();
        return this;
    }

    public Task Done => _task;

    public void Dispose()
    {
        Stop().Wait();
        _cts.Dispose();
    }
}
