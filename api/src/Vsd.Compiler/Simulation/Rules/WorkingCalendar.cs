#nullable enable
using System;
using System.Collections.Generic;

namespace Vsd.Compiler.Simulation.Rules
{
    /// <summary>
    /// Working-time arithmetic for SLA due dates and timers. All times are wall-clock times in the
    /// calendar's own time zone (callers convert). Semantics:
    /// <list type="bullet">
    /// <item>Y and M: calendar arithmetic, then rolled forward to the next working moment.</item>
    /// <item>W and D: working days (a week = as many working days as the calendar has per week); time of day is kept.</item>
    /// <item>H, M, S: working time inside working hours, spilling over to following working days.</item>
    /// </list>
    /// A start outside working time is first moved to the next working moment.
    /// </summary>
    public sealed class WorkingCalendar
    {
        private readonly HashSet<DayOfWeek> _days;
        private readonly HashSet<DateTime> _holidays;

        public TimeSpan DayStart { get; private set; }
        public TimeSpan DayEnd { get; private set; }
        public bool IsAlwaysOn { get; private set; }

        public WorkingCalendar(IEnumerable<DayOfWeek> workingDays, TimeSpan dayStart, TimeSpan dayEnd, IEnumerable<DateTime>? holidays)
        {
            _days = new HashSet<DayOfWeek>(workingDays);
            _holidays = new HashSet<DateTime>();
            if (holidays != null) foreach (var h in holidays) _holidays.Add(h.Date);
            if (_days.Count == 0) { foreach (DayOfWeek d in Enum.GetValues(typeof(DayOfWeek))) _days.Add(d); }
            if (dayEnd <= dayStart) { dayStart = TimeSpan.Zero; dayEnd = TimeSpan.FromHours(24); }
            DayStart = dayStart;
            DayEnd = dayEnd;
            IsAlwaysOn = _days.Count == 7 && _holidays.Count == 0 && dayStart == TimeSpan.Zero && dayEnd == TimeSpan.FromHours(24);
        }

        /// <summary>24/7 calendar: plain clock arithmetic.</summary>
        public static WorkingCalendar AlwaysOn()
        {
            return new WorkingCalendar((DayOfWeek[])Enum.GetValues(typeof(DayOfWeek)), TimeSpan.Zero, TimeSpan.FromHours(24), null);
        }

        public bool IsHoliday(DateTime date) => _holidays.Contains(date.Date);

        public bool IsWorkingDay(DateTime date) => _days.Contains(date.DayOfWeek) && !_holidays.Contains(date.Date);

        public bool IsWorkingTime(DateTime t) =>
            IsWorkingDay(t) && t.TimeOfDay >= DayStart && t.TimeOfDay < DayEnd;

        /// <summary>The same moment if it is working time, otherwise the start of the next working period.</summary>
        public DateTime NextWorkingMoment(DateTime t)
        {
            if (IsWorkingDay(t))
            {
                if (t.TimeOfDay < DayStart) return t.Date + DayStart;
                if (t.TimeOfDay < DayEnd) return t;
            }
            var d = t.Date.AddDays(1);
            for (var guard = 0; guard < 3660 && !IsWorkingDay(d); guard++) d = d.AddDays(1);
            return d + DayStart;
        }

        public DateTime Add(DateTime start, IsoDuration duration)
        {
            if (duration.Negative) throw new RuleException("Negative durations are not supported on working calendars.");
            if (IsAlwaysOn) return duration.AddTo(start);
            var t = start;
            if (duration.Years != 0 || duration.Months != 0) t = t.AddYears(duration.Years).AddMonths(duration.Months);
            t = NextWorkingMoment(t);
            var workingDays = duration.Weeks * _days.Count + duration.Days;
            if (workingDays > 0)
            {
                var tod = t.TimeOfDay;
                var d = t.Date;
                for (var i = 0; i < workingDays; i++)
                {
                    d = d.AddDays(1);
                    for (var guard = 0; guard < 3660 && !IsWorkingDay(d); guard++) d = d.AddDays(1);
                }
                t = d + tod;
            }
            return duration.Time > TimeSpan.Zero ? AddWorkingTime(t, duration.Time) : t;
        }

        /// <summary>Adds working time (hours/minutes) inside working hours.</summary>
        public DateTime AddWorkingTime(DateTime start, TimeSpan amount)
        {
            if (IsAlwaysOn) return start + amount;
            var t = NextWorkingMoment(start);
            var remaining = amount;
            for (var guard = 0; guard < 100000; guard++)
            {
                var endOfDay = t.Date + DayEnd;
                var available = endOfDay - t;
                if (remaining <= available) return t + remaining;
                remaining -= available;
                t = NextWorkingMoment(endOfDay);
            }
            throw new RuleException("Working time could not be added (calendar has no working time).");
        }

        /// <summary>Working time elapsed between two moments (zero when b &lt;= a).</summary>
        public TimeSpan WorkingTimeBetween(DateTime a, DateTime b)
        {
            if (b <= a) return TimeSpan.Zero;
            if (IsAlwaysOn) return b - a;
            var total = TimeSpan.Zero;
            for (var d = a.Date; d <= b.Date; d = d.AddDays(1))
            {
                if (!IsWorkingDay(d)) continue;
                var from = d + DayStart;
                var to = d + DayEnd;
                if (a > from) from = a;
                if (b < to) to = b;
                if (to > from) total += to - from;
            }
            return total;
        }

        /// <summary>Length of one working day; used to express working time as days in traces.</summary>
        public TimeSpan WorkingDayLength => DayEnd - DayStart;
    }
}
