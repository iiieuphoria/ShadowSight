# ShadowSight

Concealment-based bot vision for **SPT 5.0.x**. Runs on its own. Built to layer on **SAIN**, **COMET**, **ORBIT** and **Fika 3.0.0**, all optional.

How fast a bot spots you, and how far away it can see you, depend on:
- **Light.** Shade, dark rooms and night corners hide you. Lamps, your flashlight, lasers and muzzle flash give you away.
- **Stillness.** Holding still keeps all of your concealment. Walking keeps about 60%. Sprinting keeps about 25%.
- **Cover.** Bushes, tall grass (prone or low), corners, overhangs and clutter.
- **Camo.** Gear that matches the surroundings helps: woodland in the woods, dark gear in the dark, white on snow. Bright gear (UNTAR blue, Pilgrim) stands out.
- **Silhouette.** A bright doorway or open sky behind you cancels most of your shadow.

Bot NVG and thermal cancel most of your darkness. A bot already fighting you mostly ignores your concealment, unless you move more than 4 m to a new spot.

A small bar in the upper right shows how visible you are, from `CONCEALED` to `EXPOSED`. Icons next to it show what is hiding you or giving you away.

With SAIN installed, SAIN still owns time of day, weather, pose, hearing and flashlight investigation.

## Install

1. Close the game.
2. Extract the zip into your SPT folder (the one with `EscapeFromTarkov.exe`). It contains `BepInEx/plugins/ShadowSight/` with both DLLs.
   - Without Fika, delete `ShadowSight.FikaSync.dll`. BepInEx skips it otherwise and logs a missing dependency.
   - With Fika, install both DLLs on **every client and on the headless/host machine**.
   - Bots run on the host, so the vision patches have to run there.
   - The host measures every player's light itself. Clients only send their foliage value.
   - Use the same version everywhere.
3. Launch the game and press F12 → *ShadowSight* to tune it.

No server mod. No changes to SAIN, COMET or ORBIT files. The mod opens no network connections of its own. The Fika part only sends your foliage value to the raid host through Fika.

**Uninstall:** delete `BepInEx/plugins/ShadowSight` and the two `com.iieuphoria.shadowsight*.cfg` files in `BepInEx/config`.

## Build

You need the .NET 10 SDK.

1. Copy `Fika.Core.dll` from the Fika 3.0.0 release to `build/refs/`, or pass its path with `-p:FikaCore=<path>`.
2. Run:

```
dotnet build src/ShadowSight.FikaSync -c Release
```

This builds both DLLs into `src/*/bin/Release/net10.0/`. The game and SPT libraries come from NuGet (`build/nuget.config`). To build only the main plugin, without Fika: `dotnet build src/ShadowSight -c Release`.

Logic check (no game needed): `dotnet run --project tests/VisionMathCheck`

## How it works

