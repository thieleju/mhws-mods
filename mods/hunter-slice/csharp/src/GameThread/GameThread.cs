using System.Diagnostics;

namespace HunterSlice;

// work that has to call into the game, run from REFramework's BeginRendering callback
static unsafe class GameThread
{
    static readonly Stopwatch s_clock = Stopwatch.StartNew();

    public static void Frame()
    {
        if (!Sdk.Ready) return;
        double now = s_clock.Elapsed.TotalSeconds;
        HitTracker.Sync(Config.Enabled && Config.TrackCombat && AddressMap.Active != null);
        if (HitTracker.Active)
        {
            HitTracker.ResolveOwner(now);
            HitTracker.Frame();
        }
        QuestNames.Frame(now);
        GameTexts.Frame(now);
    }
}
