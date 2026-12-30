using System;
using System.Collections.Generic;
using System.Linq;

namespace BattleheartMods
{
    /// <summary>
    /// The part of a save that belongs to mods. A save is one line of fifteen parts split by "~", and the game never
    /// looks at a sixteenth. It follows when a character is copied or deleted, and without mods the game drops it with the next save.
    /// </summary>
    public static class SavePart
    {
        private const int Parts = 15;
        private const string Start = "mods";

        /// <summary>Reads names and values. Empty for a save without this part.</summary>
        public static Dictionary<string, string> Read(string save)
        {
            var parts = (save ?? "").Split('~');
            var found = new Dictionary<string, string>();
            if (parts.Length <= Parts || !parts[Parts].StartsWith(Start)) return found;
            foreach (var pair in parts[Parts].Split('|').Skip(1).Select(p => p.Split('=')).Where(p => p.Length == 2)) found[Uri.UnescapeDataString(pair[0])] = Uri.UnescapeDataString(pair[1]);
            return found;
        }

        /// <summary>Gives the save with these values instead of the ones in it.</summary>
        public static string Write(string save, Dictionary<string, string> values)
        {
            var game = string.Join("~", save.Split('~').Take(Parts).ToArray());
            return values.Count == 0 ? game : game + "~" + Start + string.Concat(values.Select(v => "|" + Safe(v.Key) + "=" + Safe(v.Value)).ToArray());
        }

        // The escape for web addresses covers "|" and "=", but not "~".
        private static string Safe(string text)
        {
            return Uri.EscapeDataString(text).Replace("~", "%7E");
        }
    }
}