| Piece | What it does |
|---|---|
| `VisionSpeedPatch` | Postfix on `EnemyInfo.GetVisibilityChangeSpeedK`. It runs after SAIN's postfix and divides SAIN's result by ShadowSight's time-to-spot multiplier. |
| `VisionDistancePatch` | Patch on `EnemyPartVision.CalculatePartVisibility`, which gets the bot's extra sight range. It runs after SAIN's patch on the same method, so the current range is `VisibleDist` plus that value. (On 4.1 this was `EnemyInfo.GetAdditionalSensorDistance`. The game copies that method into its caller on 5.0, so a patch there never runs.) ShadowSight only shrinks that range: never below *Min vision distance*, and never while the bot already sees you. |
| `SceneLightSampler` | Measures light with **no cameras**: baked light probes, one sun/moon shadow ray (tree canopies count as shade), and nearby lamps from a 16 m grid. It reads lamp state from `CullingLightObject`, so shot-out lamps and power switches count. It samples each human 4×/s, or sooner if they move. It never samples per bot. It works the same on a headless host. |
| `FoliageProbe` | Checks bush cover around you and grass when you're prone or low. It runs 3×/s and fires no rays while you stay put. It also holds EFT's foliage value across the game's once-a-second reset. |
| `CamoEvaluator` | Builds a camo profile from your outer gear: armor, rig, backpack, helmet, face cover and clothing. It reads material tints where they carry colour, and item names (black, olive, multicam, coyote, snow, pilgrim…) where they don't. It only recomputes when your gear changes. |
| `CoverProfileProbe` | Fires 8 short rays to see how enclosed you are. It fires 2 rays per 0.1 s while you move and none while you're still. It also runs one silhouette ray per bot-target pair, at most 2×/s, and only when you're shadowed and 10–100 m from the bot. |
| `ModCompat` | Reads SAIN and COMET state through read-only reflection: SAIN's `TimeGainSightModifier`, SAIN's winter flag, and COMET's `LightBasedDetection`. It never patches them. |
| `VisionMath` | The calculation. It doesn't touch Unity and is checked by `tests/VisionMathCheck` (124 checks). |
| `FikaSync` | Each client sends its own foliage to the host (EFT simulates foliage on the owner's machine), at most 2×/s. It sends on change, always when you enter or leave cover, and as a keepalive every 5 s. |

The patches only apply **when the target is a human player**. Bot-vs-bot vision is unchanged.

The patches allocate nothing per call and run no physics. Everything heavy is cached per human. The debug overlay shows the sampler's cost.

**SAIN:**
- *Relative to ambient* (on by default) leaves "it's night" to SAIN. ShadowSight only reacts to how much darker or brighter you are than the time of day suggests.
- A pitch-black interior at night still gets a deep-shadow bonus.
- At dusk and night, SAIN already speeds up spotting for your lights and lasers. ShadowSight then keeps only half of its own light speedup, so the two don't stack into instant spotting.

**COMET:** COMET's light-based detection also slows spotting in shade. *COMET overlap mode* decides how the two share it:
- **AutoScale** (default): ShadowSight damps its shadow share to 75% and logs it at raid start.
- **FullStack:** both apply in full.
- **DeferShadowToComet:** COMET owns shadow speed. ShadowSight keeps vision distance, foliage, camo, lights and flashes.

**ORBIT:** no code is needed. ORBIT's `CheckLookEnemy` prefix stops dormant bots before these patches run.

## Settings (F12)

| Section | Settings |
|---|---|
| 1. General | Enabled, Show visibility bar, Show factor icons, Strength, Relative to ambient, Max slowdown (2.5×), Max speedup (0.65×), Close range (10 m), Deep shadow bonus |
| 2. Light sampler | Probe gain (calibration), outdoor probe weight, sun strength, shade fraction, moon strength, lamp gain, dark zone cap, night/indoor ambient |
| 3. Lights & lasers | Reveal seconds, muzzle/suppressed flash exposure, *Suppressor hides game flare*, white light/visible laser/IR light/IR laser exposure |
| 4. Night vision | NVG neutralize (70%), thermal neutralize (90%) |
| 5. Foliage & Grass | Foliage stealth, grass stealth (prone/low), prone terrain grass stealth, grass close fade (15 m) |
| 6. Concealment & Camo | Stillness weight, moving concealment retention (25%), camo strength, inconspicuous cover strength, silhouette penalty strength |
| 7. Vision Distance | Enable distance reduction, min distance scale (0.50), min vision distance (14 m) |
| 8. Compatibility | COMET overlap mode, COMET auto scale, SAIN night light dedupe, combat memory (6 s), reposition break distance (4 m), engaged concealment keep |
| 9. Bot types | Effect scale for bosses (0.5), followers, raiders/rogues, PMCs, scavs |
| 10. Debug | Overlay: light and its parts, ambient, inside/dark zone, COMET/SAIN state, foliage/grass/stillness/camo/cover/silhouette, last bot's speed and distance multipliers, sampler ms |
| FikaSync → Sync | Sends per second, change threshold |

### Calibrate once

1. Turn on *Debug → Show overlay*.
2. Stand in open daylight. *light* should read 0.85–1.0.
3. Stand in a normally lit room. *light* should read close to *amb*. If it doesn't, adjust *Light sampler → Probe gain*.

Lighting mods change probe brightness. That includes BrighterInteriors.

## Known limits

- Baked light probes are assumed to be baked for daytime, so they are scaled by time of day. If night interiors read wrong on a map, adjust *Probe gain* or *Lamp gain*.
- Overcast weather doesn't reduce direct sun yet.
- Camo reads tints and item names, not textures. Gear with neither a coloured tint nor a telling name counts as neutral.
- Winter detection needs SAIN. Without SAIN, maps are treated as non-winter.
- **Muzzle flash** is treated as a light source for *Reveal seconds* after each shot. The suppressor state is latched when the shot fires. The game boosts bot sight after *every* shot, suppressed or not. *Suppressor hides game flare* cancels that boost for suppressed shots. Bots still **hear** suppressed fire through SAIN.

## License

[MIT](LICENSE)
