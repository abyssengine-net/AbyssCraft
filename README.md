# AbyssCraft

A voxel sandbox game made with [AbyssEngine](https://abyssengine.net). Explore an endless world of blocks, dig into
it and build on it. AbyssCraft is the engine's demo game.

<img width="1206" height="637" alt="image" src="https://github.com/user-attachments/assets/5bc34a88-6a22-42cb-b1ae-564c2ccc48f0" />
<img width="1200" height="629" alt="image" src="https://github.com/user-attachments/assets/46ed1b6c-e3db-4107-9b12-d69bfcec70c1" />
<img width="1209" height="639" alt="image" src="https://github.com/user-attachments/assets/f20ebe43-8e4a-4372-bcfe-323e20cf0680" />
<img width="1204" height="637" alt="image" src="https://github.com/user-attachments/assets/ecae1b56-35a6-452a-abea-c713667c9c03" />

## Features

- An endless world made from a seed, with plains, forests, deserts, taiga, mountains and seas.
- Caves with coal, iron and gold, and glowing crystals deep down.
- Water with waves, and ice.
- A 20-minute day with a sun, a moon, stars and clouds.
- Survival and Creative modes.
- Health, fall damage and drowning in Survival.
- Torches and lanterns that light caves at night.
- Doors, ladders, rockets and nuclear bombs.
- A 36-slot inventory and a 9-slot hotbar.
- Saved worlds, and settings for graphics, controls and display.

## Platforms

| Platform | Status |
| --- | --- |
| Windows x64 | Supported |
| Linux x64 | Supported |
| macOS on Apple silicon | Supported |
| Android | Coming soon |

## Controls

| Action | Keyboard and mouse | Gamepad |
| --- | --- | --- |
| Move | W A S D or arrow keys | Left stick |
| Look | Mouse | Right stick |
| Jump, swim up, fly up | Space | A |
| Fly (Creative) | Space twice | A twice |
| Crouch, fly down, hold on to a ladder | Left Shift | Right stick press |
| Sprint | Left Ctrl | Left stick press |
| Break a block | Hold left mouse button | Right trigger |
| Place a block, fire a rocket, use a door | Right mouse button | Left trigger |
| Pick a hotbar slot | 1 to 9 or mouse wheel | Left and right bumpers |
| Pick the block you look at | Middle mouse button | |
| Inventory | E | Y |
| Switch Survival and Creative | X | |
| Pause | Escape | Start |
| Debug screen | F3 | |

To climb a ladder, walk into it. In the inventory, drag a stack to move it, add it to a stack of the same block,
or swap it with another stack.

## Run and build

1. Open the project in AbyssHub. The Hub installs the engine version the project uses.
2. To play, open `assets/scenes/Main.scene` and press **Play**.
3. To build, open **File ▸ Build Settings** and click **Build**. The game is built for your platform into
   `builds/`.

To build from the command line, run:

```
AbyssEditor --project <project folder> --build
```

The project uses the Physics 2D and Physics 3D packages. The editor restores them when it opens the project.

## Saves

A built game keeps its worlds and settings here:

| Platform | Folder |
| --- | --- |
| Windows | `%LOCALAPPDATA%\Null Software\AbyssCraft` |
| macOS | `~/Library/Application Support/Null Software/AbyssCraft` |
| Linux | `~/.local/share/Null Software/AbyssCraft` |

When you play in the editor, saves go to `cache/preferences` in the project instead.

## Project layout

| Folder | Contents |
| --- | --- |
| `assets/` | Textures, sounds, menus, the font and the scene |
| `scripts/` | The game's C# code |
| `shaders/` | WGSL shaders for the terrain, water, sky and clouds |
| `settings/` | Project settings |
| `tools/` | Programs that make the block textures and sounds |

The block textures, the icon and the sounds are generated. To make them again, run:

```
cd tools
dotnet run BlockTextures.cs
dotnet run BlockSounds.cs
```

The programs keep files you edited by hand. Add `--force` to replace them all.

## Credits

- **Bytesized** font by The Bytesized Project Authors (https://github.com/balt-dev/bytesized-gf), under the SIL
  Open Font License 1.1. See `assets/fonts/Bytesized/OFL.txt`.

Each build writes `THIRD-PARTY-NOTICES.txt` next to the game, with the licenses of everything it includes.

© Null Software LLC, 2026
