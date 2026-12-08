using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using REFrameworkNET;

namespace HunterSlice;

sealed class Backend
{
    const double MapRetrySeconds = 2;
    static readonly string[] RequiredStatics = [
        "Game::PlayerManager", "Game::QuestManager", "Game::NetworkManager",
        "Game::SaveManager", "Game::EnemyManager", "Game::NpcManager",
    ];
    static readonly string[] PartOrder = ["player", "hud", "monsters", "quest", "party", "meter", "write"];

    public string Status = "starting";
    public string Message = "Starting...";
    public string Warning;
    public string UnsupportedVersion;
    public string GameVersion;
    public List<AddressMap> Maps = [];

    readonly string _dataDir;
    readonly string _liveDir;
    readonly List<string> _mapReport = [];
    readonly Dictionary<string, double> _parts = [];
    readonly Stopwatch _clock = Stopwatch.StartNew();
    double _scanMs;
    long _readsPerScan;
    string _lastError;
    long _mapReloadSeen = -1;
    string _mapOverrideSeen;
    double _nextMapAttempt;
    double _nextDebugWrite;
    bool _wasEnabled = true;

    public Backend()
    {
        var module = Process.GetCurrentProcess().MainModule;
        Mem.Base = (ulong)(long)module.BaseAddress;
        Mem.ImageSize = (ulong)module.ModuleMemorySize;
        var info = module.FileVersionInfo;
        GameVersion = string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}.{3}",
            info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
        _dataDir = Path.Combine(Path.GetDirectoryName(module.FileName), "reframework", "data", "hunter_slice");
        _liveDir = Path.Combine(_dataDir, "live");
        Directory.CreateDirectory(_liveDir);

