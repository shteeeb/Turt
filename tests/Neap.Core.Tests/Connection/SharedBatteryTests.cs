using Neap.Core.Connection;

namespace Neap.Core.Tests.Connection;

public sealed class SharedBatteryTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1798000000);

    private readonly string _folder = Directory.CreateTempSubdirectory("neap-share").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void WritesTheFormatOtherProgramsRead()
    {
        string path = Path.Combine(_folder, SharedBattery.FileName);
        var status = new HeadsetStatus(Link.Connected, Route.ChargingDock, "", "", Product: "2287");

        SharedBattery.Of(status, new BatteryReading(43, Charging: true), Now).WriteTo(path);

        Assert.Equal("""{"time":1798000000,"product":"2287","percent":43,"charging":true}""", File.ReadAllText(path));
    }

    [Fact]
    public void AHeadsetThatIsOffHasNoPercent()
    {
        string path = Path.Combine(_folder, SharedBattery.FileName);
        File.WriteAllText(path, "an earlier reading");

        SharedBattery.Of(new HeadsetStatus(Link.Quiet, Route.ChargingDock, "", ""), null, Now).WriteTo(path);

        Assert.Equal("""{"time":1798000000,"product":"","percent":null,"charging":false}""", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(_folder));
    }
}
