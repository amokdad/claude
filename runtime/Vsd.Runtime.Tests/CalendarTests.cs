using System;
using Vsd.Runtime.Engine.Calendar;
using Vsd.Runtime.Tests.Fakes;

namespace Vsd.Runtime.Tests
{
    public class CalendarTests
    {
        // uaeGov: Asia/Dubai (UTC+4), Mon–Fri 07:30–15:30, holidays 2026-12-02 and 2026-12-03.
        private static readonly WorkingCalendar Uae = WorkingCalendar.For(Samples.TradeLicense(), "uaeGov");

        private static DateTime Dubai(int month, int day, int hour, int minute = 0) =>
            new DateTime(2026, month, day, hour, minute, 0, DateTimeKind.Utc).AddHours(-4);

        [Fact]
        public void Days_count_working_days_and_keep_the_time_of_day()
        {
            // Monday 7 Dec 10:00 + 3 working days = Thursday 10 Dec 10:00
            Assert.Equal(Dubai(12, 10, 10), Uae.Add(Dubai(12, 7, 10), "P3D"));
            // Thursday 10 Dec 10:00 + 2 working days skips the weekend = Monday 14 Dec 10:00
            Assert.Equal(Dubai(12, 14, 10), Uae.Add(Dubai(12, 10, 10), "P2D"));
        }

        [Fact]
        public void Holidays_are_skipped()
        {
            // Tuesday 1 Dec 10:00 + 1 working day: Wed 2 and Thu 3 are holidays → Friday 4 Dec 10:00
            Assert.Equal(Dubai(12, 4, 10), Uae.Add(Dubai(12, 1, 10), "P1D"));
        }

        [Fact]
        public void Hours_roll_over_the_end_of_the_working_day()
        {
            // Monday 14:00 + 4 working hours = 1.5h Monday + 2.5h Tuesday → Tuesday 10:00
            Assert.Equal(Dubai(12, 8, 10), Uae.Add(Dubai(12, 7, 14), "PT4H"));
            // Starting before opening counts from 07:30
            Assert.Equal(Dubai(12, 7, 9, 30), Uae.Add(Dubai(12, 7, 6), "PT2H"));
            // Starting on Saturday counts from Monday 07:30
            Assert.Equal(Dubai(12, 7, 8, 30), Uae.Add(Dubai(12, 5, 12), "PT1H"));
        }

        [Fact]
        public void Working_minutes_between_two_instants()
        {
            // Friday 14:30 → Monday 08:30 = 1h Friday + 1h Monday
            Assert.Equal(120, Uae.WorkingMinutesBetween(Dubai(12, 4, 14, 30), Dubai(12, 7, 8, 30)));
            Assert.Equal(0, Uae.WorkingMinutesBetween(Dubai(12, 7, 9), Dubai(12, 7, 8)));
        }

        [Fact]
        public void Without_a_calendar_durations_are_plain_time()
        {
            var start = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
            Assert.Equal(start.AddDays(14), WorkingCalendar.AlwaysOpen.Add(start, "P14D"));
            Assert.Equal(start.AddMonths(1).AddHours(2), WorkingCalendar.AlwaysOpen.Add(start, "P1MT2H"));
        }

        [Fact]
        public void Iso_durations_parse_and_reject_garbage()
        {
            Assert.True(IsoDuration.TryParse("P1Y2M3W4DT5H6M7S", out var d));
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7 }, new[] { d.Years, d.Months, d.Weeks, d.Days, d.Hours, d.Minutes, d.Seconds });
            Assert.False(IsoDuration.TryParse("P", out _));
            Assert.False(IsoDuration.TryParse("5D", out _));
            Assert.False(IsoDuration.TryParse("PT", out _));
        }

        [Fact]
        public void Iana_zone_resolves()
        {
            Assert.Equal(TimeSpan.FromHours(4), WorkingCalendar.ResolveZone("Asia/Dubai").BaseUtcOffset);
            Assert.Equal(TimeSpan.Zero, WorkingCalendar.ResolveZone("Not/AZone").BaseUtcOffset);
        }
    }
}
