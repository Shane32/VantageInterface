using System.Diagnostics;
using System.Runtime.CompilerServices;
using Shane32.AsyncResetEvents;

namespace VantageInterface;

internal sealed class VThermostatSubscriptions
{
    private static readonly ConditionalWeakTable<IVConnection, VThermostatSubscriptions> _connections = new();
    private readonly IVConnection _connection;
    private readonly AsyncDelegatePump _changes = new();
    private readonly Dictionary<int, int> _subscriberCounts = new();

    private VThermostatSubscriptions(IVConnection connection) => _connection = connection;

    internal static VThermostatSubscriptions ForConnection(IVConnection connection)
        => _connections.GetValue(connection, static physical => new VThermostatSubscriptions(physical));

    internal Task SetAsync(ConcurrentSet<int> thermostatVids, int vid, bool subscribe, CancellationToken cancellationToken)
        => _changes.SendAsync(async () => {
            // Finish a started write before changing the shared count, even if the caller cancels.
            cancellationToken.ThrowIfCancellationRequested();
            if (subscribe)
                await SubscribeAsync(thermostatVids, vid).ConfigureAwait(false);
            else
                await UnsubscribeAsync(thermostatVids, vid, releasingControl: false).ConfigureAwait(false);
        }, cancellationToken);

    internal Task ReleaseAllAsync(ConcurrentSet<int> thermostatVids)
        => _changes.SendAsync(async () => {
            foreach (var vid in thermostatVids)
                await UnsubscribeAsync(thermostatVids, vid, releasingControl: true).ConfigureAwait(false);
        });

    private async Task SubscribeAsync(ConcurrentSet<int> thermostatVids, int vid)
    {
        if (thermostatVids.Contains(vid))
            return;

        _subscriberCounts.TryGetValue(vid, out var count);
        // Make the control eligible for a status arriving as soon as the controller sees ADDSTATUS.
        thermostatVids.Add(vid);
        if (count == 0) {
            try {
                await _connection.WriteLineAsync($"ADDSTATUS {vid}", CancellationToken.None).ConfigureAwait(false);
            } catch {
                thermostatVids.Remove(vid);
                throw;
            }
        }
        _subscriberCounts[vid] = count + 1;
    }

    private async Task UnsubscribeAsync(ConcurrentSet<int> thermostatVids, int vid, bool releasingControl)
    {
        if (!thermostatVids.Contains(vid))
            return;

        var count = _subscriberCounts[vid];
        if (count == 1) {
            try {
                if (_connection.Connected)
                    await _connection.WriteLineAsync($"DELSTATUS {vid}", CancellationToken.None).ConfigureAwait(false);
            } catch (Exception exception) when (releasingControl) {
                Debug.WriteLine(exception);
            }
            _subscriberCounts.Remove(vid);
        } else {
            _subscriberCounts[vid] = count - 1;
        }
        thermostatVids.Remove(vid);
    }
}
