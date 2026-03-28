using System;
using System.Threading;
using System.Threading.Tasks;

namespace KALEB.RobotController.RobotAdapters.UR20;

internal interface IUrStateClient : IAsyncDisposable
{
    bool Connected { get; }
    UrStateSnapshot Latest { get; }

    event EventHandler<UrStateSnapshot>? StateUpdated;

    Task<bool> ConnectAsync(CancellationToken ct = default);
    Task DisconnectAsync();
}
