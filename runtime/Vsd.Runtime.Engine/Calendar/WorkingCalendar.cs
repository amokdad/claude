using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Vsd.Runtime.Engine.Definition;

namespace Vsd.Runtime.Engine.Calendar
{
    /// <summary>ISO 8601 duration (PnYnMnWnDTnHnMnS) as used by the schema's Duration type.</summary>
    public sealed class IsoDuration
    {
        private static readonly Regex Pattern = new Regex(
            @"^P(?!$)(?:(\d+)Y)?(?:(\d+)M)?(?:(\d+)W)?(?:(\d+)D)?(?:T(?=\d)(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$",
            RegexOptions.CultureInvariant);

        public int Years, Months, Weeks, Days, Hours, Minutes, Seconds;
        public string Text;

        public static bool TryParse(string text, out IsoDuration duration)
        {
            duration = null;
            if (string.IsNullOrEmpty(text)) return false;
            var m = Pattern.Match(text);
            if (!m.Success) return false;
            int G(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
            duration = new IsoDuration { Years = G(1), Months = G(2), Weeks = G(3), Days = G(4), Hours = G(5), Minutes = G(6), Seconds = G(7), Text = text };
            return true;
        }

        public static IsoDuration Parse(string text)
        {
            if (!TryParse(text, out var d)) throw new FormatException("Invalid ISO 8601 duration '" + text + "'");
            return d;
        }

        /// <summary>Plain calendar arithmetic (no working calendar).</summary>
        public DateTime AddTo(DateTime value, int sign)
        {
            return value.AddYears(sign * Years).AddMonths(sign * Months).AddDays(sign * (Weeks * 7 + Days))
                .AddHours(sign * Hours).AddMinutes(sign * Minutes).AddSeconds(sign * Seconds);
        }

        public double FractionalTimeMinutes => Hours * 60 + Minutes + Seconds / 60.0;

        public override string ToString() => Text;
    }

    /// <summary>
    /// Working-time arithmetic for SLA targets, boundary timers and join timeouts.
    /// With a calendar: Y and M add calendar time; W, D, H, M, S count working time, where one day is one
    /// working window (start..end) and one week is as many working days as the calendar has. Holidays and
    /// non-working days are skipped. Without a calendar the duration is added as plain time (24x7).
    /// All inputs and outputs are UTC.
    /// </summary>
    public sealed class WorkingCalendar
    {
        private static readonly Dictionary<string, string> IanaToWindows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Asia/Dubai"] = "Arabian Standard Time",
            ["Asia/Muscat"] = "Arabian Standard Time",
            ["Asia/Riyadh"] = "Arab Standard Time",
            ["Asia/Qatar"] = "Arab Standard Time",
            ["Asia/Kuwait"] = "Arab Standard Time",
            ["Asia/Bahrain"] = "Arab Standard Time",
            ["Asia/Baghdad"] = "Arabic Standard Time",
            ["Africa/Cairo"] = "Egypt Standard Time",
            ["Asia/Amman"] = "Jordan Standard Time",
            ["Asia/Beirut"] = "Middle East Standard Time",
            ["Asia/Kolkata"] = "India Standard Time",
            ["Europe/London"] = "GMT Standard Time",
            ["Europe/Paris"] = "Romance Standard Time",
            ["Europe/Berlin"] = "W. Europe Standard Time",
            ["America/New_York"] = "Eastern Standard Time",
            ["Etc/UTC"] = "UTC",
            ["UTC"] = "UTC",
        };

        private static readonly string[] DayKeys = { "sun", "mon", "tue", "wed", "thu", "fri", "sat" };

        private readonly CalendarModel _model;
        private readonly TimeZoneInfo _zone;
        private readonly HashSet<DayOfWeek> _days;

        public static readonly WorkingCalendar AlwaysOpen = new WorkingCalendar(null);

        public WorkingCalendar(CalendarModel model)
        {
            _model = model;
            _zone = model == null ? TimeZoneInfo.Utc : ResolveZone(model.TimeZone);
            _days = new HashSet<DayOfWeek>();
            if (model != null)
                foreach (var d in model.WorkingDays)
                {
                    var idx = Array.IndexOf(DayKeys, d);
                    if (idx >= 0) _days.Add((DayOfWeek)idx);
                }
        }

