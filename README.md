<h1 align="center">BHL Library</h1>

<p align="center">The shared engine for <a href="https://store.steampowered.com/app/1122490">Battleheart Legacy</a> mods.</p>

<h2>👀・What it does</h2>

Mods hand the library what they want to add or change, and it takes care that they don't get in each other's way:

- **Add** items, heads for the character customizer, places on the map, pictures and models
- **Change** items that are already in the game, and replace pictures and models
- **Keep** things in each character's save
- **Windows** in the style of the game, with its sounds
- **Buttons** in the pause menu, on the map and in the list of characters, side by side and never on top of each other

If two mods want the same thing, the game goes on and [BHL Mod Manager](https://github.com/Master3307/BHL-Mod-Manager) shows which ones. Saves stay usable without mods. None of the game's files are changed.

It also mends two mistakes of the game itself. If you moved the mouse while holding the bin beside a character, the game could freeze.

The game keeps 20 characters. When all places are taken, "New", "Copy" and "New Game+" now say so. Without the library, the game lets you make another character and then drops it without a word.

Players need it if another mod asks for it. It also has a menu that opens all other mod menus, with <kbd>F2</kbd>:

<p align="center"><img src="screenshots/menus.png" alt="A menu with a button for each mod that has a menu" width="600"></p>

Do you want to make a mod? Everything is explained in the [modding guide](https://bhl-modding-guide.master3307.org).

<h2>⚙️・Settings</h2>

Change them in [BHL Mod Manager](https://github.com/Master3307/BHL-Mod-Manager), or in the file of this mod in `BepInEx/config`.

| Setting | At first | |
| :--- | :---: | :--- |
| Key | F2 | Opens and closes the menu of all mod menus. |

<h2>📦・Install</h2>

**The easy way:** `Battleheart-Legacy-Mods.zip` from [the mod manager's releases](https://github.com/Master3307/BHL-Mod-Manager/releases) has an installer for Windows, Linux and Steam Deck, with this mod and all others from the family.

**By hand:** with [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) (32-bit, `win_x86`) in the game folder, put `BHLLibrary.dll` into `BepInEx/plugins`.

To remove the mod, use the mod manager or delete the file. Your saves keep working.

<h2>🧩・More</h2>

- **[All mods](https://github.com/Master3307/BHL-Mod-List)**: every mod for the game, with pictures of what they do
- **[Mod Manager](https://github.com/Master3307/BHL-Mod-Manager)**: install, update and set up mods inside the game
- **[Modding guide](https://bhl-modding-guide.master3307.org)**: play with mods or make your own, step by step

<h2>🔨・Build</h2>

With the [.NET SDK](https://dotnet.microsoft.com/download) installed:

```sh
dotnet build -c Release
```

You find the mod in `bin/Release/net35`.

<h2>❕・Credits</h2>

Battleheart Legacy is made by Mika Mobile. This is a fan mod, not made or supported by them, and it contains no game files. The mod is vibecoded with [Claude AI](https://claude.com/claude-code) and released under the [MIT License](LICENSE).
