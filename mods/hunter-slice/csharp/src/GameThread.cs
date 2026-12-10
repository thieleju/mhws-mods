using System.Diagnostics;
using System.Text;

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
        MotionNames.Frame();
    }

    public static string Message(byte* guid)
    {
        nint method = Sdk.CachedMethod("via.gui.message", "get(System.Guid)");
        if (method == 0) return null;
        ulong text = Sdk.Invoke(method, 0, [(nint)guid]) ?? 0;
        return CleanText(Sdk.ManagedString(text));
    }

    public static string CleanText(string text)
    {
        if (text == null) return null;
        var sb = new StringBuilder(text.Length);
        bool tag = false, space = false;
        foreach (char c in text)
        {
            if (c == '<') tag = true;
            else if (c == '>' && tag) tag = false;
            else if (!tag)
            {
                if (char.IsWhiteSpace(c)) space = sb.Length > 0;
                else
                {
                    if (space) sb.Append(' ');
                    space = false;
                    sb.Append(c);
                }
            }
        }
        string result = sb.ToString();
        return result.Contains("#Rejected#") ? "" : result;
    }
}
