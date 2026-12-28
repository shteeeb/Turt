using System.Text.Json;
using Neap.Core.Hid;

namespace Neap.Core.Connection;

/// <summary>What one short check of the headset means for its link.</summary>
public enum DockVerdict
{
    /// <summary>The headset answered.</summary>
    Answering,
    /// <summary>No answer, but not yet enough of them in a row to say the headset is off.</summary>
    Missed,
    /// <summary>The last miss of <see cref="DockShare.MissLimit"/> in a row: the headset is off.</summary>
    Off,
}

/// <summary>The result of one short check.</summary>
/// <param name="Product">The product id of the device that answered, or null when none did.</param>
/// <param name="Values">The GSI values it answered with; empty when none did.</param>
public sealed record DockCheck(ushort? Product, IReadOnlyDictionary<string, JsonElement> Values)
{
    /// <summary>Whether a device answered for the headset.</summary>
    public bool Answered => Product is not null;
}

/// <summary>
/// Whether Turt holds the dock all the time, or lets it go while its windows
/// are closed and only checks on the headset now and then.
/// </summary>
/// <remarks>
/// <para>
/// The dock gives each reply to the one program that reads it first. While
/// Turt reads all the time, another program that reads the battery level,
/// such as BatteryHub, gets few replies or none. With
/// <see cref="Enabled"/> on and no window open, Turt closes the dock, and
/// opens it only for a short check: one GSI question, closed again at the
/// first complete reply.
/// </para>
/// <para>
/// One missed reply is not proof that the headset is off: the other program
/// can have taken it. So a miss is checked again soon, and only
/// <see cref="MissLimit"/> misses in a row mean that the headset is off.
/// </para>
/// <para>
/// Between checks the transmitter is asked whether the headset is linked to
/// it (<see cref="LinkInquiry"/>), which it answers itself in a few
/// milliseconds. An answer that differs from what is known brings the next
/// check forward, so the sound devices move soon after a switch-on or a
/// switch-off. The answer alone never changes the link: a check does.
/// </para>
/// <para>
/// This class only decides. The headset service does the talking. Start and
/// end of sharing say nothing about the link: only a check does.
/// </para>
/// </remarks>
public sealed class DockShare
{
    /// <summary>How long between two checks while the headset answers, or after it is off.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);

    /// <summary>How long after a miss to check again.</summary>
    public static readonly TimeSpan AfterMiss = TimeSpan.FromSeconds(2);

    /// <summary>How long between two link questions while the headset answers.</summary>
    /// <remarks>Each one can take a report from another program that uses the dock, so they are not asked faster.</remarks>
    public static readonly TimeSpan AskEvery = TimeSpan.FromSeconds(1);

    /// <summary>How long between two link questions while the headset is off, when no other program gets replies to lose.</summary>
    public static readonly TimeSpan AskEveryWhileOff = TimeSpan.FromMilliseconds(300);

    /// <summary>How long the transmitter is given to answer the link question. It took 13 ms at most on a Charging Dock.</summary>
    public static readonly TimeSpan LinkWindow = TimeSpan.FromMilliseconds(100);

    /// <summary>How many misses in a row mean that the headset is off.</summary>
    public const int MissLimit = 3;

    /// <summary>How long a device is given to answer a check. A headset that is on usually answers in much less.</summary>
    public static readonly TimeSpan AskWindow = TimeSpan.FromMilliseconds(900);

    /// <summary>The most reports thrown away before a check's question; see <see cref="HeadsetClient.Drain"/>.</summary>
    /// <remarks>
    /// Enough to clear a report the dock hands back again, and too few to take
    /// a whole reply that another program is waiting for.
    /// </remarks>
    public const int DrainLimit = 2;

    private readonly object _gate = new();
    private readonly HashSet<string> _open = new(StringComparer.Ordinal);
    private bool _enabled;
    private int _misses;

    /// <param name="enabled">Whether the setting is on.</param>
    /// <param name="openAtStart">The windows open at the start, by name.</param>
    public DockShare(bool enabled, params string[] openAtStart)
    {
        _enabled = enabled;
        foreach (string window in openAtStart) _open.Add(window);
    }

    /// <summary><see cref="Sharing"/> may have changed.</summary>
    public event Action? Changed;

    /// <summary>Gets or sets whether the setting is on.</summary>
    public bool Enabled
    {
        get { lock (_gate) return _enabled; }
        set
        {
            lock (_gate) _enabled = value;
            Changed?.Invoke();
        }
    }

    /// <summary>Whether the dock is let go: the setting is on and no window is open.</summary>
    public bool Sharing
    {
        get { lock (_gate) return _enabled && _open.Count == 0; }
    }

    /// <summary>Whether a window, by name, is open.</summary>
    /// <param name="window">A name for the window, such as "main" or "mini".</param>
    /// <param name="open">Whether it is open now.</param>
    public void Window(string window, bool open)
    {
        lock (_gate)
        {
            if (open) _open.Add(window);
            else _open.Remove(window);
        }
        Changed?.Invoke();
    }

    /// <summary>Sharing starts.</summary>
    /// <param name="answering">Whether the headset was answering just before.</param>
    /// <remarks>A headset that was not answering is checked at the slow pace from the start.</remarks>
    public void Start(bool answering) => _misses = answering ? 0 : MissLimit;

    /// <summary>Whether the transmitter's answer to the link question calls for a check now.</summary>
    /// <param name="linked">Its answer, or null when it gave none.</param>
    /// <param name="connected">Whether the headset is known as connected.</param>
    public static bool CheckNow(bool? linked, bool connected) => linked is { } answer && answer != connected;

    /// <summary>What a check means.</summary>
    /// <param name="answered">Whether the headset answered it.</param>
    /// <param name="unlinked">Whether the only transmitter said, before the check and after it, that no headset is linked to it. One miss is then enough.</param>
    public DockVerdict Took(bool answered, bool unlinked = false)
    {
        if (answered)
        {
            _misses = 0;
            return DockVerdict.Answering;
        }
        if (_misses > MissLimit) return DockVerdict.Missed;
        if (unlinked && _misses < MissLimit) _misses = MissLimit - 1;
        return ++_misses == MissLimit ? DockVerdict.Off : DockVerdict.Missed;
    }

    /// <summary>How long to wait before the next check.</summary>
    public TimeSpan Wait => _misses is > 0 and < MissLimit ? AfterMiss : CheckEvery;

    /// <summary>Opens the device the headset is behind, asks it one GSI question, and closes it again.</summary>
    /// <param name="devices">Where to look.</param>
    /// <param name="allowWrites">Whether a client may write, by product id.</param>
    /// <param name="first">The device to ask first: the one that answered last.</param>
    /// <param name="last">A device whose answer is in doubt, to ask after the others.</param>
    /// <param name="whileOpen">Work to do while the device is open, such as queued writes; the device is closed after it in every case.</param>
    /// <param name="failed">Told why a device could not be opened or asked.</param>
    /// <exception cref="DeviceNotFoundException">Nothing is plugged in.</exception>
    public static DockCheck Check(IDeviceSource devices, Func<ushort, bool> allowWrites, ushort? first, ushort? last,
        Action<HeadsetClient>? whileOpen = null, Action<string, Exception>? failed = null)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var client = HeadsetClient.Behind(allowWrites, out _, last, devices, failed, AskWindow,
            askFirst: first, drainLimit: DrainLimit, answer: values);
        if (client is null) return new DockCheck(null, values);
        using (client)
        {
            whileOpen?.Invoke(client);
            return new DockCheck(client.ProductId, values);
        }
    }
}
