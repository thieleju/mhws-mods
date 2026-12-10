using System.Collections.Generic;

namespace HunterSlice;

// everything one hunt collects, from quest start, or from entering an area outside of quests, until it ends.
// a new session replaces the old one, so nothing has to be reset by hand
sealed class HuntSession(Quest quest, double timeElapsed)
{
    public readonly Quest Quest = quest;
    public readonly Dictionary<ulong, MeterPlayer> Members = [];
    public readonly List<MeterPlayer> Departed = []; // left the running quest, kept for the hunt history
    public readonly MeterView View = new() { TimeElapsed = timeElapsed };
    public readonly CombatRecorder Combat = quest != null && Config.TrackCombat ? new CombatRecorder() : null;
    public int WindowSecondsCount;
}
