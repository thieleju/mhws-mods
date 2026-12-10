using System.Collections.Generic;

namespace HunterSlice;

static class Log
{
    static readonly HashSet<string> s_once = [];
    public static bool DebugEnabled;

    public static void Info(string message) => Host.Log("[HunterSlice] " + message);

    public static void Debug(string message)
    {
        if (DebugEnabled) Host.Log("[HunterSlice] [debug] " + message);
    }

    public static void Once(string key, string message)
    {
        lock (s_once)
        {
            if (!s_once.Add(key)) return;
        }
        Info(message);
    }
}
