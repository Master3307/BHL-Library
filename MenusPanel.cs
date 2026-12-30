using System;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using UnityEngine;

namespace BattleheartMods
{
    /// <summary>One window that opens the windows of all mods: of every plugin with a public method OpenMenu().</summary>
    public class MenusPanel : Panel
    {
        private const string Hint = "Click a menu to open it. The keys work too, without this window.";

        private class Menu
        {
            public BaseUnityPlugin Mod;
            public string Name, About, Key;
            public Texture2D Icon;
        }

        private Menu[] menus = new Menu[0];
        private int scroll;
        private string note = Hint, hovered;

        private void Start()
        {
            Title = "Menus";
            menus = Chainloader.PluginInfos.Values.Where(p => p.Instance && !(p.Instance is LibraryPlugin) && p.Instance.GetType().GetMethod("OpenMenu", Type.EmptyTypes) != null)
                .Select(Read).OrderBy(m => m.Name).ToArray();
        }

        private static Menu Read(BepInEx.PluginInfo info)
        {
            var name = info.Metadata.Name;
            var config = info.Instance.Config;
            // The key that opens the window comes first in a mod's settings.
            var key = config.Keys.Select(k => config[k]).FirstOrDefault(s => s.SettingType == typeof(KeyCode) || s.SettingType == typeof(KeyboardShortcut));
            var none = key == null || key.GetSerializedValue() == "None" || key.GetSerializedValue() == "";
            return new Menu
            {
                Mod = info.Instance, Name = name.StartsWith("BHL ") ? name.Substring(4) : name, Icon = Icon(info.Instance),
                Key = none ? "No key" : "Key: " + key.GetSerializedValue(), About = key == null ? null : key.Description.Description
            };
        }

        private static Texture2D Icon(BaseUnityPlugin mod)
        {
            var assembly = mod.GetType().Assembly;
            var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n == "icon.png" || n.EndsWith(".icon.png"));
            if (name == null) return null;
            using (var stream = assembly.GetManifestResourceStream(name))
            {
                var data = new byte[stream.Length];
                stream.Read(data, 0, data.Length);
                var icon = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
                return icon.LoadImage(data) ? icon : null;
            }
        }

        protected override void Draw()
        {
            if (Event.current.type == EventType.Repaint) hovered = null;
            Rows(new Rect(34, 68, Width - 68, 448), (menus.Length + 1) / 2, 112, ref scroll, (row, place) =>
            {
                var width = (place.width - 12) / 2;
                for (var i = row * 2; i < Mathf.Min(menus.Length, row * 2 + 2); i++) Entry(menus[i], new Rect(place.x + i % 2 * (width + 12), place.y, width, 100));
            });
            if (menus.Length == 0) Write(new Rect(60, 64, Width - 120, 450), "None of your mods has a menu.", 27, Grey, TextAnchor.MiddleCenter);
            Write(new Rect(40, 548, Width - 80, 140), hovered ?? note, 26, Ink, TextAnchor.MiddleLeft, true);
        }

        private void Entry(Menu menu, Rect place)
        {
            if (Over(place) && Event.current.type == EventType.Repaint) hovered = note == Hint ? menu.About : null;
            var pressed = Button(place, "");
            if (menu.Icon) GUI.DrawTexture(new Rect(place.x + 12, place.y + 12, 76, 76), menu.Icon);
            else Slot(new Rect(place.x + 12, place.y + 12, 76, 76), null);
            Write(new Rect(place.x + 104, place.y + 14, place.width - 120, 40), menu.Name, 30, Color.white, TextAnchor.MiddleLeft);
            Write(new Rect(place.x + 104, place.y + 54, place.width - 120, 30), menu.Key, 21, Grey, TextAnchor.MiddleLeft);
            if (!pressed) return;

            // The other window closes this one. A mod that has no use for its window here leaves everything as it is.
            var fine = Library.Try(menu.Mod.Info.Metadata.GUID, "opening its menu", () => menu.Mod.GetType().GetMethod("OpenMenu", Type.EmptyTypes).Invoke(menu.Mod, null));
            if (!Closing) note = fine ? menu.Name + " can't be opened here. Some menus need a loaded character, others only work in a level." : menu.Name + " could not be opened. The log says why.";
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            foreach (var menu in menus) if (menu.Icon) Destroy(menu.Icon);
        }
    }
}
