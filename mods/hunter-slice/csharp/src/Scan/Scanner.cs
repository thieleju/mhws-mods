using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

namespace HunterSlice;

// the scan thread's loop: reads the game, updates the meter and publishes OverlaySnapshot.Current
sealed class Scanner
{
    const double MapRetrySeconds = 2;
    static readonly string[] RequiredStatics = [
        "Game::PlayerManager", "Game::QuestManager", "Game::NetworkManager",
        "Game::SaveManager", "Game::EnemyManager", "Game::NpcManager",
    ];
    const int MaxPlotPointsOut = 400;
    static readonly string[] PartOrder = ["player", "hud", "monsters", "quest", "party", "meter", "publish"];

    static readonly GameSingleton PlayerManager = new("app.PlayerManager");
    static volatile bool s_mapReloadRequested;
    public static volatile bool DebugRequested;

    public static void RequestMapReload() => s_mapReloadRequested = true;

    public string Status = "starting";
    public string Message = "Starting...";
    public string Warning;
    public string UnsupportedVersion;
    public string GameVersion;
    public List<AddressMap> Maps = [];

    readonly string _mapsDir = Path.Combine(Plugin.DataDir, "maps");
    readonly List<string> _mapReport = [];
    readonly Dictionary<string, double> _parts = [];
    readonly Stopwatch _clock = Stopwatch.StartNew();
    double _scanMs = -1;
    long _readsPerScan;
    string _lastError;
    bool _mapsLoaded;
    string _mapOverrideSeen;
    double _nextMapAttempt;
    double _nextDebug;
    DebugInfo _debug;
    bool _measuring;
    int _plotVersion = -1;
    readonly Dictionary<ulong, float[]> _plots = [];
    bool _wasEnabled = true;
    long _published;
    string _loggedStatus;

