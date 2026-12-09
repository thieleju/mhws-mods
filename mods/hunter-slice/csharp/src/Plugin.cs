using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace HunterSlice;

static class Plugin
{
    public static readonly string GameDir = Path.GetDirectoryName(Environment.ProcessPath);
    public static readonly string ReframeworkDir = Path.Combine(GameDir, "reframework");
    public static readonly string DataDir = Path.Combine(ReframeworkDir, "data", "hunter_slice");
    public static readonly string ConfigPath = Path.Combine(DataDir, "config.json");
    public static readonly string HistoryDir = Path.Combine(DataDir, "history");

    static bool s_renderFailed;

    public static void Start()
    {
        Config.Load(ConfigPath);
        var worker = new Thread(WorkerLoop)
        {
            Name = "hunter_slice scan",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
        };
        worker.Start();
        Log.Info("loaded, scan thread started");
    }

    public static void Render()
    {
        if (!Host.IsDrawingUI) Backend.DebugRequested = false;
        try
        {
            if (!s_renderFailed) Overlay.Render(Frame.Current);
        }
        catch (Exception e)
        {
            s_renderFailed = true;
            Overlay.Error = e.GetType().Name + ": " + e.Message;
            Log.Info("overlay disabled after an error: " + e);
        }
        try
        {
            HistoryWindow.Render();
        }
        catch (Exception e)
        {
            HistoryWindow.Open = false;
            Log.Once("history:" + e.Message, "hunt history error: " + e);
        }
    }

    public static void DrawUI()
    {
        try
        {
            Settings.Draw(Frame.Current);
        }
        catch (Exception e)
        {
            Log.Once("settings:" + e.Message, "settings error: " + e);
        }
    }

    static void WorkerLoop()
    {
        History.Load(HistoryDir, Path.Combine(DataDir, "history.jsonl"));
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
        while (true)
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
            Thread.Sleep(TimeSpan.FromSeconds(wait));
        }
    }
}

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
