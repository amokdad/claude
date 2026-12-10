#nullable enable
using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Vsd.Compiler.Simulation.Rules
{
    /// <summary>ISO 8601 duration (P1Y2M3W4DT5H6M7S). Calendar parts (Y, M, W, D) are kept apart from the clock part.</summary>
    public sealed class IsoDuration
    {
        private static readonly Regex Pattern = new Regex(
            @"^(-)?P(?:(\d+)Y)?(?:(\d+)M)?(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+(?:\.\d+)?)S)?)?$",
            RegexOptions.CultureInvariant);

        public int Years { get; private set; }
        public int Months { get; private set; }
        public int Weeks { get; private set; }
        public int Days { get; private set; }
        public TimeSpan Time { get; private set; }
        public bool Negative { get; private set; }
        public string Text { get; private set; } = "";

        public bool IsZero => Years == 0 && Months == 0 && Weeks == 0 && Days == 0 && Time == TimeSpan.Zero;

        public static bool TryParse(string? text, out IsoDuration duration)
        {
            duration = new IsoDuration();
            if (string.IsNullOrWhiteSpace(text)) return false;
            var m = Pattern.Match(text!.Trim());
            if (!m.Success || text.Trim() == "P" || text.Trim().EndsWith("T", StringComparison.Ordinal)) return false;
            duration.Negative = m.Groups[1].Success;
            duration.Years = Int(m, 2);
            duration.Months = Int(m, 3);
            duration.Weeks = Int(m, 4);
            duration.Days = Int(m, 5);
            var seconds = m.Groups[8].Success ? double.Parse(m.Groups[8].Value, CultureInfo.InvariantCulture) : 0;
            duration.Time = new TimeSpan(Int(m, 6), Int(m, 7), 0) + TimeSpan.FromSeconds(seconds);
            duration.Text = text.Trim();
            return true;
        }

        public static IsoDuration Parse(string text)
        {
            IsoDuration d;
            if (!TryParse(text, out d)) throw new RuleException("Invalid ISO 8601 duration '" + text + "'.");
            return d;
        }

        public static IsoDuration FromTime(TimeSpan time)
        {
            var d = new IsoDuration { Time = time < TimeSpan.Zero ? time.Negate() : time, Negative = time < TimeSpan.Zero };
            d.Text = (d.Negative ? "-" : "") + "PT" + Math.Round(d.Time.TotalMinutes).ToString(CultureInfo.InvariantCulture) + "M";
            return d;
        }

        /// <summary>Plain calendar arithmetic (no working calendar).</summary>
        public DateTime AddTo(DateTime start)
        {
            var sign = Negative ? -1 : 1;
            return start.AddYears(sign * Years).AddMonths(sign * Months).AddDays(sign * (Weeks * 7 + Days)).Add(Negative ? Time.Negate() : Time);
        }

        /// <summary>Approximate length; used only for percentages and ordering, never for due dates.</summary>
        public TimeSpan Approximate()
        {
            var t = TimeSpan.FromDays(Years * 365 + Months * 30 + Weeks * 7 + Days) + Time;
            return Negative ? t.Negate() : t;
        }

        public override string ToString() => Text;

        private static int Int(Match m, int group) =>
            m.Groups[group].Success ? int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture) : 0;
    }
}
