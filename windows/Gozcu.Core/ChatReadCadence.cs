namespace Gozcu.Core;

/// <summary>Foreground monitoring falls back to polling when an accessibility provider omits events.</summary>
public static class ChatReadCadence
{
    public static int NextDelay(bool active, bool unchanged, long elapsedMilliseconds, int activeDelay, int quietDelay)
    {
        if (!active) return 1500;
        var interval = unchanged ? quietDelay : activeDelay;
        // Use at most a third of the worker's time for repeated slow reads in the absence of events.
        var recovery = Math.Clamp(elapsedMilliseconds, 0, 1000) * 2;
        return (int)Math.Max(interval, recovery);
    }
}
