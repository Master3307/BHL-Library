using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BattleheartMods
{
    /// <summary>
    /// The one place where mods add things to the game. Everything has a name made of the mod's GUID and an id,
    /// so mods from different people can't take each other's place, in the game or in a save.
    /// Call these in your plugin's Awake: the game reads its lists right after that.
    /// </summary>
    public static class Library
    {
        /// <summary>The GUID for [BepInDependency].</summary>
        public const string Guid = "de.mrkoby07.bhl.library";

        internal class Added
        {
            public string Mod, Id, Like;
            public int LikeHead;
            public Action<Traverse> Change;
            public Vector2 Place = new Vector2(-1, -1); // x is the town, or 0 for a plain list
            public string Key { get { return Mod + "/" + Id; } }
        }

        /// <summary>One change to an item that is already there.</summary>
        internal class Change
        {
            public string Mod, Item;
            public Action<Traverse> Run;
        }

        internal class Data
        {
            public string Mod;
            public Func<string> Save;
            public Action<string> Load;
        }

        private class File
        {
            public string Mod;
            public Func<Object> Make;
            public Object Made;
            public bool Busy;
        }

        internal static readonly List<Added> Items = new List<Added>(), Heads = new List<Added>(), Places = new List<Added>();
        internal static readonly List<Change> Changes = new List<Change>();
        internal static readonly List<KeyValuePair<string, Func<string, string>>> Remarks = new List<KeyValuePair<string, Func<string, string>>>();
        internal static readonly Dictionary<string, Data> Saved = new Dictionary<string, Data>();
        private static readonly Dictionary<string, File> Files = new Dictionary<string, File>();
        private static readonly List<KeyValuePair<string, string>> Found = new List<KeyValuePair<string, string>>();
        internal static bool Started;

        /// <summary>How many items and heads the game has by itself. Added ones come after them.</summary>
        public static int GameItems { get; internal set; }

        public static int GameHeads { get; internal set; }

        /// <summary>Adds an item. It starts as a copy of one of the game's, and nobody owns it yet.</summary>
        /// <param name="mod">Your plugin's GUID.</param>
        /// <param name="id">Your own name for it. It is written into saves, so never change it.</param>
        /// <param name="like">The English name of the item to copy.</param>
        /// <param name="change">Gets the copy to change its fields, such as itemName, armor or price.</param>
        public static void AddItem(string mod, string id, string like, Action<Traverse> change)
        {
            Add(Items, new Added { Mod = mod, Id = id, Like = like, Change = change }, "item");
        }

        /// <summary>
        /// Changes an item that is already there, from the game or from another mod. If two mods change the same thing about
        /// it, the last one counts and the player is told. The game's files stay as they are: this only lasts while it runs.
        /// </summary>
        /// <param name="item">The English name of the item.</param>
        /// <param name="change">Gets the item to change its fields.</param>
        public static void ChangeItem(string mod, string item, Action<Traverse> change)
        {
            if (Started) Report(mod, "The change to \"" + item + "\" came too late. Mods have to change things in Awake.");
            else Changes.Add(new Change { Mod = mod, Item = item, Run = change });
        }

        /// <summary>Adds a head to the character customizer, as a copy of the game's head with this number.</summary>
        public static void AddHead(string mod, string id, int like, Action<Traverse> change)
        {
            Add(Heads, new Added { Mod = mod, Id = id, LikeHead = like, Change = change }, "head");
        }

        /// <summary>Adds a line to the places of a town on the map, as a copy of the town's first one.</summary>
        public static void AddPlace(string mod, string id, string town, Action<Traverse> change)
        {
            Add(Places, new Added { Mod = mod, Id = id, Like = town, Change = change }, "place");
        }

        /// <summary>
        /// Answers the game when it loads this path, for new files as well as in place of the game's own. Made once,
        /// when it is first needed. Loading the same path inside <paramref name="make"/> gives the game's own file.
        /// </summary>
        public static void AddFile(string mod, string path, Func<Object> make)
        {
            File other;
            if (Files.TryGetValue(path, out other)) Report(mod, "\"" + path + "\" already comes from " + NameOf(other.Mod) + ", so that one is used.");
            else Files[path] = new File { Mod = mod, Make = make };
        }

        /// <summary>Keeps something of yours in each character's save. It follows when a character is copied or deleted.</summary>
        /// <param name="save">Gives the text to keep, or null for nothing.</param>
        /// <param name="load">Gets the text back whenever a character is loaded, or null if there is none.</param>
        public static void AddSave(string mod, string id, Func<string> save, Action<string> load)
        {
            if (Saved.ContainsKey(mod + "/" + id)) Report(mod, "It saves \"" + id + "\" twice, so only the first one counts.");
            else Saved[mod + "/" + id] = new Data { Mod = mod, Save = save, Load = load };
        }

        /// <summary>
        /// Lets people say something of yours before they begin with what they usually say. Asked whenever the player starts
        /// to talk to someone. The conversation itself, with its quests, stays as it is.
        /// </summary>
        /// <param name="remark">Gets the person's name from the game's list, such as "Eston Guard", and gives the line, or null for
        /// nothing. "$n" becomes the player's name, "$s" sir or milady.</param>
        public static void AddRemark(string mod, Func<string, string> remark)
        {
            Remarks.Add(new KeyValuePair<string, Func<string, string>>(mod, remark));
        }

        /// <summary>Adds a line to the pause menu, between "Resume" and "Quit".</summary>
        /// <param name="click">What a click does, such as opening your window.</param>
        /// <param name="when">Says whether it should be there now, for example because of a setting. Always, if you leave it out.</param>
        public static void AddPauseEntry(string mod, string id, string text, Action click, Func<bool> when = null)
        {
            Add(Buttons.Pause, new Buttons.Entry { Mod = mod, Id = id, Text = text, Click = character => click(), When = when });
        }

        /// <summary>Adds a button to the map, at the bottom left beside the gear.</summary>
        /// <param name="icon">A square picture, white with a soft shadow like the ones beside it.</param>
        public static void AddMapButton(string mod, string id, Texture2D icon, Action click, Func<bool> when = null)
        {
            Add(Buttons.Map, new Buttons.Entry { Mod = mod, Id = id, Icon = icon, Click = character => click(), When = when });
        }

        /// <summary>Adds a button under the list of characters, between "New" and "Quit".</summary>
        /// <param name="icon">A square white picture. It gets the game's frame and the colour of its paper.</param>
        public static void AddListButton(string mod, string id, Texture2D icon, Action click, Func<bool> when = null)
        {
            Add(Buttons.List, new Buttons.Entry { Mod = mod, Id = id, Icon = icon, Click = character => click(), When = when });
        }

        /// <summary>Adds a button beside each character, in the row that the gear opens.</summary>
        /// <param name="icon">A square picture in the style of the paper and the bin there.</param>
        /// <param name="click">Gets the number of the character. Its save is PlayerPrefs.GetString("Data" + number).</param>
        public static void AddCharacterButton(string mod, string id, Texture2D icon, Action<int> click, Func<bool> when = null)
        {
            Add(Buttons.Character, new Buttons.Entry { Mod = mod, Id = id, Icon = icon, Click = click, When = when });
        }

        private static void Add(List<Buttons.Entry> list, Buttons.Entry one)
        {
            if (list.Any(e => e.Name == one.Name)) Report(one.Mod, "It adds the button \"" + one.Id + "\" twice, so only the first one counts.");
            else list.Add(one);
        }

        /// <summary>The number of an added item in the game's list, or -1 if it could not be added.</summary>
        public static int ItemNumber(string mod, string id)
        {
            return (int)Find(Items, mod, id).y;
        }

        /// <summary>The number of an added head in the game's list, or -1.</summary>
        public static int HeadNumber(string mod, string id)
        {
            return (int)Find(Heads, mod, id).y;
        }

        /// <summary>Town and line of an added place, as the game keeps them in Database.activeZone. (-1, -1) without one.</summary>
        public static Vector2 PlaceNumber(string mod, string id)
        {
            return Find(Places, mod, id);
        }

        /// <summary>Tells the player about a problem with a mod, in the log and in the mod manager.</summary>
        public static void Report(string mod, string text)
        {
            if (Found.Any(f => f.Key == mod && f.Value == text)) return;
            Found.Add(new KeyValuePair<string, string>(mod, text));
            LibraryPlugin.Warn(NameOf(mod) + ": " + text);
        }

        /// <summary>Everything that got in the way of something else, as GUID and text. Looks at the keys anew each time.</summary>
        public static List<KeyValuePair<string, string>> Problems()
        {
            var all = Found.ToList();
            var keys = Chainloader.PluginInfos.Values.Where(p => p.Instance)
                .SelectMany(p => p.Instance.Config.Keys.Select(k => p.Instance.Config[k]).Where(s => s.SettingType == typeof(KeyCode) && (KeyCode)s.BoxedValue != KeyCode.None)
                    .Select(s => new { Mod = p.Metadata.GUID, Key = (KeyCode)s.BoxedValue }))
                .GroupBy(s => s.Key).Where(g => g.Select(s => s.Mod).Distinct().Count() > 1);
            foreach (var key in keys)
                foreach (var one in key)
                    all.Add(new KeyValuePair<string, string>(one.Mod, "The key " + key.Key + " also belongs to " + string.Join(" and ", key.Where(k => k.Mod != one.Mod).Select(k => NameOf(k.Mod)).Distinct().ToArray()) + "."));
            return all;
        }

        internal static string NameOf(string mod)
        {
            BepInEx.PluginInfo info;
            return Chainloader.PluginInfos.TryGetValue(mod, out info) ? info.Metadata.Name : mod;
        }

        /// <summary>Runs a mod's code. If it fails, the mod is named and everything else goes on.</summary>
        internal static bool Try(string mod, string what, Action run)
        {
            try
            {
                run();
                return true;
            }
            catch (Exception e)
            {
                Report(mod, "Something went wrong while " + what + ". The rest of the game goes on without it.");
                LibraryPlugin.Warn(e.ToString());
                return false;
            }
        }

        private static void Add(List<Added> list, Added one, string what)
        {
            if (Started) Report(one.Mod, "The " + what + " \"" + one.Id + "\" came too late. Mods have to add things in Awake.");
            else if (list.Any(a => a.Key == one.Key)) Report(one.Mod, "It adds the " + what + " \"" + one.Id + "\" twice, so only the first one counts.");
            else list.Add(one);
        }

        private static Vector2 Find(List<Added> list, string mod, string id)
        {
            var one = list.FirstOrDefault(a => a.Mod == mod && a.Id == id);
            return one == null ? new Vector2(-1, -1) : one.Place;
        }

        /// <summary>
        /// Under a hat, the game takes the model with "_hat" behind its name, and stops for good if there is none. For a mod that
        /// forgot it: the one of the head it is a copy of, in the picture of the new head.
        /// </summary>
        internal static void AddHat(string mod, Array heads, Added head)
        {
            var path = LibraryPlugin.Name(heads.GetValue((int)head.Place.y), "headModel");
            if (!Files.ContainsKey(path) || Files.ContainsKey(path + "_hat")) return;
            var like = LibraryPlugin.Name(heads.GetValue(head.LikeHead), "headModel") + "_hat";
            AddFile(mod, path + "_hat", () =>
            {
                var shelf = new GameObject("BHL hat");
                shelf.SetActive(false);
                Object.DontDestroyOnLoad(shelf);
                var hat = (GameObject)Object.Instantiate(Resources.Load(like), shelf.transform);
                hat.GetComponentInChildren<Renderer>(true).sharedMaterial = ((GameObject)Resources.Load(path)).GetComponentInChildren<Renderer>(true).sharedMaterial;
                return hat;
            });
        }

        /// <summary>Stands in front of Resources.Load.</summary>
        internal static bool LoadFile(string path, ref Object __result)
        {
            File file;
            if (path == null || !Files.TryGetValue(path, out file) || file.Busy) return true;
            if (!file.Made)
            {
                file.Busy = true;
                Try(file.Mod, "making \"" + path + "\"", () => file.Made = file.Make());
                file.Busy = false;
                if (!file.Made) return true;
            }
            __result = file.Made;
            return false;
        }

        /// <summary>The content of a field as text, to see whether it changed.</summary>
        internal static string Describe(object value)
        {
            if (value == null) return "nothing";
            var type = value.GetType();
            if (type.IsArray) return "[" + string.Join(",", ((Array)value).Cast<object>().Select(Describe).ToArray()) + "]";
            if (type.IsValueType || value is string || value is Object || type.Assembly != AccessTools.TypeByName("Database").Assembly) return value.ToString();
            return "{" + string.Join(",", type.GetFields().Where(f => !f.IsStatic).Select(f => f.Name + ":" + Describe(f.GetValue(value))).ToArray()) + "}";
        }

        /// <summary>Copies one of the game's entries with everything in it, so that a change never reaches the original.</summary>
        internal static object Copy(object original)
        {
            if (original == null || original is string || original is Object) return original;
            var type = original.GetType();
            if (type.IsArray)
            {
                var from = (Array)original;
                var to = (Array)from.Clone();
                for (var i = 0; i < from.Length; i++) to.SetValue(Copy(from.GetValue(i)), i);
                return to;
            }
            if (type.IsValueType || type.Assembly != AccessTools.TypeByName("Database").Assembly) return original;
            var copy = AccessTools.Method(type, "MemberwiseClone").Invoke(original, null);
            foreach (var field in type.GetFields().Where(f => !f.IsStatic && !f.FieldType.IsValueType)) field.SetValue(copy, Copy(field.GetValue(original)));
            return copy;
        }
    }
}
