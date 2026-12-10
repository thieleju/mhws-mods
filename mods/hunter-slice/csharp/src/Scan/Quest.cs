using System.Collections.Generic;

namespace HunterSlice;

// owned by the scan thread
sealed class Quest
{
    public int Id;
    // names found on the game thread, copied over by QuestNames.Exchange
    public string Title, Target, Stage;
    public int TargetVersion;
    readonly List<(int Id, int Role, int Legendary)> _targets = [];

    // a target monster in the area, with role and legendary id for "Tempered" and similar
    public void AddTarget(int id, int role, int legendary)
    {
        if (id < 0) return;
        if (_targets.Contains((id, role, legendary))) return;
        _targets.Add((id, role, legendary));
        TargetVersion++;
    }

    public (int Id, int Role, int Legendary)[] Targets()
    {
        return [.. _targets];
    }
    public int Deaths;
    public int MaxDeaths;
    public string Status = "None";
    public double TimeLeft;
}
