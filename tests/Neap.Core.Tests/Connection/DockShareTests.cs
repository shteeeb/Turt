using System.Globalization;
using Neap.Core.Connection;
using Neap.Core.Hid;
using Neap.Core.Pretend;

namespace Neap.Core.Tests.Connection;

/// <summary>
/// Sharing the dock while no window is open: the short checks, what they do
/// to the link, and what that does to the system's sound devices.
/// </summary>
/// <remarks>
/// Each check is taken the way the headset service takes it: an answer goes
/// to the link tracker as the headset answering, and the last of
/// <see cref="DockShare.MissLimit"/> misses as nothing answering. The sound
/// devices follow <see cref="DeviceSwitch"/>, as SoundFollowsHeadset does.
/// </remarks>
public class DockShareTests
{
    private static readonly LinkWords Words = new(
        "looking", "off", "unreachable", "unreachable, no sound", "off on cable",
        route => route.ToString());

    private readonly PretendHeadset _headset = new();
    private readonly Watched _devices;
    private readonly DockShare _share = new(enabled: true, "main");
    private readonly LinkTracker _link;
    private readonly List<DeviceMove> _moves = [];
    private string _on = "";
    private ushort? _answeredOn;

    public DockShareTests()
    {
        _devices = new Watched(_headset);
        _link = new LinkTracker(Words, () => TimeSpan.Zero, () => false);
    }

    /// <summary>One short check, taken as the headset service takes it.</summary>
    private DockVerdict Check()
    {
        var check = DockShare.Check(_devices, _ => true, _answeredOn, null);
        if (check.Product is ushort answered) _answeredOn = answered;
        if (check.Values.TryGetValue("230", out var sound)
            && int.TryParse(sound.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int flag))
            _link.SoundLink(flag);

        var verdict = _share.Took(check.Answered);
        switch (verdict)
        {
            case DockVerdict.Answering:
                var route = LinkTracker.RouteOf(check.Product!.Value);
                Follow(_link.Answering(false, route, route.ToString(), route.ToString(),
                    check.Product.Value.ToString("X4", CultureInfo.InvariantCulture)));
                break;
            case DockVerdict.Off:
                _link.Forget();
                Follow(_link.Unreachable([PretendHeadset.DockProduct]));
                break;
        }
        Follow(_link.Refresh());
        return verdict;
    }

    /// <summary>Moves the sound devices as SoundFollowsHeadset does.</summary>
    private void Follow(HeadsetStatus? status)
    {
        if (status is null) return;
        string? target = DeviceSwitch.Target(status, "");
        var move = DeviceSwitch.For(_on, target);
        if (move == DeviceMove.Stay) return;
        _moves.Add(move);
        _on = move == DeviceMove.ToHeadset ? target! : "";
    }

    private void CloseTheWindow()
    {
        _share.Window("main", false);
        _share.Start(_link.Status.Link == Link.Connected);
    }

    [Fact]
    public void AHeadsetSwitchedOnAndOffWithTheWindowClosedMovesTheSoundDevicesToItAndBack()
    {
        CloseTheWindow();
        Assert.True(_share.Sharing);

        Assert.Equal(DockVerdict.Answering, Check());
        Assert.Equal([DeviceMove.ToHeadset], _moves);
        Assert.Equal(Link.Connected, _link.Status.Link);

        _headset.On = false;
        Assert.Equal(DockVerdict.Missed, Check());
        Assert.Equal(DockVerdict.Missed, Check());
        Assert.Equal(DockVerdict.Off, Check());

        Assert.Equal([DeviceMove.ToHeadset, DeviceMove.Back], _moves);
        Assert.Equal(Link.Quiet, _link.Status.Link);

        _headset.On = true;
        Assert.Equal(DockVerdict.Answering, Check());
        Assert.Equal([DeviceMove.ToHeadset, DeviceMove.Back, DeviceMove.ToHeadset], _moves);
    }

    [Fact]
    public void OneOrTwoMissedRepliesMoveNothing()
    {
        CloseTheWindow();
        Check();
        _moves.Clear();

        // Another program took the reply: the headset is still on.
        _headset.On = false;
        Assert.Equal(DockVerdict.Missed, Check());
        Assert.Equal(DockVerdict.Missed, Check());
        _headset.On = true;
        Assert.Equal(DockVerdict.Answering, Check());

        Assert.Empty(_moves);
        Assert.Equal(Link.Connected, _link.Status.Link);

        // The count starts again after an answer.
        _headset.On = false;
        Assert.Equal(DockVerdict.Missed, Check());
        Assert.Equal(DockVerdict.Missed, Check());
        Assert.Empty(_moves);
    }

    [Fact]
    public void ClosingAndOpeningTheWindowWithTheHeadsetOnMovesNothing()
    {
        Check();
        var before = _link.Status;
        _moves.Clear();

        CloseTheWindow();
        Assert.True(_share.Sharing);
        _share.Window("main", true);
        Assert.False(_share.Sharing);
        _share.Window("mini", true);
        _share.Window("main", false);
        Assert.False(_share.Sharing);
        _share.Window("mini", false);
        Assert.True(_share.Sharing);

        Assert.Same(before, _link.Status);
        Assert.Empty(_moves);
        Assert.Equal(0, _devices.Open);
    }

