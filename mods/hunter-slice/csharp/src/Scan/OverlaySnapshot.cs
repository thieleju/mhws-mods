using System.Collections.Generic;

namespace HunterSlice;

sealed class DebugInfo
{
    public (string Key, string Value, int Level)[] Game = [];
    public string[] MapReport = [];
    public string[][] Party = [];
    public string[][] Meter = [];
    public double ScanMs = -1;
    public long Reads;
    public (string Name, double Ms)[] Parts = [];
}

// Immutable snapshot published by the scan thread for the render thread
sealed class OverlaySnapshot
{
    public static volatile OverlaySnapshot Current = new();

    public long Sequence;
    public string Status = "starting";
    public string Message = "Starting...";
    public string Warning = "";
    public string UnsupportedVersion = "";
    public (string File, string Version)[] Maps = [];
    public bool InHuntingZone;
    public bool HudOpen;
    public bool InQuest;
    public bool ShowingResult;
    public double TimeElapsed;
    public int Deaths;
    public int MaxDeaths;
    public double MaxPlotValue = 5;
    public OverlayPlayer[] Players = [];
    public DebugInfo Debug;
}

sealed class OverlayPlayer
{
    public string Name;
    public int Damage;
    public double Dps;
    public double Percentage;
    public bool IsIncreasing;
    public int Weapon;
    public int HunterRank;
    public bool IsUser;
    public bool IsNpc;
    public int ColorIndex;
    public float? Affinity;
    public float? RawAttack;
    public double? ElementalAttack;
    public float[] Plot;
}
