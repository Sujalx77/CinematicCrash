# Cinematic Crash

A script mod for GTA V (PC, single player) by Sujal.

When you crash at high speed, the game goes into slow motion and a short movie-style camera plays. Black bars slide in from the top and bottom. You keep control of your car the whole time.

## What it does

The camera has 3 shots:

1. A high, wide shot of the crash.
2. A low shot from the side of the road.
3. A shot that follows the action:
   - If you were thrown out of the car, it follows you.
   - If you stayed in the car, an NPC is thrown out of his windshield and the camera follows him for the first half of the shot. Then it cuts to you and your car.

Then the bars slide away and the normal camera comes back.

The mod also adds a little extra damage to the front of your car. The engine starts to smoke and the hood can pop open.

## When it starts

You must be the driver. It starts in one of two ways:

- You hit something at 100 mph (161 km/h) or faster and lose at least 28 mph (45 km/h) of speed within half a second.
- You rub along a wall or a divider at 100 mph or faster for about a third of a second.

Road bumps, jumps and curbs should not start it. After a cinematic there is a 3 second wait before the next one.

## Requirements

- GTA V for PC (single player)
- Script Hook V
- Script Hook V .NET (version 3)
- Microsoft .NET Framework 4.8

Made and tested on GTA V Legacy. Other PC versions are not tested.

## Install

1. Install Script Hook V and Script Hook V .NET.
2. Copy `scripts/CinematicCrash.cs` and `scripts/CinematicCrash.ini` into the `scripts` folder in your GTA V folder.
3. Start the game. A "Cinematic Crash" message shows up a few seconds after the game loads.

To remove it, delete the two files.

## Controls

| Key   | What it does                          |
|-------|---------------------------------------|
| F10   | Turn the mod on or off                |
| Enter | Skip the cinematic while it is playing |

Both keys can be changed in the ini file.

## Settings

All settings are in `CinematicCrash.ini`, with a short note above each one. The main ones:

- `MinSpeedKmh=161` - lowest speed that can start a cinematic (km/h, 161 = 100 mph)
- `MinSpeedLossKmh=45` - how much speed you must lose in a crash
- `CooldownSeconds=3` - wait time between two cinematics
- `ScrapeEnabled=true` - the wall/divider rubbing trigger
- `NpcFlyOutOfWindshield=true` - set to false and shot 3 only follows you
- `TrackMs=4500` - length of shot 3 in milliseconds
- `Letterbox=true` - black bars on or off

## Known problems

- The camera can sometimes end up inside a building or behind a wall.
- The NPC who is thrown out can look odd with some cars.
- Not tested with other camera mods or slow-motion mods.
- If something goes wrong, the mod writes the error to `scripts\CinematicCrash.log` and resets itself.

Use it in single player only. Do not use script mods in GTA Online.

## Credits

Made by Sujal. Inspired by the crash camera in GTA 6 gameplay clips.
