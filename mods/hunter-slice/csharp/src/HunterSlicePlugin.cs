using System;
using System.Collections.Generic;
using System.Threading;
using REFrameworkNET;
using REFrameworkNET.Attributes;

namespace HunterSlice;

public class HunterSlicePlugin
{
    static Thread s_worker;
    static CancellationTokenSource s_cancel;

    [PluginEntryPoint]
    public static void Main()
    {
        s_cancel = new CancellationTokenSource();
        var token = s_cancel.Token;
        s_worker = new Thread(() => WorkerLoop(token))
        {
            Name = "hunter_slice scan",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
        };
        s_worker.Start();
        Log.Info("C# backend loaded, scan thread started");
    }

    [PluginExitPoint]
    public static void OnUnload()
    {
        s_cancel?.Cancel();
        s_worker?.Join(2000);
        s_worker = null;
        s_cancel = null;
        AddressMap.Active = null;
        Log.Info("C# backend unloaded");
    }

    static void WorkerLoop(CancellationToken token)
    {
        Backend backend;
        try
        {
            backend = new Backend();
        }
        catch (Exception e)
        {
            Log.Info("backend start failed: " + e);
            return;
        }
        while (!token.IsCancellationRequested)
        {
            double wait;
            try
            {
                wait = backend.Tick();
            }
            catch (Exception e)
            {
                Log.Once("tick:" + e.Message, "tick error: " + e);
                wait = 1;
            }
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(wait));
        }
        API.LocalFrameGC();
    }
}

static class Log
{
    static readonly HashSet<string> s_once = [];
    public static bool DebugEnabled;

    public static void Info(string message) => API.LogInfo("[HunterSlice] " + message);

    public static void Debug(string message)
    {
        if (DebugEnabled) API.LogInfo("[HunterSlice] [debug] " + message);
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
