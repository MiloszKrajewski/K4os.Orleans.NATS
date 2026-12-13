using Microsoft.Extensions.Logging;

namespace K4os.Orleans.GrainDirectory.NATS;

public partial class NatsGrainDirectory
{
    [LoggerMessage(LogLevel.Error, "Grain directory janitor loop failed, restarting")]
    partial void LogJanitorLoopRestarted(Exception exception);
}