    public Scanner()
    {
        var module = Process.GetCurrentProcess().MainModule;
        Mem.Base = (ulong)(long)module.BaseAddress;
        Mem.ImageSize = (ulong)module.ModuleMemorySize;
        var info = module.FileVersionInfo;
        GameVersion = string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}.{3}",
            info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);

        Party.OnStageUpdate = () =>
        {
            QuestState.HandleStageUpdate();
            Meter.HandleStageUpdate();
        };
        Party.OnMemberJoin = Meter.HandleMemberJoin;
        Party.OnMemberLeave = Meter.HandleMemberLeave;
        Party.OnDamageDealt = Meter.HandleDamageDealt;
        QuestState.OnQuestStart = Meter.HandleQuestStart;
        QuestState.OnQuestEnd = Meter.HandleQuestEnd;
        QuestState.OnTimeElapsedChange = Meter.HandleTimeElapsedChange;
    }

    double Now => _clock.Elapsed.TotalSeconds;

    static void ResetGame()
    {
        Party.Reset();
        QuestState.Reset();
        TargetKeys.ClearQuestTargets();
        TargetKeys.ClearMonsters();
        Meter.Reset();
        Crypto.Reset();
    }

    bool ValidateMap(AddressMap map)
    {
        var report = new List<string>();
        foreach (string name in RequiredStatics)
        {
            ulong value = Mem.StaticOf(map, name);
            if (value == 0) return false;
            report.Add(string.Format("{0} -> 0x{1:X}", name, value));
        }
        ulong playerManager = PlayerManager.Get();
        if (playerManager == 0) return false;
        if (playerManager != Mem.StaticOf(map, "Game::PlayerManager")) return false;
        _mapReport.Clear();
        _mapReport.AddRange(report);
        return true;
    }

    AddressMap FindMap(string file) => Maps.Find(map => map.File == file);

    void SelectMap()
    {
        Message = null;
        Warning = null;
        AddressMap map;
        if (!string.IsNullOrEmpty(Config.MapOverride))
        {
            map = FindMap(Config.MapOverride);
            if (map == null)
            {
                SetNoMap("error", "Forced map " + Config.MapOverride + " is not in reframework/data/hunter_slice/maps");
                return;
            }
            if (map.VersionText != GameVersion) Warning = "Forced map v" + map.VersionText + " on game v" + GameVersion;
        }
        else
        {
            map = FindMap("MonsterHunterWilds." + GameVersion + ".map");
            if (map == null)
            {
                UnsupportedVersion = GameVersion;
                SetNoMap("unsupported", "Unsupported game version " + GameVersion + ": no address map for it.");
                Log.Once("unsupported:" + GameVersion, "no address map for game version " + GameVersion
                    + " (copy MonsterHunterWilds." + GameVersion + ".map from HunterPie's Address folder)");
                return;
            }
        }
        UnsupportedVersion = null;
        if (!ValidateMap(map))
        {
            SetNoMap("waiting", "Waiting for the game to load (" + map.File + " pointers not resolved yet)");
            return;
        }
        if (AddressMap.Active != map)
        {
            ResetGame();
            AddressMap.Active = map;
            Log.Info("game version " + GameVersion + ", using address map " + map.File);
        }
        Status = "ok";
    }

    void SetNoMap(string status, string message)
    {
        if (AddressMap.Active != null) ResetGame();
        AddressMap.Active = null;
        Status = status;
        Message = message;
    }

    // timings are only taken while the debug info is open
    void Timed(string name, Action action)
    {
        if (!_measuring)
        {
            action();
            return;
        }
        long start = Stopwatch.GetTimestamp();
        action();
        _parts[name] = Average(_parts.GetValueOrDefault(name, -1), Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    static double Average(double old, double sample) => old < 0 ? sample : old * 0.9 + sample * 0.1;

    void Scan()
    {
        Mem.ReadCount = 0;
        Timed("player", () =>
        {
            Party.ScanBasic();
            Party.ScanStage();
            Party.ScanWeapon();
        });
        Timed("hud", QuestState.ScanHud);
        Timed("monsters", QuestState.ScanMonsters);
        Timed("quest", QuestState.ScanQuest);
        Timed("party", Party.ScanParty);
        Timed("meter", Meter.Update);
        Timed("combat", Meter.UpdateCombat);
        _readsPerScan = Mem.ReadCount;
    }

    public double Tick()
    {
        Config.SaveIfChanged(Plugin.ConfigPath);
        Log.DebugEnabled = Config.DebugLogs;

        if (!_mapsLoaded || s_mapReloadRequested)
        {
            _mapsLoaded = true;
            s_mapReloadRequested = false;
            Maps = AddressMap.LoadAll(_mapsDir);
            _nextMapAttempt = 0;
            if (AddressMap.Active != null) AddressMap.Active = FindMap(AddressMap.Active.File);
        }
        if (Config.MapOverride != _mapOverrideSeen)
        {
            _mapOverrideSeen = Config.MapOverride;
            _nextMapAttempt = 0;
            if (AddressMap.Active != null) SetNoMap("waiting", "Switching address map...");
        }

        if (!Config.Enabled)
        {
            if (_wasEnabled)
            {
                _wasEnabled = false;
                ResetGame();
            }
            Status = "disabled";
            Timed("publish", Publish);
            return 0.5;
        }
        // the map stays loaded while disabled, so SelectMap will not set the status again
        if (!_wasEnabled && AddressMap.Active != null) Status = "ok";
        _wasEnabled = true;

        if (AddressMap.Active == null && Now >= _nextMapAttempt)
        {
            _nextMapAttempt = Now + MapRetrySeconds;
            try
            {
                SelectMap();
            }
            catch (Exception e)
            {
                SetNoMap("error", "map selection failed: " + e.Message);
            }
        }

        if (DebugRequested != _measuring)
        {
            _measuring = DebugRequested;
            _parts.Clear();
            _scanMs = -1;
            _debug = null;
            _nextDebug = 0;
        }
        if (AddressMap.Active != null)
        {
            long start = Stopwatch.GetTimestamp();
            try
            {
                Scan();
            }
            catch (Exception e)
            {
                _lastError = e.GetType().Name + ": " + e.Message;
                Log.Once("scan:" + _lastError, "scan error: " + _lastError + "\n" + e.StackTrace);
            }
            if (_measuring) _scanMs = Average(_scanMs, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        Timed("publish", Publish);
        return Config.ScanInterval;
    }

    void Publish()
    {
        var view = Meter.Current;
        if (Meter.PlotVersion != _plotVersion)
        {
            _plotVersion = Meter.PlotVersion;
            _plots.Clear();
            foreach (var p in view.Players) _plots[p.Id] = ThinPlot(p);
        }
        if (_measuring && Now >= _nextDebug)
        {
            _nextDebug = Now + 1;
            _debug = BuildDebug();
        }
        var players = new OverlayPlayer[view.Players.Count];
        for (int i = 0; i < players.Length; i++)
        {
            var p = view.Players[i];
            var m = p.Member;
            players[i] = new OverlayPlayer
            {
                Name = p.Name ?? "",
                Damage = p.Damage,
                Dps = p.Dps,
                Percentage = p.Percentage,
                IsIncreasing = p.IsIncreasing,
                Weapon = p.Weapon,
                HunterRank = p.HunterRank,
                IsUser = p.IsUser,
                IsNpc = p.IsNpc,
                ColorIndex = p.ColorIndex,
                Affinity = m?.Affinity is float affinity && float.IsFinite(affinity) ? affinity : null,
                RawAttack = m?.RawAttack is float raw && float.IsFinite(raw) ? raw : null,
                ElementalAttack = m?.ElementalAttack is double element && double.IsFinite(element) ? element : null,
                Plot = _plots.TryGetValue(p.Id, out var plot) ? plot : [],
            };
        }
        if (Status != _loggedStatus)
        {
            _loggedStatus = Status;
            Log.Info("status " + Status + (string.IsNullOrEmpty(Message) ? "" : ": " + Message));
        }
        OverlaySnapshot.Current = new OverlaySnapshot
        {
            Sequence = ++_published,
            Status = Status,
            Message = Message ?? "",
            Warning = Warning ?? "",
            UnsupportedVersion = UnsupportedVersion ?? "",
            Maps = [.. Maps.Select(map => (map.File, map.VersionText))],
            InHuntingZone = Party.InHuntingZone,
            HudOpen = QuestState.IsHudOpen,
            InQuest = QuestState.Quest != null,
            ShowingResult = Meter.ShowingResult,
            TimeElapsed = Math.Floor(view.TimeElapsed),
            Deaths = view.Deaths,
            MaxDeaths = view.MaxDeaths,
            MaxPlotValue = view.MaxPlotValue,
            Players = players,
            Debug = _debug,
        };
    }

    static float[] ThinPlot(MeterPlayer p)
    {
        int count = p.PlotX.Count;
        if (count == 0) return [];
        var points = new List<float>(Math.Min(count, MaxPlotPointsOut + 1) * 2);
        double first = p.PlotX[0], span = p.PlotX[count - 1] - first;
        double bin = span > 0 ? span / MaxPlotPointsOut : double.PositiveInfinity;
        double next = double.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            double x = p.PlotX[i];
            if (x < next && i != count - 1) continue;
            next = x + bin;
            double y = p.PlotY[i];
            points.Add((float)x);
            points.Add(double.IsFinite(y) ? (float)y : 0);
        }
        return [.. points];
    }

    DebugInfo BuildDebug()
    {
        var ci = CultureInfo.InvariantCulture;
        string F(double? value, string format = "F1") => value?.ToString(format, ci) ?? "-";
        var quest = QuestState.Quest;
        var game = new List<(string, string, int)>
        {
            ("Game version", GameVersion, 0),
            ("Address map", AddressMap.Active?.File ?? "none", AddressMap.Active == null ? 2 : 0),
            ("Player", string.Format(ci, "{0}  HR {1}  at 0x{2:X}", Party.Name, Party.HighRank, Party.Address), 0),
            ("Stage", string.Format(ci, "{0}  hunting zone: {1}  game menu open: {2}", Party.StageId, Party.InHuntingZone, QuestState.IsHudOpen), 0),
            ("Quest", quest == null ? "none" : string.Format(ci, "{0}  {1}  carts {2}/{3}  {4:F0} s left",
                quest.Id, quest.Status, quest.Deaths, quest.MaxDeaths, quest.TimeLeft), 0),
            ("Time elapsed", F(QuestState.TimeElapsed, "F2") + " s", 0),
            ("Quest targets", TargetKeys.DescribeQuest(), 0),
            ("Monsters", TargetKeys.DescribeMonsters(), 0),
            ("Combat", Meter.DescribeCombat(), HitTracker.Active || !Config.TrackCombat ? 0 : 1),
        };
        if (Party.RemoteProbe != "") game.Add(("Remote read", Party.RemoteProbe, 1));
        if (Mem.Failure != null) game.Add(("Failed static", Mem.Failure, 1));
        if (_lastError != null) game.Add(("Last error", _lastError, 2));

        var party = new List<string[]>();
        foreach (var m in Party.Members.Values)
        {
            party.Add([
                m.Name, m.HunterRank.ToString(ci),
                m.IsNpc ? "" : F(m.RawAttack), m.IsNpc ? "" : F(m.ElementalAttack), m.IsNpc ? "" : F(m.Affinity),
                F(m.RawDamage), m.DamageSource ?? "", m.SyncedStatus ?? "",
                string.Format(ci, "{0}/{1}  {2:X}", m.Index, m.QuestIndex, m.Id),
            ]);
        }
        var meter = new List<string[]>();
        foreach (var p in Meter.Members)
        {
            meter.Add([p.Name, F(p.JoinedAt), F(p.FirstHitAt), F(p.Dps, "F2")]);
        }
        var parts = new (string, double)[PartOrder.Length];
        for (int i = 0; i < parts.Length; i++) parts[i] = (PartOrder[i], _parts.GetValueOrDefault(PartOrder[i], -1));

        return new DebugInfo
        {
            Game = [.. game],
            MapReport = [.. _mapReport],
            Party = [.. party],
            Meter = [.. meter],
            ScanMs = _scanMs,
            Reads = _readsPerScan,
            Parts = parts,
        };
    }
}
