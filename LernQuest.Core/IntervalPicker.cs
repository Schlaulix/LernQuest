namespace LernQuest.Core;

public static class IntervalPicker
{
    public static TimeSpan Next(int minMinutes, int maxMinutes, Random random)
    {
        var min = Math.Max(1, Math.Min(minMinutes, maxMinutes));
        var max = Math.Max(min, Math.Max(minMinutes, maxMinutes));
        return TimeSpan.FromSeconds(random.Next(min * 60, max * 60 + 1));
    }
}
