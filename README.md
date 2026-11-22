# AbyssCraft

A voxel sandbox game made with [AbyssEngine](https://abyssengine.net): an endless world of blocks to
explore, dig into and build on. It is the engine's demo game, built to show what a game made with
AbyssEngine can do and to find what the engine still needs.

<img width="1206" height="637" alt="image" src="https://github.com/user-attachments/assets/5bc34a88-6a22-42cb-b1ae-564c2ccc48f0" />
<img width="1200" height="629" alt="image" src="https://github.com/user-attachments/assets/46ed1b6c-e3db-4107-9b12-d69bfcec70c1" />
<img width="1209" height="639" alt="image" src="https://github.com/user-attachments/assets/f20ebe43-8e4a-4372-bcfe-323e20cf0680" />
<img width="1204" height="637" alt="image" src="https://github.com/user-attachments/assets/ecae1b56-35a6-452a-abea-c713667c9c03" />


## Platforms

| Platform | Status |
| --- | --- |
| Windows x64 | Builds and plays |
| Linux x64 | Builds and plays |
| macOS on Apple Silicon | Builds and plays |
| Android | Coming soon |

## What is in it

- **An endless world from a seed**: plains, forests, deserts, snowy taiga and mountains, with seas,
  beaches, trees, flowers and tall grass. Caves wind through the rock, with caverns deep down,
  veins of coal, iron and gold, and crystals glowing pale blue on the floors of the deepest.
- **Water and ice**: the water's ripples drift as it moves, its surface rises and falls with the
  waves, and ice shines in the sun and the moonlight as the water does.
- **Day and night**: a day lasts twenty minutes. The sun and the moon cross the sky, the stars come
  out at night, and clouds drift past overhead. The sky deepens from the horizon to straight up,
  orange low down at dusk, and glows round the sun and, faintly, the moon; the sun shines, a glow
  spreading round it. The shadows they cast turn a quarter of a degree at a time, so they stand still
  in between instead of crawling at every frame.
- **Survival and Creative**: a world is made in either mode, and X switches between them at any
  time. In Survival blocks are dug for, each taking as long as it is hard, and used up as they are
  placed, and you have health. In Creative every block is in the inventory to take, any block breaks
  at once, bedrock too, nothing runs out or drops, nothing hurts, and you fly by pressing Jump twice
  quickly. A new world starts with nothing in hand either way.
- **Health**: ten hearts in Survival. A fall from higher than three blocks hurts, landing in water
  does not; under water your breath runs out after fifteen seconds and then you drown; blasts hurt
  the nearer they are. Unhurt for a few seconds, you heal. When you die, what you carried drops where
  you fell and you come back on dry land ten to sixteen blocks away, or on the nearest shore out at
  sea.
- **Moving around**: walk, sprint, jump, crouch (which stops you walking off an edge), swim, and in
  Creative fly.
- **Building**: dig blocks out, cracking as they go and dropping as items to pick up, and place them,
  with a 36-slot inventory and a 9-slot hotbar; the middle button picks the block looked at.
- **Light**: torches stand on a block or lean out from its side, and a lantern block glows; each
  lights the blocks round it warm, as far as fourteen blocks, by night and in caves, and the crystals
  light theirs cold. A torch drops when the block holding it is broken. One held in the hand lights
  the way as one put down there would, and a broken block's bits, items lying about and rockets are
  lit by the light where they are.
- **Doors and ladders**: a door stands two blocks tall facing the way you look, its window see-through,
  and Use swings it open or shut about its hinge, creaking open and thudding shut; you bump into the
  door itself and walk through the rest of the doorway. A ladder goes on the side of a block; walk
  into it or hold Jump to climb, crouch to hold on, and let go to slide down unhurt.
- **Rockets**: held, Use fires one straight ahead, trailing smoke; it goes off at the first thing it
  meets, or after four seconds in the air, clearing the blocks within six and a half of it in fire
  and smoke and throwing back anything near.
- **Nuclear bombs**: one put down counts ten seconds down on its display, beeping, and flashes white
  for the last two. Then it clears every block within 24 of it in a blast sweeping out over half a
  second: the sky flashes white, fire bursts out, a mushroom cloud rises over the crater and the sea
  floods in. Another bomb or a rocket's blast sets one off at once; broken in time, it never goes off.
- **Sounds and particles**: every block breaks and is stepped on with a sound of what it is made of,
  and flies apart into bits that are lit like the world around them; a hard fall kicks up bits of
  the ground landed on.
- **Worlds and settings**: worlds are saved and loaded by name. View distance, field of view, mouse
  speed, VSync, a frame cap and fullscreen can be changed at any time, and so can bloom, the glow
  round the sun, fire and a bomb's flash, and depth of field, which keeps sharp what the crosshair is
  on and blurs what is nearer and farther, the focus following it as a camera's does.
- **A debug screen** (F3): frame rate, position, the block looked at, the world's seed and the
  system it runs on.

## Controls

| Action | Keyboard and mouse | Gamepad |
| --- | --- | --- |
| Move | W A S D, or the arrow keys | Left stick |
| Look | Mouse | Right stick |
| Jump, swim up, fly up | Space | A |
| Fly (Creative) | Jump twice quickly | A twice quickly |
| Climb a ladder | Walk into it, or hold Space; Left Shift holds on | A; right stick press holds on |
| Crouch, fly down | Left Shift | Right stick press |
| Sprint (press once) | Left Ctrl | Left stick press |
| Break a block (hold) | Left mouse button | Right trigger |
| Place a block, fire a rocket, open or shut a door | Right mouse button | Left trigger |
| Pick a hotbar slot | 1 to 9, or the mouse wheel | Left and right bumpers |
| Pick the block looked at | Middle mouse button | |
| Inventory, or every block in Creative | E | Y |
| Switch between Survival and Creative | X | |
| Pause | Escape | Start |
| Debug screen | F3 | |

Sprint stays on once pressed, until you stop moving, crouch or walk into something. Items a broken
block drops are picked up as you come within a block of them, while the inventory has room.

In the inventory, drag a stack to move it, put it on a stack of the same block to add to that stack,
or drop it on another stack to swap the two. In Creative, click a block to take a stack of it, and
click one while carrying a stack to throw that stack away.

## Saves

A built game keeps its worlds and settings in its own folder:

| Platform | Folder |
| --- | --- |
| Windows | `%LOCALAPPDATA%\Null Software\AbyssCraft` |
| macOS | `~/Library/Application Support/Null Software/AbyssCraft` |
| Linux | `~/.local/share/Null Software/AbyssCraft` (or under `$XDG_DATA_HOME` where it is set) |

Each world is in `worlds/<name>`. Played in the editor, the game keeps its saves in the project's
`cache/preferences` instead, so trying it there never touches a player's worlds.

## Building

AbyssCraft needs AbyssEngine 0.1.3, installed with AbyssHub. Open the project from AbyssHub or in
the editor; the packages it uses, Physics 3D and Physics 2D, are restored from
`settings/packages.json` as it opens.

- **Play it in the editor**: open `scenes/Main.scene` and press Play.
- **Build it**: File ▸ Build Settings, then Build. The game is built for the platform the editor runs
  on, into `builds/win64`, `builds/linux64` or `builds/macos` (an app there).
- **From the command line**: `AbyssEditor --project <the project's folder> --build` builds it the
  same way and quits, its exit code saying whether it built.

## How the project is laid out

| Folder | What is in it |
| --- | --- |
| `assets/` | The block textures, sounds, menus and their styles, the font, the scene and the effects |
| `scripts/` | The game's C#: terrain, meshing, lighting, the player and their health, the inventory, the modes, rockets and bombs, menus and saves |
| `shaders/` | The game's own WGSL shaders: the terrain and the water, with its waves, lit by the sky, fire and crystals; the sun, the stars and the clouds |
| `settings/` | The project's settings: Player, the build, input, the interface and packages |
| `tools/` | The programs that draw the block textures and make the sounds |

The block textures, the icon and the sounds are made by the programs in `tools/`, so the game carries
nothing of anybody else's but its font. Run them from that folder:

```
cd tools
dotnet run BlockTextures.cs
dotnet run BlockSounds.cs
```

Each keeps a file somebody has changed by hand; pass `--force` to make every one again.

## Credits and licenses

- **Bytesized**, the font every menu is drawn in, by The Bytesized Project Authors
  (https://github.com/balt-dev/bytesized-gf), under the SIL Open Font License 1.1:
  `assets/fonts/Bytesized/OFL.txt`.
- **AbyssEngine**, and the software it carries, each under its own license.

Every build writes `THIRD-PARTY-NOTICES.txt` beside the game, with the license of everything it
carries, the font's included.

© Null Software LLC, 2026
