# Pogo Patrol 2K27

A 3D canyon platformer in Godot 4.7 (.NET / C#) with LAN co-op for up to 4 players.
Pogo-stick across acid, zap glorbs and sentry drones, collect keycards and the four
missing parts of the STAR HOPPER, then blast off.

## Setup

1. Install the .NET SDK (8 or newer) and the **.NET build** of Godot 4.7:
   `winget install GodotEngine.GodotEngine.Mono`
2. Point the `GODOT` environment variable at the Godot executable (the IDE launch
   profiles use it), e.g.
   `setx GODOT "%LOCALAPPDATA%\Microsoft\WinGet\Packages\GodotEngine.GodotEngine.Mono_Microsoft.Winget.Source_8wekyb3d8bbwe\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe"`
3. Open `Keen2k27.sln` in Visual Studio or Rider and run the **Play** profile, or open
   `project.godot` in Godot and press F5. On a fresh clone, run the **Editor** profile
   once (or open the project in Godot) so it imports the textures.

## Controls

WASD move · mouse / Q E camera · Space jump · Shift pogo (hold Space on the bounce for a
super bounce) · click / F fire · Esc menu. Gamepads work too.

## Multiplayer

From the title screen press **2** to host or **3** to find games on the LAN (**L** joins a
game on the same PC). Uses UDP ports 47777 (discovery) and 47778 (game); allow Godot
through Windows Firewall on the host.

## Code map

- `scripts/Main.cs` - menus, lobby, round flow, debug switches (`--selftest`, `--autostart`, ...)
- `scripts/Level.cs` - builds the level and is the network hub (all RPCs go through it)
- `scripts/Player.cs`, `Glorb.cs`, `Sentry.cs`, `Projectile.cs` - characters and combat
- `scripts/Pickup.cs`, `Door.cs`, `Rocket.cs`, `MovingPlatform.cs`, `Props.cs` - level objects
- `scripts/GameState.cs`, `Net.cs`, `Sfx.cs` - autoloads (team state, LAN, synthesized sounds)
- `scripts/Hud.cs`, `CameraRig.cs`, `Kit.cs` - HUD and radar, camera, mesh/material helpers

## Art

The textures in `assets/textures` (rock, cliff, mesa, ground, acid, rust, the metal
deck and the sky with its moons) are cut from the concept images.
`tools/make_assets.py` rebuilds them:
`py -I tools/make_assets.py <folder with the source jpegs> assets` (needs Pillow and
numpy). The source images are expected as `gameplay.jpeg` and `rocket_scene.jpeg`.