        Player.OnStageUpdate = () =>
        {
            GameState.HandleStageUpdate();
            Meter.HandleStageUpdate();
        };
        Player.OnMemberJoin = Meter.HandleMemberJoin;
        Player.OnMemberLeave = Meter.HandleMemberLeave;
        Player.OnDamageDealt = Meter.HandleDamageDealt;
        GameState.OnQuestStart = Meter.HandleQuestStart;
        GameState.OnQuestEnd = Meter.HandleQuestEnd;
        GameState.OnTimeElapsedChange = Meter.HandleTimeElapsedChange;
    }

    double Now => _clock.Elapsed.TotalSeconds;

    static void ResetGame()
    {
        Player.Reset();
        GameState.Reset();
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
        var playerManager = API.GetManagedSingleton("app.PlayerManager");
        API.LocalFrameGC();
        if (playerManager == null) return false; // game still starting
        if (playerManager.GetAddress() != Mem.StaticOf(map, "Game::PlayerManager")) return false;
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

    void Timed(string name, Action action)
    {
        long start = Stopwatch.GetTimestamp();
        action();
        double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        _parts[name] = _parts.TryGetValue(name, out double old) ? old * 0.9 + ms * 0.1 : ms;
    }

    void Scan()
    {
        Mem.ReadCount = 0;
        Timed("player", () =>
        {
            Player.ScanBasic();
            Player.ScanStage();
            Player.ScanWeapon();
        });
        Timed("hud", GameState.ScanHud);
        Timed("monsters", GameState.ScanMonsters);
        Timed("quest", GameState.ScanQuest);
        Timed("party", Player.ScanParty);
        Timed("meter", Meter.Update);
        _readsPerScan = Mem.ReadCount;
    }

    public double Tick()
    {
        if (Config.Refresh(Path.Combine(_dataDir, "config.json"))) Bridge.ForcePlotWrite();

        if (Maps.Count == 0 || Config.MapReload != _mapReloadSeen)
        {
            if (_mapReloadSeen != -1 || Maps.Count == 0) Maps = AddressMap.LoadAll(Path.Combine(_dataDir, "maps"));
            _mapReloadSeen = Config.MapReload;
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
            WriteOutputs();
            return 0.5;
        }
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
            double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            _scanMs = _scanMs * 0.9 + ms * 0.1;
        }

        WriteOutputs();
        return Config.ScanInterval;
    }

    void WriteOutputs()
    {
        Timed("write", () =>
        {
            Bridge.WriteState(Path.Combine(_liveDir, "state.json"), this);
            Bridge.WritePlots(Path.Combine(_liveDir, "plot.json"));
            if (Now >= _nextDebugWrite)
            {
                _nextDebugWrite = Now + 1;
                Bridge.WriteDebug(Path.Combine(_liveDir, "debug.json"), this);
            }
        });
    }

    public IEnumerable<(string, int)> DebugLines()
    {
        var ci = CultureInfo.InvariantCulture;
        yield return ("Backend: C# scan thread (REFramework.NET), game v" + GameVersion, 0);
        yield return ("Map: " + (AddressMap.Active?.File ?? "none"), 0);
        foreach (string line in _mapReport) yield return ("  " + line, 1);
        yield return (string.Format(ci, "Local player: 0x{0:X}  name='{1}'  HR {2}", Player.Address, Player.Name, Player.HighRank), 0);
        yield return (string.Format(ci, "Stage {0}  hunting zone={1}  game menu open={2}", Player.StageId,
            Player.InHuntingZone, GameState.IsHudOpen), 0);
        var quest = GameState.Quest;
        yield return (quest != null
            ? string.Format(ci, "Quest {0}  status={1}  carts {2}/{3}  left {4:F0}s", quest.Id, quest.Status,
                quest.Deaths, quest.MaxDeaths, quest.TimeLeft)
            : "Quest: none", 0);
        yield return (string.Format(ci, "Time elapsed: {0:F2}", GameState.TimeElapsed), 0);
        yield return ("Quest target keys: " + TargetKeys.DescribeQuest(), 0);
        yield return ("Monster keys: " + TargetKeys.DescribeMonsters(), 0);
        yield return ("Party (" + Player.PartySize + "):", 0);
        foreach (var m in Player.Party.Values)
        {
            yield return (string.Format(ci, "  {0}  id={1:X} idx={2} qidx={3} HR={4} raw={5:F1} src={6}", m.Name, m.Id,
                m.Index, m.QuestIndex, m.HunterRank, m.RawDamage, m.DamageSource), 0);
            if (!m.IsNpc)
            {
                yield return (string.Format(ci, "      attack {0}  element {1}  affinity {2}",
                    m.RawAttack?.ToString("F2", ci) ?? "nil", m.ElementalAttack?.ToString("F2", ci) ?? "nil",
                    m.Affinity?.ToString("F2", ci) ?? "nil"), 1);
            }
            if (m.SyncedStatus != null && m.SyncedStatus != "ok")
            {
                yield return ("      synced read: " + m.SyncedStatus, m.SyncedStatus == "zero" ? 1 : 2);
            }
        }
        if (Player.RemoteProbe != "") yield return ("Last remote synced read: " + Player.RemoteProbe, 1);
        foreach (var p in Meter.Members)
        {
            yield return (string.Format(ci, "  meter {0}  joined={1:F1} first_hit={2:F1} dps={3:F2}", p.Name,
                p.JoinedAt, p.FirstHitAt, p.Dps), 1);
        }
        if (_lastError != null) yield return ("Last error: " + _lastError, 2);
        if (Mem.Failure != null) yield return ("Last failed static: " + Mem.Failure, 1);
        yield return (string.Format(ci, "Scan time: {0:F3} ms on the scan thread (every {1:F2} s), {2} reads per scan",
            _scanMs, Config.ScanInterval, _readsPerScan), 0);
        var parts = new StringBuilder("  parts (ms):");
        foreach (string name in PartOrder)
        {
            _parts.TryGetValue(name, out double value);
            parts.Append(string.Format(ci, "  {0} {1:F3}", name, value));
        }
        yield return (parts.ToString(), 1);
    }
}
