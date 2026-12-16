namespace BilgeScan.Core.Personalization;

/// <summary>Günün selamlama dilimi / part of the day used for the greeting.</summary>
public enum GreetingPeriod
{
    /// <summary>05:00–11:59 — Günaydın / Good morning.</summary>
    Morning,

    /// <summary>12:00–17:59 — İyi günler / Good afternoon.</summary>
    Afternoon,

    /// <summary>18:00–22:59 — İyi akşamlar / Good evening.</summary>
    Evening,

    /// <summary>23:00–04:59 — İyi geceler / Good night.</summary>
    Night,
}

/// <summary>
/// Bilgisayarın yerel saatine göre selamlama dilimini seçer. İnternet veya konum gerekmez.
/// Picks the greeting from the computer's local time. No network or location needed.
/// </summary>
public static class Greeting
{
    public static GreetingPeriod PeriodFor(TimeOnly localTime) => localTime.Hour switch
    {
        >= 5 and < 12 => GreetingPeriod.Morning,
        >= 12 and < 18 => GreetingPeriod.Afternoon,
        >= 18 and < 23 => GreetingPeriod.Evening,
        _ => GreetingPeriod.Night,
    };

    public static GreetingPeriod PeriodFor(DateTimeOffset localNow) => PeriodFor(TimeOnly.FromDateTime(localNow.DateTime));
}
