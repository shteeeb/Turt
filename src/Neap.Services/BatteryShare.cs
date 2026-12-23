using Neap.Core;
using Neap.Core.Connection;

namespace Neap.Services;

/// <summary>Keeps <see cref="SharedBattery"/> current for other programs while the app runs.</summary>
public sealed class BatteryShare : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    private readonly string _path = Path.Combine(AppFolder.Path, SharedBattery.FileName);
    private readonly Lock _gate = new();
    private readonly HeadsetService _headset;
    private readonly Timer _timer;
    private bool _failing, _stopped;

    public BatteryShare(HeadsetService headset)
    {
        _headset = headset;
        _timer = new Timer(_ => Write(), null, TimeSpan.Zero, Interval);
    }

    private void Write()
    {
        lock (_gate)
        {
            if (_stopped) return;
            try
            {
                SharedBattery.Of(_headset.Status, _headset.Battery, DateTimeOffset.UtcNow).WriteTo(_path);
                _failing = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Once, not every five seconds for as long as it keeps failing.
                if (!_failing) AppLog.Write($"battery: could not share the reading: {ex.Message}");
                _failing = true;
            }
        }
    }

    /// <summary>Removes the file, so other programs know at once that the transmitter is free.</summary>
    public void Dispose()
    {
        _timer.Dispose();
        lock (_gate)
        {
            if (_stopped) return;
            _stopped = true;
            try { File.Delete(_path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write($"battery: could not remove the shared reading: {ex.Message}");
            }
        }
    }
}
