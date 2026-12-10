namespace Vsd.Infrastructure.Persistence;

/// <summary>Monotonic, time-based ordering key. Used instead of ordering by DateTimeOffset, which SQLite cannot translate.</summary>
internal static class Sequence
{
    private static long _last;

    public static long Next()
    {
        var now = DateTimeOffset.UtcNow.UtcTicks;
        while (true)
        {
            var last = Interlocked.Read(ref _last);
            var next = Math.Max(now, last + 1);
            if (Interlocked.CompareExchange(ref _last, next, last) == last) return next;
        }
    }
}
