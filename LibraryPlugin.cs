using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace BattleheartMods
{
    /// <summary>Puts everything mods have added into the game, and keeps it out of the game's own part of the saves.</summary>
    [BepInPlugin(Library.Guid, "BHL Library", "1.1.2")]
    public class LibraryPlugin : BaseUnityPlugin
    {
        // What the hero wears and wields. Each holds the number of an item, or -1.
        private static readonly string[] Slots = { "primaryWeapon", "offhand", "playerArmor", "trinket1", "trinket2" };

        private static ManualLogSource log;

        // What the save of this character said, and what the slots held after loading. Things of mods that are missing
        // stay in the save this way, and are back as soon as the mod is.
        private static Dictionary<string, string> kept = new Dictionary<string, string>();
        private static readonly Dictionary<string, int> LoadedSlots = new Dictionary<string, int>();

        private static readonly List<Longer> Towns = new List<Longer>();

        /// <summary>A list of places before and after mods added some.</summary>
        private class Longer
        {
            public Traverse List;
            public Array Game, All;
        }

        /// <summary>What the game must not see while it writes a save.</summary>
        internal class Hidden
        {
            public Array Items;
            public int Head;
            public int[] Slots;
        }

        private ConfigEntry<KeyCode> key;

        private void Awake()
        {
            log = Logger;
            key = Config.Bind("General", "Key", KeyCode.F2, "Opens and closes the menu of all menus.");
            var harmony = new Harmony(Info.Metadata.GUID);
            Install(harmony);
            Panel.Install(harmony);
            Buttons.Install(harmony);
            harmony.Patch(AccessTools.Method("MotherBrain_FileIO:delayedAction"), prefix: new HarmonyMethod(typeof(LibraryPlugin), nameof(KeepStill)));
            harmony.Patch(AccessTools.Method("MotherBrain_FileIO:delayedAction"), prefix: new HarmonyMethod(typeof(LibraryPlugin), nameof(AnyRoom)));
        }

        /// <summary>
        /// Repairs a mistake of the game: if the mouse drifts while it holds the bin, the game deletes the character and starts
        /// to scroll at once. Scrolling closes the row, the deleting fails without it, and the game never takes a click again.
        /// </summary>
        private static void KeepStill(int whichAction, ref Vector2 ___contactPosition, Vector2 ___TouchPosition)
        {
            if (whichAction == 2) ___contactPosition = ___TouchPosition;
        }

        /// <summary>
        /// The game keeps 20 characters. Without room it lets you make another one, name it, and then drops it without a word.
        /// So "New", "Copy" and "New Game+" say it right away.
        /// </summary>
        private static bool AnyRoom(object __instance, int whichAction, ref IEnumerator __result)
        {
            const int copy = 0, make = 3, plus = 4;
            if (whichAction != copy && whichAction != make && whichAction != plus) return true;
            for (var slot = 1; slot <= 20; slot++) if (!PlayerPrefs.HasKey("Data" + slot)) return true;

            var page = Traverse.Create(__instance);
            page.Method("triggerTextMessage", "All 20 places are taken").GetValue();
            page.Field("textMessageTimer").SetValue(2.5f);
            page.Field("editingSlot").SetValue(-1);
            page.Field("editingSlotScript").SetValue(null);
            page.Method("unDimAll").GetValue();
            __result = new object[0].GetEnumerator(); // the game starts whatever it gets, so it needs something that ends at once
            return false;
        }

        private void OnGUI()
        {
            Buttons.DrawMap();
        }

        /// <summary>One of the pictures inside the library.</summary>
        internal static Texture2D Picture(string name)
        {
            var picture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            using (var stream = typeof(LibraryPlugin).Assembly.GetManifestResourceStream(name))
            {
                var data = new byte[stream.Length];
                stream.Read(data, 0, data.Length);
                picture.LoadImage(data);
            }
            return picture;
        }

        private void Update()
        {
            if (Input.GetKeyDown(key.Value)) OpenMenu();
        }

        /// <summary>Opens the window with the menus of all mods. The mod manager and the pause menu call this.</summary>
        public void OpenMenu()
        {
            Panel.Toggle<MenusPanel>();
        }

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method("Database:Awake"), prefix: Hook(nameof(AddAll)));
            harmony.Patch(AccessTools.Method("Database:save"), prefix: Hook(nameof(BeforeSave)), finalizer: Hook(nameof(AfterSave)));
            harmony.Patch(AccessTools.Method("Database:load"), postfix: Hook(nameof(AfterLoad)));
            harmony.Patch(AccessTools.Method("MotherBrain_FileIO:generateSaveSlots"), prefix: Hook(nameof(BeforeCharacters)), postfix: Hook(nameof(AfterCharacters)));
            harmony.Patch(AccessTools.Method("MotherBrain_Ground:showDialog"), prefix: Hook(nameof(BeforeTalk)));
            // Load(string) also exists as Load<T>(string), which makes a normal lookup ambiguous.
            harmony.Patch(AccessTools.GetDeclaredMethods(typeof(Resources)).Find(m => m.Name == "Load" && !m.IsGenericMethod && m.GetParameters().Length == 1),
                prefix: new HarmonyMethod(typeof(Library).GetMethod("LoadFile", BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(typeof(LibraryPlugin), name);
        }

        internal static void Warn(string text)
        {
            if (log != null) log.LogWarning(text);
        }

        private void Start()
        {
            Logger.LogInfo("Added by mods: items " + Library.Items.Count + ", hairstyles " + Library.Heads.Count + ", places " + Library.Places.Count);
            foreach (var problem in Library.Problems()) Logger.LogWarning(Library.NameOf(problem.Key) + ": " + problem.Value);
            // Two mods that can stop the same piece of the game may be fine. For whoever looks for the reason of something strange, it is a hint.
            // The windows of the library and the mod manager stop the game together on purpose.
            foreach (var method in Harmony.GetAllPatchedMethods().ToArray())
            {
                var owners = Harmony.GetPatchInfo(method).Prefixes.Where(p => p.PatchMethod.ReturnType == typeof(bool) && p.PatchMethod.Name != nameof(Panel.GameMayRun)).Select(p => Library.NameOf(p.owner)).Distinct().ToArray();
                if (owners.Length > 1) Logger.LogInfo("Can all stop " + method.DeclaringType.Name + "." + method.Name + ": " + string.Join(", ", owners));
            }
        }

        private static void AddAll(object __instance)
        {
            Library.Started = true;
            var database = Traverse.Create(__instance);

            var items = database.Field("items");
            Library.GameItems = ((Array)items.GetValue()).Length;
            Fill(items, Library.Items, "item", (list, item) =>
            {
                var like = Array.FindIndex(list, i => Name(i, "itemName") == item.Like);
                if (like < 0) throw new InvalidOperationException("The game has no item called " + item.Like);
                return like;
            }, fields => fields.Field("quantity").SetValue(0));
            ChangeAll((Array)items.GetValue());
            var names = ((Array)items.GetValue()).Cast<object>().Select(i => Name(i, "itemName")).ToArray();
            foreach (var item in Library.Items.Where(i => i.Place.y >= 0 && names.Count(n => n == names[(int)i.Place.y]) > 1))
                Library.Report(item.Mod, "There is more than one item called \"" + names[(int)item.Place.y] + "\".");

            // The stock of a shop has one number per item.
            foreach (var merchant in (Array)database.Field("merchants").Field("merchants").GetValue())
            {
                var inventory = Traverse.Create(merchant).Field("inventory");
                var stock = inventory.GetValue<int[]>();
                Array.Resize(ref stock, names.Length);
                inventory.SetValue(stock);
            }

            var heads = database.Field("heads");
            Library.GameHeads = ((Array)heads.GetValue()).Length;
            Fill(heads, Library.Heads, "head", (list, head) => head.LikeHead, null);
            foreach (var head in Library.Heads.Where(h => h.Place.y >= 0)) Library.AddHat(head.Mod, (Array)heads.GetValue(), head);

            Towns.Clear();
            var towns = ((Array)database.Field("zones").Field("zones").GetValue()).Cast<object>().ToArray();
            foreach (var group in Library.Places.GroupBy(p => p.Like))
            {
                var town = Array.FindIndex(towns, t => Name(t, "Name") == group.Key);
                if (town < 0)
                {
                    foreach (var place in group) Library.Report(place.Mod, "There is no town called \"" + group.Key + "\" for its place.");
                    continue;
                }
                var list = Traverse.Create(towns[town]).Field("entrances");
                var game = (Array)list.GetValue();
                Fill(list, group, "place", (all, place) => 0, null);
                Towns.Add(new Longer { List = list, Game = game, All = (Array)list.GetValue() });
                foreach (var place in group.Where(p => p.Place.y >= 0)) place.Place.x = town;
            }
        }

        // Each change works on a copy that takes the item's place only if nothing failed, so no item stays half changed.
        private static void ChangeAll(Array items)
        {
            // The names from before, so that a mod may rename an item another one is looking for.
            var names = items.Cast<object>().Select(i => Name(i, "itemName")).ToArray();
            var who = new Dictionary<string, string>();
            foreach (var one in Library.Changes)
            {
                var change = one;
                var at = Array.IndexOf(names, change.Item);
                if (at < 0)
                {
                    Library.Report(change.Mod, "It changes the item \"" + change.Item + "\", which isn't there.");
                    continue;
                }
                var old = items.GetValue(at);
                var fresh = Library.Copy(old);
                if (!Library.Try(change.Mod, "changing the item \"" + change.Item + "\"", () => change.Run(Traverse.Create(fresh)))) continue;
                foreach (var field in old.GetType().GetFields().Where(f => !f.IsStatic && Library.Describe(f.GetValue(old)) != Library.Describe(f.GetValue(fresh))))
                {
                    string other;
                    var key = change.Item + "/" + field.Name;
                    if (who.TryGetValue(key, out other) && other != change.Mod)
                        Library.Report(change.Mod, "It changes \"" + field.Name + "\" of the item \"" + change.Item + "\", and so does " + Library.NameOf(other) + ". This one counts.");
                    who[key] = change.Mod;
                }
                items.SetValue(fresh, at);
            }
        }

        internal static string Name(object entry, string field)
        {
            return Traverse.Create(entry).Field(field).GetValue<string>();
        }

        // Makes the list longer. What fails is left out, and the numbers of the others have no gap.
        private static void Fill(Traverse field, IEnumerable<Library.Added> added, string what, Func<object[], Library.Added, int> like, Action<Traverse> prepare)
        {
            var old = (Array)field.GetValue();
            var game = old.Cast<object>().ToArray();
            var all = game.ToList();
            foreach (var one in added)
            {
                one.Place = new Vector2(-1, -1);
                Library.Try(one.Mod, "adding the " + what + " \"" + one.Id + "\"", () =>
                {
                    var copy = Library.Copy(game[like(game, one)]);
                    if (prepare != null) prepare(Traverse.Create(copy));
                    one.Change(Traverse.Create(copy));
                    one.Place = new Vector2(0, all.Count);
                    all.Add(copy);
                });
            }
            var list = Array.CreateInstance(old.GetType().GetElementType(), all.Count);
            for (var i = 0; i < all.Count; i++) list.SetValue(all[i], i);
            field.SetValue(list);
        }

        /// <summary>Lets the game write only what it knows, so the save also works without any mod.</summary>
        internal static void BeforeSave(object __instance, out Hidden __state)
        {
            __state = null;
            if (!Library.Started) return;
            var database = Traverse.Create(__instance);
            var items = database.Field("items");
            var head = database.Field("playerHead");
            __state = new Hidden { Items = (Array)items.GetValue(), Head = head.GetValue<int>(), Slots = Slots.Select(s => database.Field(s).GetValue<int>()).ToArray() };

            var game = Array.CreateInstance(__state.Items.GetType().GetElementType(), Library.GameItems);
            Array.Copy(__state.Items, game, game.Length);
            items.SetValue(game);
            foreach (var slot in Slots.Select(s => database.Field(s)).Where(s => s.GetValue<int>() >= Library.GameItems)) slot.SetValue(-1);
            var own = Library.Heads.FirstOrDefault(h => h.Place.y == head.GetValue<int>());
            if (own != null) head.SetValue(own.LikeHead);
            // The game notes for some places that they were just visited. It can't load a note about a place it doesn't have.
            foreach (var town in Towns) town.List.SetValue(town.Game);
        }

        internal static void AfterSave(object __instance, int whichSlot, Hidden __state, Exception __exception)
        {
            if (__state == null) return;
            var database = Traverse.Create(__instance);
            database.Field("items").SetValue(__state.Items);
            database.Field("playerHead").SetValue(__state.Head);
            for (var i = 0; i < Slots.Length; i++) database.Field(Slots[i]).SetValue(__state.Slots[i]);
            foreach (var town in Towns) town.List.SetValue(town.All);
            if (__exception != null) return;

            var values = new Dictionary<string, string>();
            foreach (var pair in kept.Where(k => Missing(k.Key, k.Value, database))) values[pair.Key] = pair.Value;
            foreach (var item in Library.Items.Where(i => i.Place.y >= 0))
            {
                var owned = Traverse.Create(__state.Items.GetValue((int)item.Place.y)).Field("quantity").GetValue<int>();
                if (owned > 0) values["item/" + item.Key] = owned.ToString();
            }
            for (var i = 0; i < Slots.Length; i++)
            {
                var worn = Library.Items.FirstOrDefault(a => a.Place.y == __state.Slots[i]);
                if (worn != null && __state.Slots[i] >= 0) values["slot/" + Slots[i]] = worn.Key;
            }
            var head = Library.Heads.FirstOrDefault(h => h.Place.y >= 0 && h.Place.y == __state.Head);
            if (head != null) values["head"] = head.Key;
            foreach (var data in Library.Saved)
            {
                string text = null;
                if (!Library.Try(data.Value.Mod, "saving", () => text = data.Value.Save())) kept.TryGetValue("data/" + data.Key, out text);
                if (text != null) values["data/" + data.Key] = text;
            }

            var plain = ReadSave(__instance, whichSlot);
            var full = SavePart.Write(plain, values);
            if (full != plain) WriteSave(__instance, whichSlot, full);
        }

        // Whether something in the save belongs to a mod that isn't here now.
        private static bool Missing(string name, string value, Traverse database)
        {
            if (name.StartsWith("item/")) return !Library.Items.Any(i => i.Place.y >= 0 && "item/" + i.Key == name);
            if (name.StartsWith("data/")) return !Library.Saved.ContainsKey(name.Substring(5));
            // Something else in its place since then was the player's choice.
            var field = name == "head" ? "playerHead" : name.Substring(5);
            var known = (name == "head" ? Library.Heads : Library.Items).Any(a => a.Place.y >= 0 && a.Key == value);
            int before;
            return !known && LoadedSlots.TryGetValue(field, out before) && database.Field(field).GetValue<int>() == before;
        }

        /// <summary>The game only sets what it finds in its part, so what the last character had goes here.</summary>
        internal static void AfterLoad(object __instance, int whichSlot)
        {
            if (!Library.Started) return;
            var database = Traverse.Create(__instance);
            kept = SavePart.Read(ReadSave(__instance, whichSlot));

            var items = (Array)database.Field("items").GetValue();
            string text;
            foreach (var item in Library.Items.Where(i => i.Place.y >= 0))
            {
                int owned;
                if (!kept.TryGetValue("item/" + item.Key, out text) || !int.TryParse(text, out owned)) owned = 0;
                Traverse.Create(items.GetValue((int)item.Place.y)).Field("quantity").SetValue(owned);
            }
            foreach (var slot in Slots)
            {
                var worn = kept.TryGetValue("slot/" + slot, out text) ? Library.Items.FirstOrDefault(i => i.Place.y >= 0 && i.Key == text) : null;
                if (worn != null) database.Field(slot).SetValue((int)worn.Place.y);
                LoadedSlots[slot] = database.Field(slot).GetValue<int>();
            }
            var head = HeadIn(kept);
            if (head >= 0) database.Field("playerHead").SetValue(head);
            LoadedSlots["playerHead"] = database.Field("playerHead").GetValue<int>();
            foreach (var data in Library.Saved)
            {
                kept.TryGetValue("data/" + data.Key, out text);
                Library.Try(data.Value.Mod, "loading a character", () => data.Value.Load(text));
            }
        }

        private static int HeadIn(Dictionary<string, string> values)
        {
            string text;
            var head = values.TryGetValue("head", out text) ? Library.Heads.FirstOrDefault(h => h.Place.y >= 0 && h.Key == text) : null;
            return head == null ? -1 : (int)head.Place.y;
        }

        /// <summary>
        /// New Game+ puts a new save together from single parts of the old one and leaves ours out. The new character
        /// is the one with the old name and skills but nothing from us, and gets the old head.
        /// </summary>
        internal static void BeforeCharacters(object __instance)
        {
            var page = Traverse.Create(__instance);
            var old = PlayerPrefs.GetString("Data" + page.Field("editingSlot").GetValue<int>());
            var values = SavePart.Read(old);
            if (!values.ContainsKey("head")) return;
            for (var slot = 1; PlayerPrefs.HasKey("Data" + slot); slot++)
            {
                var save = PlayerPrefs.GetString("Data" + slot);
                if (SavePart.Read(save).Count > 0 || !SamePerson(save, old)) continue;
                PlayerPrefs.SetString("Data" + slot, SavePart.Write(save, new Dictionary<string, string> { { "head", values["head"] } }));
                PlayerPrefs.Save();
            }
        }

        internal static bool SamePerson(string one, string other)
        {
            string[] a = one.Split('~'), b = other.Split('~');
            return a.Length > 9 && b.Length > 9 && a[7] == b[7] && a[8] == b[8] && a[9] == b[9];
        }

        /// <summary>The list of characters reads saves on its own and would show the head the game knows.</summary>
        internal static void AfterCharacters(object __instance)
        {
            var heads = (Array)Traverse.Create(__instance).Field("DB").Field("heads").GetValue();
            foreach (var entry in FindObjectsOfType(AccessTools.TypeByName("SaveSlot")))
            {
                var slot = Traverse.Create(entry);
                var number = slot.Field("mySlot").GetValue<int>();
                var head = number > 0 ? HeadIn(SavePart.Read(PlayerPrefs.GetString("Data" + number))) : -1;
                if (head >= 0) slot.Field("myPortrait").GetValue<Renderer>().material.mainTexture = (Texture)Resources.Load(Name(heads.GetValue(head), "portrait"));
            }
        }

        // The remark becomes one more part of the conversation, which leads to where it would have started. It goes to the
        // end of the list, because everything in the game knows the parts by their number.
        private static void BeforeTalk(object __instance)
        {
            if (Library.Remarks.Count == 0) return;
            var ground = Traverse.Create(__instance);
            // The game comes here for every single line, and scenes that play by themselves must not wait for a click.
            if (ground.Field("playerState").GetValue().ToString() == "talking" || ground.Field("autoPilot").GetValue<bool>()) return;

            var target = ground.Field("playerTarget");
            var now = target.Field("currentExchange");
            var talk = Traverse.Create(((Array)ground.Field("DB").Field("dialog").Field("dialog").GetValue()).GetValue(target.Field("myDialog").GetValue<int>()));
            var parts = (Array)talk.Field("exchanges").GetValue();
            var start = now.GetValue<int>() == -1 ? FirstPart(ground, talk) : now.GetValue<int>();
            // Left in the middle of a remark: go on with what it led to.
            if (Added.ContainsKey(parts.GetValue(start))) start = Added[parts.GetValue(start)];
            var like = parts.GetValue(start);
            if (Traverse.Create(like).Field("speaker").GetValue().ToString() != "NPC") return;

            // The names in the game's list begin with their number.
            var name = Name(talk.GetValue(), "dialogName");
            name = name.Substring(name.IndexOf(" - ") < 0 ? 0 : name.IndexOf(" - ") + 3).Trim();
            string line = null;
            foreach (var one in Library.Remarks)
            {
                var remark = one;
                Library.Try(remark.Key, "asking for a remark", () => line = remark.Value(name));
                if (!string.IsNullOrEmpty(line)) break;
            }
            if (string.IsNullOrEmpty(line)) return;

            var part = Library.Copy(like);
            Traverse.Create(part).Field("speech").SetValue(line);
            var answers = Traverse.Create(part).Field("responses");
            var type = answers.GetValueType().GetElementType();
            var answer = Activator.CreateInstance(type);
            foreach (var field in type.GetFields().Where(f => f.FieldType.IsArray)) field.SetValue(answer, Array.CreateInstance(field.FieldType.GetElementType(), 0));
            Traverse.Create(answer).Field("speech").SetValue("");
            Traverse.Create(answer).Field("exchangeToJumpTo").SetValue(start);
            var only = Array.CreateInstance(type, 1);
            only.SetValue(answer, 0);
            answers.SetValue(only);

            // One place is enough for all remarks of a person.
            var last = parts.GetValue(parts.Length - 1);
            var place = Added.Remove(last) ? parts.Length - 1 : parts.Length;
            if (place == parts.Length)
            {
                var longer = Array.CreateInstance(like.GetType(), place + 1);
                parts.CopyTo(longer, 0);
                parts = longer;
            }
            parts.SetValue(part, place);
            talk.Field("exchanges").SetValue(parts);
            Added[part] = start;
            now.SetValue(place);
        }

        // Remarks that are in the game's list, and the part each leads to.
        private static readonly Dictionary<object, int> Added = new Dictionary<object, int>();

        // The same choice the game makes: the first entry whose quest is in the right state, or else the first part.
        private static int FirstPart(Traverse ground, Traverse talk)
        {
            var quests = (Array)ground.Field("DB").Field("quests").Field("quests").GetValue();
            foreach (var entry in ((Array)talk.Field("startingExchange").GetValue()).Cast<object>().Select(Traverse.Create))
                if (Traverse.Create(quests.GetValue(entry.Field("whichQuest").GetValue<int>())).Field("status").GetValue().Equals(entry.Field("status").GetValue()))
                    return entry.Field("whichExchange").GetValue<int>();
            return 0;
        }

        // Slot 0 is the blank character the game keeps in memory for new games.
        private static string ReadSave(object database, int slot)
        {
            return slot == 0 ? Traverse.Create(database).Field("slotZero").GetValue<string>() : PlayerPrefs.GetString("Data" + slot);
        }

        private static void WriteSave(object database, int slot, string text)
        {
            if (slot == 0)
            {
                Traverse.Create(database).Field("slotZero").SetValue(text);
                return;
            }
            PlayerPrefs.SetString("Data" + slot, text);
            PlayerPrefs.Save();
        }
    }
}
