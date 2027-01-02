using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace BattleheartMods
{
    /// <summary>The buttons of all mods on the game's own screens. One place arranges them, so there is room for everybody's.</summary>
    internal static class Buttons
    {
        internal class Entry
        {
            public string Mod, Id, Text;
            public Texture2D Icon;
            public Action<int> Click;
            public Func<bool> When;

            /// <summary>What its object in the game is called. The game doesn't know the name and leaves it alone. No "/", because Find would take that for a path.</summary>
            public string Name { get { return "mod button " + (Mod + " " + Id).Replace('/', ' '); } }

            /// <summary>Whether it should be there now. Asked in every frame, so one that fails is gone instead of filling the log.</summary>
            public bool Wanted
            {
                get
                {
                    var wanted = true;
                    if (When != null && !Library.Try(Mod, "asking whether to show \"" + Id + "\"", () => wanted = When())) When = () => wanted = false;
                    return wanted;
                }
            }

            public void Press(int character = 0)
            {
                Library.Try(Mod, "opening \"" + Id + "\"", () => Click(character));
                // A window makes the sound by itself.
                if (!GameObject.Find(Panel.Name)) Panel.Click();
            }
        }

        internal static readonly List<Entry> Pause = new List<Entry>(), Map = new List<Entry>(), List = new List<Entry>(), Character = new List<Entry>();

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method("MotherBrain_Ground:PauseInput"), prefix: Hook(nameof(BeforePauseInput)));
            harmony.Patch(AccessTools.Method("MotherBrain_Ground:LateUpdate") ?? AccessTools.Method("MotherBrain_Ground:Update"), postfix: Hook(nameof(ArrangePause)));
            harmony.Patch(AccessTools.Method("MotherBrain_Map:Update"), prefix: Hook(nameof(BeforeMap)));
            harmony.Patch(AccessTools.Method("MotherBrain_FileIO:Update"), prefix: Hook(nameof(BeforeList)));
            // The save editor used the free place by itself once. From outside of it, both get along.
            harmony.Patch(AccessTools.Method("SaveSlot:Awake"), prefix: Hook(nameof(KeepPlace), Priority.First), postfix: Hook(nameof(ArrangeCharacter), Priority.Last));
            harmony.Patch(AccessTools.Method("SaveSlot:Update"), postfix: Hook(nameof(FadeAlong)));
            harmony.Patch(AccessTools.Method("MotherBrain_FileIO:checkInput"), prefix: Hook(nameof(FindClick)), postfix: Hook(nameof(AfterInput)));
        }

        private static HarmonyMethod Hook(string name, int priority = Priority.Normal)
        {
            return new HarmonyMethod(typeof(Buttons), name) { priority = priority };
        }

        // In the pause menu: lines between "Resume" and "Quit", in the same frame in which the menu appears.

        internal static void ArrangePause(bool ___paused, Transform ___pauseScreen)
        {
            if (!___paused || Pause.Count == 0) return;
            var resume = ___pauseScreen.Find("resume");
            var quit = ___pauseScreen.Find("quit");
            if (!resume || !quit) return;
            var step = new Vector3(0, -2, 0); // the game's own distance between the two
            var next = resume.localPosition + step;
            foreach (var entry in Pause)
            {
                var line = Line(entry, ___pauseScreen, quit);
                if (!line) continue;
                if (line.localPosition != next) line.localPosition = next;
                next += step;
            }
            next.x = quit.localPosition.x;
            if (quit.localPosition != next) quit.localPosition = next;
        }

        /// <summary>A copy of the game's "Quit" with another text, or null if it shouldn't be there.</summary>
        private static Transform Line(Entry entry, Transform screen, Transform quit)
        {
            var line = screen.Find(entry.Name);
            if (!entry.Wanted)
            {
                if (line) line.gameObject.SetActive(false);
                return null;
            }
            if (!line)
            {
                line = UnityEngine.Object.Instantiate(quit.gameObject, screen, false).transform;
                line.name = entry.Name;
                var label = Traverse.Create(line.GetComponent("TextMeshPro"));
                label.Property("enableWordWrapping").SetValue(false);
                label.Property("text").SetValue(entry.Text);
                // "Quit" is 9 wide and as high as a line, so a longer word needs a wider place to click.
                var box = line.GetComponent<BoxCollider>();
                box.size = new Vector3(2.4f * entry.Text.Length, box.size.y, box.size.z);
            }
            if (!line.gameObject.activeSelf) line.gameObject.SetActive(true);
            return line;
        }

        /// <summary>The game only knows its own two lines and ignores the others, so those are looked up here first.</summary>
        internal static bool BeforePauseInput(Camera ___cameraLensOverlay, LayerMask ___pauseMenuMask)
        {
            RaycastHit hit;
            if (!Input.GetMouseButtonDown(0) || !Physics.Raycast(___cameraLensOverlay.ScreenPointToRay(Input.mousePosition), out hit, 200, ___pauseMenuMask)) return true;
            return !Press(Pause, hit.transform.name);
        }

        private static bool Press(List<Entry> entries, string name, int character = 0)
        {
            var entry = entries.Find(e => e.Name == name);
            if (entry != null) entry.Press(character);
            return entry != null;
        }

        // On the map: beside the way out and the gear at the bottom left.

        private static Rect Place(int number)
        {
            var one = Screen.height / 540f;
            return new Rect((151 + 66 * number) * one, 476 * one, 56 * one, 56 * one);
        }

        /// <summary>Stands in front of the game, so that the click doesn't also reach what is behind the button.</summary>
        internal static bool BeforeMap()
        {
            if (Map.Count == 0 || !Input.GetMouseButtonDown(0) || !Panel.Free() || !Panel.Map) return true;
            var number = 0;
            foreach (var entry in Map.Where(e => e.Wanted))
            {
                if (Place(number++).Contains(new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y)))
                {
                    entry.Press();
                    return false;
                }
            }
            return true;
        }

        internal static void DrawMap()
        {
            if (Map.Count == 0 || Event.current.type != EventType.Repaint || !Panel.Visible() || !Panel.Map) return;
            GUI.color = Panel.Light();
            var number = 0;
            foreach (var entry in Map.Where(e => e.Wanted)) GUI.DrawTexture(Place(number++), entry.Icon);
        }

        // Under the characters: between "New" and "Quit". They are a part of the game's row and move along with it.

        private const float Step = 1.35f; // from the middle of one button to the next

        private static Sprite frame;
        private static Transform row;
        private static string arranged;
        private static float freshX, quitX, middle;

        /// <summary>Stands in front of the game's own look at the mouse.</summary>
        internal static bool BeforeList(Transform ___newSlot, Camera ___IOCamera, int ___currentPage, int ___editingSlot)
        {
            if (List.Count == 0) return true;
            ArrangeList(___newSlot, ___IOCamera);
            RaycastHit hit;
            if (!Input.GetMouseButtonDown(0) || ___currentPage != 0 || ___editingSlot != -1 || !Panel.Free()) return true;
            return !Physics.Raycast(___IOCamera.ScreenPointToRay(Input.mousePosition), out hit, 2000, 1) || !Press(List, hit.transform.name);
        }

        // Looks each time, because settings can change while the row is there.
        private static void ArrangeList(Transform slot, Camera view)
        {
            var fresh = slot.Find("new");
            var quit = slot.Find("quitbutton");
            if (!fresh || !quit) return;
            var shape = fresh.GetComponent<Renderer>().bounds;
            if (row != slot)
            {
                row = slot;
                arranged = "";
                freshX = fresh.position.x;
                quitX = quit.position.x;
                middle = (shape.center.x + quit.GetComponent<Renderer>().bounds.center.x) / 2;
            }
            var wanted = List.Where(e => e.Wanted).ToArray();
            // The mod manager before 1.1 puts its button into the middle by itself. It gets the last place.
            var manager = slot.Find("bhl mods");
            var names = string.Join("\n", wanted.Select(e => e.Name).ToArray()) + (manager ? "\n" + manager.name : "");
            if (names == arranged) return;
            arranged = names;
            foreach (var old in List.Select(e => slot.Find(e.Name)).Where(o => o)) UnityEngine.Object.DestroyImmediate(old.gameObject);
            if (manager && wanted.Length == 0) return;
            Move(fresh, freshX);
            Move(quit, quitX);
            if (wanted.Length == 0) return;

            // The game looks at this screen from behind, so left is where x is larger.
            // shortcut: more than about five buttons leave a narrow screen. Two rows, once somebody has that many.
            var side = Step * (wanted.Length + (manager ? 2 : 1)) / 2;
            if (manager) Move(manager, middle - side + Step);
            Move(fresh, freshX + middle + side - fresh.GetComponent<Renderer>().bounds.center.x);
            Move(quit, quitX + middle - side - quit.GetComponent<Renderer>().bounds.center.x);
            if (!frame) frame = Whole(LibraryPlugin.Picture("frame.png"));
            for (var i = 0; i < wanted.Length; i++)
            {
                // Not a copy of "Quit", and on a layer the game doesn't ask about: a click on it must never quit.
                var button = new GameObject(wanted[i].Name).transform;
                button.gameObject.AddComponent<SpriteRenderer>().sprite = frame;
                button.gameObject.AddComponent<BoxCollider>().size = new Vector3(1, 1, .1f);
                var icon = new GameObject("icon").AddComponent<SpriteRenderer>();
                icon.sprite = Whole(wanted[i].Icon);
                icon.color = new Color(.863f, .796f, .639f); // the paper on the buttons beside it
                icon.transform.SetParent(button, false);
                // In front of the frame by its place. A sorting order would also put it in front of the black the game fades with.
                icon.transform.localPosition = new Vector3(0, 0, -.02f);
                icon.transform.localScale = Vector3.one * .72f;
                button.rotation = view.transform.rotation;
                button.localScale = Vector3.one * shape.size.y * .975f; // the bounds are a little larger than the frame one sees
                button.position = new Vector3(middle + side - Step * (i + 1), shape.center.y, quit.position.z);
                button.SetParent(slot, true);
            }
        }

        private static Sprite Whole(Texture2D picture)
        {
            return Sprite.Create(picture, new Rect(0, 0, picture.width, picture.height), new Vector2(.5f, .5f), picture.width);
        }

        private static void Move(Transform one, float x)
        {
            one.position = new Vector3(x, one.position.y, one.position.z);
        }

        // Beside a character, in the row the gear opens. The game has room for a fourth button there: uploading to a cloud,
        // which it throws away on computers. That one is the first, and it slides, fades and darkens by itself. More are copies of it.

        private const float Beside = .936042f; // what the game closes the gap by

        private static Mesh square;

        /// <summary>Hides the fourth button from the game while it would throw it away and close the gap.</summary>
        internal static void KeepPlace(ref Renderer ___myCloud, out Renderer __state)
        {
            __state = null;
            if (Character.Count == 0) return;
            __state = ___myCloud;
            ___myCloud = null;
        }

        internal static void ArrangeCharacter(ref Renderer ___myCloud, Renderer ___myDelete, Renderer ___myClose, ref float ___slidePosition, Renderer __state)
        {
            if (!__state) return;
            ___myCloud = __state;
            var wanted = Character.Where(e => e.Wanted).ToArray();
            var shape = __state.GetComponent<MeshFilter>();
            if (!square) square = Square(shape.sharedMesh);
            shape.sharedMesh = square;
            // Without any, the place stays empty but the arrow keeps working.
            if (wanted.Length == 0) __state.transform.localScale = Vector3.zero;
            for (var i = 0; i < wanted.Length; i++)
            {
                var button = i == 0 ? __state : UnityEngine.Object.Instantiate(__state.gameObject, __state.transform.parent, false).GetComponent<Renderer>();
                button.transform.localPosition += new Vector3(-Beside * i, 0, 0);
                button.transform.name = wanted[i].Name;
                button.material.mainTexture = wanted[i].Icon;
            }
            var more = Mathf.Max(0, wanted.Length - 1);
            ___myDelete.transform.localPosition += new Vector3(-Beside * more, 0, 0);
            ___myClose.transform.localPosition += new Vector3(-Beside * more, 0, 0);
            // Half of it goes to each side, so the whole row stays in the middle.
            ___slidePosition += Beside * more / 2;
        }

        internal static void FadeAlong(Renderer ___myCloud, int ___mySlot)
        {
            if (Character.Count < 2 || ___mySlot < 1 || !___myCloud) return;
            foreach (Transform other in ___myCloud.transform.parent)
            {
                if (other == ___myCloud.transform || !other.name.StartsWith("mod button ")) continue;
                var look = other.GetComponent<Renderer>();
                look.enabled = ___myCloud.enabled;
                if (look.enabled) look.material.color = ___myCloud.material.color;
                other.GetComponent<Collider>().enabled = ___myCloud.GetComponent<Collider>().enabled;
            }
        }

        // The game looks at this list from behind, so its own square is bent into shape instead of making a new one.
        private static Mesh Square(Mesh like)
        {
            var mesh = UnityEngine.Object.Instantiate(like);
            var size = mesh.bounds.size;
            mesh.vertices = mesh.vertices.Select(v => new Vector3(v.x / size.x, v.y / size.y, v.z) * 1.1f).ToArray(); // as high as "copy" beside it
            var uv = mesh.uv;
            float left = uv.Min(c => c.x), right = uv.Max(c => c.x), bottom = uv.Min(c => c.y), top = uv.Max(c => c.y);
            mesh.uv = uv.Select(c => new Vector2((c.x - left) / (right - left), (c.y - bottom) / (top - bottom))).ToArray();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>The game acts when the mouse button is let go. Remembers beforehand whether that is happening on one of ours.</summary>
        internal static void FindClick(int ___TouchCount, int ___currentPage, bool ___scrollMode, int ___editingSlot, Camera ___IOCamera, LayerMask ___subButtonsMask, out KeyValuePair<string, int> __state)
        {
            __state = new KeyValuePair<string, int>();
            RaycastHit hit;
            var let = Character.Count > 0 && ___TouchCount > 0 && !Input.GetMouseButton(0) && ___currentPage == 0 && !___scrollMode && ___editingSlot > 0;
            if (let && Physics.Raycast(___IOCamera.ScreenPointToRay(Input.mousePosition), out hit, 2000, ___subButtonsMask) && Character.Exists(e => e.Name == hit.transform.name))
                __state = new KeyValuePair<string, int>(hit.transform.name, ___editingSlot);
        }

        /// <summary>Closes the row like the game's own "copy" does.</summary>
        internal static void AfterInput(object __instance, KeyValuePair<string, int> __state)
        {
            if (__state.Key == null) return;
            var brain = Traverse.Create(__instance);
            brain.Field("editingSlotScript").Method("deactivate").GetValue();
            brain.Field("editingSlotScript").SetValue(null);
            brain.Field("editingSlot").SetValue(-1);
            brain.Method("unDimAll").GetValue();
            Press(Character, __state.Key, __state.Value);
        }
    }
}
