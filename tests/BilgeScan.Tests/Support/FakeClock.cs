namespace BilgeScan.Tests.Support;

/// <summary>
/// Testler için ayarlanabilir saat. Yerel saat dilimi UTC kabul edilir; böylece verilen saat aynen "yerel" olur.
/// Settable clock for tests. The local zone is UTC, so the given time is the local time as-is.
/// </summary>
internal sealed class FakeClock : TimeProvider
{
    public FakeClock(int hour, int minute = 0) => Set(hour, minute);

    public DateTimeOffset Now { get; set; }

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Set(int hour, int minute = 0) => Now = new DateTimeOffset(2026, 12, 7, hour, minute, 0, TimeSpan.Zero);
}
