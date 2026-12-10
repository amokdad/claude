using System.Globalization;
using Vsd.Compiler.Simulation.Rules;
using Vsd.Domain.Definition;

namespace Vsd.Compiler.Simulation;

/// <summary>
/// Business calendars from the definition plus the case time zone. Simulation clocks are wall-clock
/// times in the case time zone (the service SLA calendar's zone, else the first calendar's, else UTC).
/// </summary>
internal sealed class CaseCalendar
{
    private readonly Dictionary<string, WorkingCalendar> _byId = [];

    public TimeZoneInfo TimeZone { get; }
    public string? DefaultCalendarId { get; }
    public WorkingCalendar Default { get; }

    public CaseCalendar(ServiceDefinition def, Action<SimMessage> warn)
    {
        foreach (var c in def.Sla?.Calendars ?? []) _byId[c.Id] = Build(c);

        var servicePolicy = def.Sla?.Policies?.FirstOrDefault(p => p.Id == def.Sla?.ServiceSlaPolicyId);
        DefaultCalendarId = servicePolicy?.CalendarId ?? def.Sla?.Calendars?.FirstOrDefault()?.Id;
        Default = Get(DefaultCalendarId);

        var tzId = def.Sla?.Calendars?.FirstOrDefault(c => c.Id == DefaultCalendarId)?.TimeZone;
        TimeZone = TimeZoneInfo.Utc;
        if (!string.IsNullOrWhiteSpace(tzId))
        {
            try { TimeZone = TimeZoneInfo.FindSystemTimeZoneById(tzId); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                warn(SimMessages.Create("calendar.timezone", ("tz", tzId)));
            }
        }
    }

    /// <summary>Calendar by id; no id (or unknown id) means 24/7 calendar time.</summary>
    public WorkingCalendar Get(string? id) =>
        id is not null && _byId.TryGetValue(id, out var c) ? c : WorkingCalendar.AlwaysOn();

    public DateTime ToLocal(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, TimeZone).DateTime;

    public DateTimeOffset ToOffset(DateTime local)
    {
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, TimeZone.GetUtcOffset(unspecified));
    }

    public string Format(DateTime local) => local.ToString("ddd d MMM yyyy HH:mm", CultureInfo.InvariantCulture);

    private static WorkingCalendar Build(BusinessCalendar c)
    {
        var days = (c.WorkingDays ?? []).Select(d => d switch
        {
            WorkingDay.Mon => DayOfWeek.Monday,
            WorkingDay.Tue => DayOfWeek.Tuesday,
            WorkingDay.Wed => DayOfWeek.Wednesday,
            WorkingDay.Thu => DayOfWeek.Thursday,
            WorkingDay.Fri => DayOfWeek.Friday,
            WorkingDay.Sat => DayOfWeek.Saturday,
            _ => DayOfWeek.Sunday,
        });
        var start = ParseTime(c.WorkingHours?.Start) ?? TimeSpan.Zero;
        var end = ParseTime(c.WorkingHours?.End) ?? TimeSpan.FromHours(24);
        var holidays = (c.Holidays ?? []).Select(h => h.Date.DateTime.Date);
        return new WorkingCalendar(days, start, end, holidays);
    }

    private static TimeSpan? ParseTime(string? s) =>
        TimeSpan.TryParseExact(s, ["hh\\:mm", "h\\:mm", "hh\\:mm\\:ss"], CultureInfo.InvariantCulture, out var t) ? t : null;
}
