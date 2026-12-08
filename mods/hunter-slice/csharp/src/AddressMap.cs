using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace HunterSlice;

sealed class AddressMap
{
    public string File;
    public string VersionText;
    public int[] Version;
    public Dictionary<string, long> Addresses = [];
    public Dictionary<string, int[]> Offsets = [];

    public static volatile AddressMap Active;
    static readonly int[] Empty = [];
    static readonly char[] OffsetSeparators = [',', ' ', '\t'];

    static long ParseNumber(string token)
    {
        token = token.Trim();
        if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return long.Parse(token.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }
        return long.Parse(token, CultureInfo.InvariantCulture);
    }

    static AddressMap Parse(string fileName, string versionText, string content)
    {
        var map = new AddressMap { File = fileName, VersionText = versionText };
        var parts = versionText.Split('.');
        map.Version = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++) map.Version[i] = int.TryParse(parts[i], out int part) ? part : 0;

        foreach (string rawLine in content.Split('\n'))
        {
            string line = rawLine.Trim();
            var fields = line.Split((char[])null, 3, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 3) continue;
            try
            {
                if (fields[0] == "Address")
                {
                    map.Addresses[fields[1]] = ParseNumber(fields[2]);
                }
                else if (fields[0] == "Offset" || fields[0] == "Instruction")
                {
                    var tokens = fields[2].Split(OffsetSeparators, StringSplitOptions.RemoveEmptyEntries);
                    var chain = new int[tokens.Length];
                    for (int i = 0; i < tokens.Length; i++) chain[i] = (int)ParseNumber(tokens[i]);
                    map.Offsets[fields[1]] = chain;
                }
            }
            catch (FormatException)
            {
            }
            catch (OverflowException)
            {
            }
        }
        return map;
    }

    static int CompareVersions(int[] a, int[] b)
    {
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0;
            if (x != y) return x.CompareTo(y);
        }
        return 0;
    }

    public static List<AddressMap> LoadAll(string directory)
    {
        var maps = new List<AddressMap>();
        if (!Directory.Exists(directory)) return maps;
        foreach (string path in Directory.GetFiles(directory, "MonsterHunterWilds.*.map"))
        {
            string fileName = Path.GetFileName(path);
            string versionText = fileName["MonsterHunterWilds.".Length..];
            versionText = versionText[..^".map".Length];
            if (versionText.Length == 0 || !char.IsDigit(versionText[0])) continue;
            try
            {
                maps.Add(Parse(fileName, versionText, System.IO.File.ReadAllText(path)));
            }
            catch (Exception e)
            {
                Log.Info("could not read map " + fileName + ": " + e.Message);
            }
        }
        maps.Sort((a, b) => CompareVersions(b.Version, a.Version));
        return maps;
    }

    public static int[] Off(string name)
    {
        var map = Active;
        if (map != null && map.Offsets.TryGetValue(name, out var chain)) return chain;
        Log.Once("missing-offset:" + name, "offset '" + name + "' is missing in the active map");
        return Empty;
    }
}
