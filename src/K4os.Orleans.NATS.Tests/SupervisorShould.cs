using Xunit;

namespace K4os.Orleans.NATS.Tests;

// REVIEW: new tests for the copied Supervisor (no Docker needed)
public class SupervisorShould
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task NotRunBeforeStart()
    {
        var ran = 0;
        using var supervisor = Supervisor.Create(null, async t => { ran++; await Task.Delay(-1, t); }, default);
        await Task.Delay(200);
        Assert.Equal(0, ran);
    }

    [Fact]
    public async Task RestartRoutineAfterException()
    {
        var errors = new List<Exception>();
        var attempts = 0;
        var restarted = new TaskCompletionSource();

        async Task Routine(CancellationToken token)
        {
            if (Interlocked.Increment(ref attempts) == 1) throw new InvalidOperationException("boom");
            restarted.TrySetResult();
            await Task.Delay(-1, token);
        }

        using var supervisor = Supervisor.Create(errors.Add, Routine, default).Start();
        await restarted.Task.WaitAsync(Timeout);

        Assert.Equal(2, attempts);
        Assert.Equal("boom", Assert.Single(errors).Message);
    }

    [Fact]
    public async Task TreatUnexpectedReturnAsFailureAndRestart()
    {
        var errors = new List<Exception>();
        var attempts = 0;
        var restarted = new TaskCompletionSource();

        Task Routine(CancellationToken token)
        {
            if (Interlocked.Increment(ref attempts) == 2) restarted.TrySetResult();
            return attempts == 1 ? Task.CompletedTask : Task.Delay(-1, token);
        }

        using var supervisor = Supervisor.Create(errors.Add, Routine, default).Start();
        await restarted.Task.WaitAsync(Timeout);

        Assert.IsType<InvalidOperationException>(Assert.Single(errors));
    }

    [Fact]
    public async Task StopWithoutReportingCancellation()
    {
        var errors = new List<Exception>();
        var running = new TaskCompletionSource();

        async Task Routine(CancellationToken token)
        {
            running.TrySetResult();
            await Task.Delay(-1, token);
        }

        using var supervisor = Supervisor.Create(errors.Add, Routine, default).Start();
        await running.Task.WaitAsync(Timeout);
        await supervisor.StopAsync().WaitAsync(Timeout);

        Assert.Empty(errors);
        Assert.True(supervisor.Done.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task StopWhenOuterTokenIsCancelled()
    {
        using var cts = new CancellationTokenSource();
        var running = new TaskCompletionSource();

        async Task Routine(CancellationToken token)
        {
            running.TrySetResult();
            await Task.Delay(-1, token);
        }

        using var supervisor = Supervisor.Create(null, Routine, cts.Token).Start();
        await running.Task.WaitAsync(Timeout);
        await cts.CancelAsync();
        await supervisor.Done.WaitAsync(Timeout);
    }
}
