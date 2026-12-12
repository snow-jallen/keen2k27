# Pogo Patrol 2K27

A side-scrolling pogo platformer in Godot 4.7 (.NET / C#) with LAN co-op for up to 4
players. Run, jump and pogo across an alien canyon, stun glorbs, dodge klankers and
sentry drones, collect keycards to open the blast doors, find the four missing parts of
the STAR HOPPER and blast off.

## Setup

1. Install the .NET SDK (8 or newer) and the **.NET build** of Godot 4.7:
   `winget install GodotEngine.GodotEngine.Mono`
2. Point the `GODOT` environment variable at the Godot executable (the IDE launch
   profiles use it), e.g.
   `setx GODOT "%LOCALAPPDATA%\Microsoft\WinGet\Packages\GodotEngine.GodotEngine.Mono_Microsoft.Winget.Source_8wekyb3d8bbwe\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe"`
3. Open `Keen2k27.sln` in Visual Studio or Rider and run the **Play** profile, or open
   `project.godot` in Godot and press F5. On a fresh clone or after pulling new art, run
   the **Editor** profile once (or `& $env:GODOT --path . --headless --import`) so Godot
   imports the images.

## Controls

A D / arrows move · Space (or Z) jump · Shift (or X) pogo, hold Space on the bounce for a
super bounce · Ctrl / F / click fire, hold W / Up to aim up · S + Space drops through
metal ledges · Esc menu. Gamepads work too.

Glorbs only shove you around; jump on one to stun it. Klankers, drones, drone shots,
acid and crystal spikes cost a life. You can bounce off a klanker's head.

On a touch screen: drag anywhere on the left half for a thumb stick (left/right run, push
up to aim up, down + JUMP drops through ledges); JUMP, POGO and FIRE sit under the right
thumb, with a pause button at the top. Menu options become buttons. The touch controls
show on phones and as soon as any screen is touched, and hide again when a keyboard or
gamepad is used.

## Multiplayer

From the title screen press **2** to host or **3** to find games on the LAN (**L** joins a
game on the same PC, **A** types in the host's address). Uses UDP ports 47777 (discovery)
and 47778 (game); allow Godot through Windows Firewall on the host. Phones and PCs can
play together on the same Wi-Fi. If the search finds nothing (some routers block
broadcasts), use **type in the host's address** with the address shown on the host's
HOSTING screen.

## Android

`export_presets.cfg` has an Android preset (arm64, package `edu.snow.pogopatrol2k27`,
landscape, immersive). It needs, once:

1. The Godot 4.7.2 .NET export templates (Editor > Manage Export Templates, or unzip the
   `android_*` files from the `.tpz` into `%APPDATA%/Godot/export_templates/4.7.2.stable.mono`).
2. The Android SDK with `platform-tools` and `build-tools`, plus JDK 17 or newer, set in
   Editor Settings > Export > Android (`android_sdk_path`, `java_sdk_path`) along with a
   debug keystore.

Then build a debug APK:

```
Godot_v4.7.2-stable_mono_win64_console.exe --headless --path . --export-debug Android build/android/PogoPatrol2K27.apk
```

Install it with `adb install -r build/android/PogoPatrol2K27.apk`, or copy the APK to the
phone and open it (allow installs from unknown sources). Mobile uses the Compatibility
renderer. Test the touch layout on a PC with `-- --touch` (add `--resolution 1600x720`
for a phone-shaped window); a `--demo` script then taps the on-screen buttons.

## iOS

There is an iOS preset too, but Godot can only export C# games for iOS **on a Mac**. On
Windows it stops with "requires macOS". On a Mac you need:

1. Xcode, the .NET 8 SDK, Godot 4.7.2 .NET and its export templates.
2. An Apple ID signed in to Xcode. A free account can put the game on your own iPhone for
   7 days at a time; a paid developer account ($99/yr) lasts a year and allows TestFlight.
3. Your Team ID in the iOS preset (`application/app_store_team_id`, found in Xcode >
   Settings > Accounts).

Then export:

```
godot --headless --path . --export-debug iOS build/ios/PogoPatrol2K27.ipa
```

That writes `build/ios/PogoPatrol2K27.ipa` plus the Xcode project next to it. Open the
`.xcodeproj` in Xcode, plug in the phone, pick it as the run target and press Run. The first time, the iPhone needs Developer Mode on (Settings > Privacy &
Security) and asks to allow the game on the local network. iOS blocks the LAN search, so
an iPhone joins by typing in the host's address, and a PC joins an iPhone host the same
way, using the address on the iPhone's HOSTING screen.

## Code map

- `scripts/Main.cs` - menus, lobby, round flow, debug switches (`--selftest`, `--autostart`, ...)
- `scripts/LevelMap.cs` - the level layout (tile grid plus things to spawn)
- `scripts/Level.cs` - builds the level, camera, parallax backdrop and decor; the network hub (all RPCs go through it)
- `scripts/Terrain.cs` - draws the painted rock tiles and builds the collision
- `scripts/Player.cs` - the hero: movement, pogo, blaster, network sync and the drawn character
- `scripts/Glorb.cs`, `Klanker.cs`, `Sentry.cs`, `Projectile.cs` - enemies and combat
- `scripts/Pickup.cs`, `LevelObjects.cs` (doors, hover platforms, acid, checkpoints), `Rocket.cs`
- `scripts/GameState.cs`, `Net.cs`, `Sfx.cs` - autoloads (team state, LAN, synthesized sounds)
- `scripts/Hud.cs`, `Kit.cs` - HUD and radar, drawing helpers
- `scripts/TouchControls.cs` - on-screen thumb stick and buttons for phones and tablets

## Art

The scenery, props and pickups come from the concept images: the starry sky with its
moons and the distant canyon with the alien spires (`assets/bg`), the sandstone rock, the
ground, the acid, the rusty pipes and metal deck (`assets/textures`), and the crystals,
hover platform, keycards, soda can, lollipop and chocolate bar (`assets/sprites`). The
characters (the hero, glorbs, klankers and drones) and the STAR HOPPER are original and
drawn in code.

To rebuild the images from the source jpegs (saved as `gameplay.jpeg` and
`rocket_scene.jpeg`), with Pillow, numpy and scipy installed:

    py -I tools/make_assets.py <folder with the jpegs> assets
    py -I tools/make_sprites.py <folder with the jpegs> assets
