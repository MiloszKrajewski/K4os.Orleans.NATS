using Microsoft.Extensions.Logging;

namespace K4os.Orleans.Clustering.NATS;

public partial class NatsMembershipTable
{
    [LoggerMessage(LogLevel.Error, "Membership refresh loop failed, restarting")]
    partial void LogRefreshLoopRestarted(Exception exception);
}
