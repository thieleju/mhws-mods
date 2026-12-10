using System;

namespace HunterSlice;

// made up party shown while moving the overlay outside of a hunt
static class OverlayPreview
{
    const int Seconds = 600, SampleSeconds = 10;
    static OverlaySnapshot s_frame;
    static string s_strategy;

    public static OverlaySnapshot Get()
    {
        if (s_frame != null && s_strategy == Config.PlotStrategy) return s_frame;
        s_strategy = Config.PlotStrategy;
        s_frame = Build(s_strategy);
        return s_frame;
    }

    static OverlaySnapshot Build(string strategy)
    {
        (string Name, int Weapon, int Color, double Dps, float Raw, double Element, float Affinity)[] hunters =
        [
            ("You", 3, 0, 142, 1180, 420, 35),
            ("Hunter 2", 0, 2, 118, 1320, 0, 20),
            ("Hunter 3", 10, 3, 96, 980, 380, 45),
            ("Hunter 4", 11, 4, 71, 860, 510, 30),
        ];
        double total = 0;
        foreach (var hunter in hunters) total += hunter.Dps;

        var random = new Random(7);
        var players = new OverlayPlayer[hunters.Length];
        double maxPlot = 0;
        for (int i = 0; i < hunters.Length; i++)
        {
            var hunter = hunters[i];
            var plot = new float[(Seconds / SampleSeconds + 1) * 2];
            double damage = 0, average = 0;
            for (int point = 0, t = 0; t <= Seconds; t += SampleSeconds, point++)
            {
                double dps = Math.Max(0, hunter.Dps * (1 + 0.45 * Math.Sin(t / 37.0 + i) + 0.25 * (random.NextDouble() - 0.5)));
                damage += dps * SampleSeconds;
                average = point == 0 ? dps : average * 0.8 + dps * 0.2;
                double value = strategy switch
                {
                    "TotalDamage" => damage,
                    "MovingAverageDamagePerSecond" => average,
                    _ => t == 0 ? 0 : damage / t,
                };
                plot[point * 2] = t;
                plot[point * 2 + 1] = (float)value;
                maxPlot = Math.Max(maxPlot, value);
            }
            players[i] = new OverlayPlayer
            {
                Name = hunter.Name,
                Damage = (int)(hunter.Dps * Seconds),
                Dps = hunter.Dps,
                Percentage = hunter.Dps / total * 100,
                IsIncreasing = i % 2 == 0,
                Weapon = hunter.Weapon,
                HunterRank = 999 - i * 137,
                IsUser = i == 0,
                ColorIndex = hunter.Color,
                RawAttack = hunter.Raw,
                ElementalAttack = hunter.Element > 0 ? hunter.Element : null,
                Affinity = hunter.Affinity,
                Plot = plot,
            };
        }
        return new OverlaySnapshot
        {
            Sequence = -1,
            Status = "ok",
            InHuntingZone = true,
            InQuest = true,
            TimeElapsed = Seconds,
            Deaths = 1,
            MaxDeaths = 3,
            MaxPlotValue = maxPlot,
            Players = players,
        };
    }
}
