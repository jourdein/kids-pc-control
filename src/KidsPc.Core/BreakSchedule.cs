namespace KidsPc.Core;

/// <summary>Turns the weekly breaks into actual periods of time around a given moment.</summary>
internal static class BreakSchedule
{
    internal readonly record struct Block(DateTimeOffset Start, DateTimeOffset End);

    // A schedule with any gap has one every week, so a block can only run this long if it has none.
    private static readonly TimeSpan LongestEndingBlock = TimeSpan.FromDays(8);

    internal static bool NeverEnds(Block block, DateTimeOffset now) => block.End - now > LongestEndingBlock;

    /// <summary>
    /// Breaks from a week before now to two weeks after, in order, with overlapping and touching
    /// breaks joined. Times carry the schedule's time zone offset.
    /// </summary>
    internal static List<Block> Blocks(Settings s, DateTimeOffset now)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(s.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

        var breaks = new List<Block>();
        for (var offset = -8; offset <= 16; offset++)
        {
            var date = today.AddDays(offset);
            foreach (var b in s.Breaks.Where(b => b.Day == date.DayOfWeek))
            {
                var endDate = b.End < b.Start ? date.AddDays(1) : date;
                var start = ToInstant(date.ToDateTime(b.Start), zone, isEnd: false);
                var end = ToInstant(endDate.ToDateTime(b.End), zone, isEnd: true);
                if (start < end)
                    breaks.Add(new(start, end));
            }
        }

        var blocks = new List<Block>();
        foreach (var next in breaks.OrderBy(b => b.Start))
        {
            if (blocks.Count > 0 && next.Start <= blocks[^1].End)
            {
                if (next.End > blocks[^1].End)
                    blocks[^1] = blocks[^1] with { End = next.End };
            }
            else
            {
                blocks.Add(next);
            }
        }
        return blocks;
    }

    /// <summary>
    /// A time the clocks skip becomes the moment they jump. A time they repeat becomes its first
    /// occurrence for a start and its second for an end, so the break covers both.
    /// </summary>
    private static DateTimeOffset ToInstant(DateTime local, TimeZoneInfo zone, bool isEnd)
    {
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(1);

        var offset = zone.GetUtcOffset(local);
        if (zone.IsAmbiguousTime(local))
        {
            var offsets = zone.GetAmbiguousTimeOffsets(local);
            offset = isEnd ? offsets.Min() : offsets.Max();
        }
        return TimeZoneInfo.ConvertTime(new DateTimeOffset(local, offset), zone);
    }
}