        private bool Is24x7 => _model == null || _days.Count == 0 || _model.End <= _model.Start;

        public static TimeZoneInfo ResolveZone(string id)
        {
            if (string.IsNullOrEmpty(id)) return TimeZoneInfo.Utc;
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (Exception) { /* IANA id on Windows / .NET Framework: try the mapping below. */ }
            if (IanaToWindows.TryGetValue(id, out var windowsId))
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(windowsId); }
                catch (Exception) { /* fall through */ }
            }
            return TimeZoneInfo.Utc;
        }

        public bool IsWorkingDay(DateTime localDate)
        {
            if (Is24x7) return true;
            return _days.Contains(localDate.DayOfWeek) && !_model.Holidays.Contains(localDate.Date);
        }

        private TimeSpan DayLength => _model.End - _model.Start;

        public DateTime Add(DateTime startUtc, string isoDuration) => Add(startUtc, IsoDuration.Parse(isoDuration));

        public DateTime Add(DateTime startUtc, IsoDuration d)
        {
            if (Is24x7) return d.AddTo(startUtc, 1);
            var shifted = startUtc.AddYears(d.Years).AddMonths(d.Months);
            return AddWorkingMinutes(shifted, WorkingMinutes(d));
        }

        /// <summary>Length of the working-time part of a duration in this calendar's minutes.</summary>
        public double WorkingMinutes(IsoDuration d)
        {
            if (Is24x7) return (d.AddTo(DateTime.MinValue.AddYears(1), 1) - DateTime.MinValue.AddYears(1)).TotalMinutes;
            var days = d.Weeks * _days.Count + d.Days;
            return days * DayLength.TotalMinutes + d.FractionalTimeMinutes;
        }

        public DateTime AddWorkingMinutes(DateTime startUtc, double minutes)
        {
            if (Is24x7) return startUtc.AddMinutes(minutes);
            if (minutes <= 0) return startUtc;
            var local = ToLocal(startUtc);
            var remaining = minutes;
            for (var guard = 0; guard < 20000; guard++)
            {
                var date = local.Date;
                if (!IsWorkingDay(date)) { local = date.AddDays(1); continue; }
                var dayStart = date + _model.Start;
                var dayEnd = date + _model.End;
                if (local < dayStart) local = dayStart;
                if (local >= dayEnd) { local = date.AddDays(1); continue; }
                var available = (dayEnd - local).TotalMinutes;
                if (remaining <= available) return ToUtc(local.AddMinutes(remaining));
                remaining -= available;
                local = date.AddDays(1);
            }
            throw new InvalidOperationException("Working calendar has no working time within the search window.");
        }

        /// <summary>Working minutes elapsed between two instants (0 when to &lt;= from).</summary>
        public double WorkingMinutesBetween(DateTime fromUtc, DateTime toUtc)
        {
            if (toUtc <= fromUtc) return 0;
            if (Is24x7) return (toUtc - fromUtc).TotalMinutes;
            var a = ToLocal(fromUtc);
            var b = ToLocal(toUtc);
            double total = 0;
            for (var date = a.Date; date <= b.Date; date = date.AddDays(1))
            {
                if (!IsWorkingDay(date)) continue;
                var s = date + _model.Start;
                var e = date + _model.End;
                var from = a > s ? a : s;
                var to = b < e ? b : e;
                if (to > from) total += (to - from).TotalMinutes;
            }
            return total;
        }

        private DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _zone);

        private DateTime ToUtc(DateTime local)
        {
            var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            if (_zone.IsInvalidTime(unspecified)) unspecified = unspecified.AddHours(1);
            return TimeZoneInfo.ConvertTimeToUtc(unspecified, _zone);
        }

        public static WorkingCalendar For(ServiceModel model, string calendarId)
        {
            if (calendarId != null && model.Calendars.TryGetValue(calendarId, out var cal)) return new WorkingCalendar(cal);
            return AlwaysOpen;
        }
    }
}
