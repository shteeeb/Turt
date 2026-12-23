using System.Text.Json;
using System.Text.Json.Serialization;

namespace Neap.Core.Connection;

/// <summary>The headset's battery, as other programs on this PC read it from <c>battery.json</c>.</summary>
/// <param name="Time">When it was written, in Unix seconds. A reader treats an old one as the app having stopped.</param>
/// <param name="Product">The answering transmitter's product id, as four hex digits; empty when none has answered.</param>
/// <param name="Percent">The charge, or null when there is no reading worth showing.</param>
/// <param name="Charging">Whether the headset says it is on power.</param>
/// <remarks>
/// A transmitter gives each reply once, to whichever program asks first, so a
/// battery monitor asking the same transmitter takes replies meant for this
/// app and seldom gets its own. The file lets it leave the transmitter alone.
/// It is written while the headset is off too: the app still asks then.
/// </remarks>
public sealed record SharedBattery(
    [property: JsonPropertyName("time")] long Time,
    [property: JsonPropertyName("product")] string Product,
    [property: JsonPropertyName("percent")] int? Percent,
    [property: JsonPropertyName("charging")] bool Charging)
{
    public const string FileName = "battery.json";

    public static SharedBattery Of(HeadsetStatus status, BatteryReading? reading, DateTimeOffset now) =>
        new(now.ToUnixTimeSeconds(), status.Product, reading?.Percent, reading?.Charging ?? false);

    /// <summary>Replaces the file whole, so a reader never sees half of one.</summary>
    /// <param name="path">The file to replace.</param>
    /// <exception cref="IOException">The file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file could not be written.</exception>
    public void WriteTo(string path)
    {
        string next = path + ".new";
        File.WriteAllText(next, JsonSerializer.Serialize(this));
        File.Move(next, path, overwrite: true);
    }
}