    [Fact]
    public void TheDockIsClosedBetweenChecks()
    {
        CloseTheWindow();
        bool openDuring = false;

        DockShare.Check(_devices, _ => true, null, null, whileOpen: _ => openDuring = _devices.Open > 0);
        Assert.True(openDuring);
        Assert.Equal(0, _devices.Open);

        _headset.On = false;
        DockShare.Check(_devices, _ => true, null, null);
        Assert.Equal(0, _devices.Open);
        Assert.Equal(2, _devices.Opened);
    }

    [Fact]
    public void ACheckThrowsAwayOnlyAFewReportsBeforeItAsks()
    {
        // A reply that another program asked for, waiting on the wire.
        for (int i = 0; i < 10; i++) _headset.Push($"{{\"UP\":\"3DT\",\"KVP\":{{\"510\":\"{i}\"}}}}");

        Assert.True(DockShare.Check(_devices, _ => true, null, null).Answered);
        Assert.InRange(_devices.ReadsBeforeAsk, 1, DockShare.DrainLimit);
    }

    [Fact]
    public void AMissIsCheckedAgainSoonAndAnOffHeadsetSlowly()
    {
        _share.Start(answering: true);
        Assert.Equal(DockShare.CheckEvery, _share.Wait);

        Assert.Equal(DockVerdict.Missed, _share.Took(false));
        Assert.Equal(DockShare.AfterMiss, _share.Wait);
        Assert.Equal(DockVerdict.Missed, _share.Took(false));
        Assert.Equal(DockVerdict.Off, _share.Took(false));
        Assert.Equal(DockShare.CheckEvery, _share.Wait);

        // Off is said once.
        Assert.Equal(DockVerdict.Missed, _share.Took(false));
        Assert.Equal(DockVerdict.Missed, _share.Took(false));
        Assert.Equal(DockShare.CheckEvery, _share.Wait);

        Assert.Equal(DockVerdict.Answering, _share.Took(true));
        Assert.Equal(DockShare.CheckEvery, _share.Wait);
    }

    [Fact]
    public void OneMissIsEnoughWhenTheTransmitterSaysTheHeadsetIsNotLinked()
    {
        _share.Start(answering: true);

        Assert.Equal(DockVerdict.Off, _share.Took(false, unlinked: true));
        Assert.Equal(DockShare.CheckEvery, _share.Wait);

        // Off is said once.
        Assert.Equal(DockVerdict.Missed, _share.Took(false, unlinked: true));
        Assert.Equal(DockVerdict.Answering, _share.Took(true));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(null, true, false)]
    [InlineData(null, false, false)]
    public void OnlyALinkAnswerThatDiffersBringsTheCheckForward(bool? linked, bool connected, bool now) =>
        Assert.Equal(now, DockShare.CheckNow(linked, connected));

    [Fact]
    public void TheTransmitterSaysWhetherTheHeadsetIsLinkedEvenWithItOff()
    {
        using var dock = _headset.Open();
        Assert.True(LinkInquiry.Ask(dock, DockShare.LinkWindow));

        _headset.On = false;
        Assert.False(LinkInquiry.Ask(dock, DockShare.LinkWindow));
        Assert.Empty(_headset.Refusals);
    }

    [Fact]
    public void AHeadsetAlreadyOffWhenSharingStartsIsCheckedSlowlyAndNotSaidOffAgain()
    {
        _share.Start(answering: false);

        Assert.Equal(DockShare.CheckEvery, _share.Wait);
        Assert.Equal(DockVerdict.Missed, _share.Took(false));
    }

    [Fact]
    public void WithTheSettingOffTheDockIsNeverShared()
    {
        var off = new DockShare(enabled: false, "main");

        off.Window("main", false);
        Assert.False(off.Sharing);
        off.Window("mini", true);
        off.Window("mini", false);
        Assert.False(off.Sharing);

        off.Enabled = true;
        Assert.True(off.Sharing);
        off.Enabled = false;
        Assert.False(off.Sharing);
    }

    [Fact]
    public void AChangeOfWindowOrSettingIsTold()
    {
        int told = 0;
        _share.Changed += () => told++;

        _share.Window("main", false);
        _share.Enabled = false;

        Assert.Equal(2, told);
    }

    /// <summary>Counts what is opened and closed, and the reads made before the first question.</summary>
    private sealed class Watched(IDeviceSource inner) : IDeviceSource
    {
        public int Open;
        public int Opened;
        public int ReadsBeforeAsk;
        private bool _asked;

        public IReadOnlyList<HidDeviceInfo> Candidates() => inner.Candidates();

        IHidTransport IDeviceSource.Open(HidDeviceInfo device)
        {
            var transport = inner.Open(device);
            Open++;
            Opened++;
            return new Counted(this, transport);
        }

        private sealed class Counted(Watched owner, IHidTransport transport) : IHidTransport
        {
            private bool _closed;

            public ushort ProductId => transport.ProductId;

            public string Name => transport.Name;

            public string Describe() => transport.Describe();

            public void SendOutput(ReadOnlySpan<byte> report)
            {
                owner._asked = true;
                transport.SendOutput(report);
            }

            public byte[] GetInput(byte reportId = HidControl.InReportId)
            {
                if (!owner._asked) owner.ReadsBeforeAsk++;
                return transport.GetInput(reportId);
            }

            public void Dispose()
            {
                if (_closed) return;
                _closed = true;
                owner.Open--;
                transport.Dispose();
            }
        }
    }
}
