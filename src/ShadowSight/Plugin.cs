using System;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using BepInEx.Configuration;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace ShadowSight
{
    [BepInPlugin(Guid, "Euphoria-ShadowSight", Version)]
    [BepInDependency(ModCompat.SainGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(ModCompat.CometGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "com.iieuphoria.shadowsight";
        public const string Version = "5.1.1";

        internal static new ManualLogSource Log;
        public static readonly Tuning Tuning = new Tuning();

        internal static ConfigEntry<bool> Enabled, ShowOverlay, ShowBar, ShowIcons;
        internal static ConfigEntry<float> BossScale, FollowerScale, RaiderScale, PmcScale, ScavScale;

        GameWorld _world;

        /// <summary>Unity calls nothing on a BasePlugin, so this passes the frames on.</summary>
        public sealed class Runner : MonoBehaviour
        {
            internal static Plugin Owner;
            public Runner(IntPtr pointer) : base(pointer) { }
            void Update() => Owner.Update();
            void OnGUI() => Owner.OnGUI();
        }

        public override void Load()
        {
            Log = base.Log;
            BindConfig();
            ModCompat.Init();
            SptPort.GameSky.Enable();
            new VisionSpeedPatch().Enable();
            new VisionDistancePatch().Enable();
            Runner.Owner = this;
            AddComponent<Runner>();

            Log.LogInfo($"ShadowSight {Version} loaded. SAIN {(ModCompat.SainPresent ? "detected" : "not found")}, " +
                        $"COMET {(ModCompat.CometPresent ? "detected" : "not found")}." +
                        (ModCompat.SainPresent || !Tuning.RelativeToAmbient ? "" : " Consider turning off 'Relative to ambient' (it assumes SAIN handles night)."));
        }

        void BindConfig()
        {
            var t = Tuning;
            const string general = "1. General", sampler = "2. Light sampler", lights = "3. Lights & lasers", nvg = "4. Night vision",
                foliage = "5. Foliage & Grass", camo = "6. Concealment & Camo", distance = "7. Vision Distance", compat = "8. Compatibility", types = "9. Bot types", debug = "10. Debug";

            Enabled = Config.Bind(general, "Enabled", true, "Master switch. Off = bots see exactly as SAIN/vanilla decide.");
            Bind(general, "Strength", t.Strength, "Global effect strength. 0 = off, 1 = default, 2 = double.", 0f, 2f, v => t.Strength = v);
            Bind(general, "Relative to ambient", t.RelativeToAmbient,
                "On (recommended with SAIN): only standing darker/brighter than the time of day expects matters - SAIN already handles 'it is night'. " +
                "Off: absolute darkness also slows bots (stacks with SAIN's night penalty).", v => t.RelativeToAmbient = v);
            Bind(general, "Max slowdown", t.MaxSlowdown, "Time-to-spot multiplier when fully hidden in darkness. 2.5 = bots take 2.5x longer.", 1f, 5f, v => t.MaxSlowdown = v);
            Bind(general, "Max speedup", t.MaxSpeedup, "Time-to-spot multiplier when fully lit up. 0.65 = bots spot you in 65% of the usual time.", 0.2f, 1f, v => t.MaxSpeedup = v);
            Bind(general, "Close range (m)", t.CloseRange, "Darkness bonus fades to zero as the bot gets closer than this. 0 = no fade.", 0f, 30f, v => t.CloseRange = v);
            Bind(general, "Deep shadow bonus", t.DeepShadowBonus,
                "Extra concealment in pitch-black interiors / dark zones, where 'relative to ambient' alone gives almost nothing at night.", 0f, 1f, v => t.DeepShadowBonus = v);
            ShowBar = Config.Bind(general, "Show visibility bar", true,
                "Small bar in the upper right: how visible you are to a typical bot without NVG. Green = concealed, yellow = normal, red = exposed.");
            ShowIcons = Config.Bind(general, "Show factor icons", true,
                "Show compact icons to the left of the visibility bar for the factors currently hiding or exposing you.");

            Bind(sampler, "Probe gain", t.BrightnessGain,
                "Calibration of baked light probes. Indoors in a normally lit room, 'light' should read close to 'amb' on the overlay. Raise if it reads low.",
                0.2f, 10f, v => t.BrightnessGain = v);
            Bind(sampler, "Outdoor probe weight", t.OutdoorProbeWeight, "Outdoors the probe is sky fill light; direct sun does the rest.", 0f, 1f, v => t.OutdoorProbeWeight = v);
            Bind(sampler, "Sun strength", t.SunStrength, "Brightness of standing in direct sun.", 0f, 1f, v => t.SunStrength = v);
            Bind(sampler, "Shade fraction", t.ShadeFraction, "Share of direct sun that still reaches you in shade (roof, wall, tree canopy).", 0f, 1f, v => t.ShadeFraction = v);
            Bind(sampler, "Moon strength", t.MoonStrength, "Brightness of open moonlight at night.", 0f, 0.3f, v => t.MoonStrength = v);
            Bind(sampler, "Lamp gain", t.FixtureGain, "How much nearby lamps light you up.", 0f, 2f, v => t.FixtureGain = v);
            Bind(sampler, "Dark zone cap", t.DarkZoneCap, "Max brightness in rooms the map marks as dark, unless a lamp is on you.", 0f, 1f, v => t.DarkZoneCap = v);
            Bind(sampler, "Night ambient", t.NightAmbient, "Expected outdoor light level at night (0..1).", 0f, 0.5f, v => t.NightAmbient = v);
            Bind(sampler, "Indoor ambient", t.IndoorAmbient, "Indoors, expected light = outdoor x this.", 0.1f, 1f, v => t.IndoorAmbient = v);

            Bind(lights, "Reveal seconds", t.RevealSeconds, "How long your muzzle flash counts as a light source after each shot.", 0f, 10f, v => t.RevealSeconds = v);
            Bind(lights, "Muzzle flash exposure", t.MuzzleFlashExposure,
                "An unsuppressed shot makes you at least this bright (0..1). Huge at night, irrelevant in daylight.", 0f, 1f, v => t.MuzzleFlashExposure = v);
            Bind(lights, "Suppressed flash exposure", t.SuppressedFlashExposure,
                "Same for a suppressed shot. Low = suppressed fire at night barely gives you away visually (bots can still hear it).", 0f, 1f, v => t.SuppressedFlashExposure = v);
            Bind(lights, "Suppressor hides game flare", t.SuppressorHidesGameFlare,
                "The game (and SAIN's FLARE_POWER 1.75 / FLARE_TIME 2.5) makes bots see you faster after EVERY shot, suppressed or not. On = cancel that boost for suppressed shots.",
                v => t.SuppressorHidesGameFlare = v);
            Bind(lights, "White light exposure", t.WhiteLightExposure, "A visible flashlight (weapon or helmet) makes you at least this bright (0..1).", 0f, 1f, v => t.WhiteLightExposure = v);
            Bind(lights, "Visible laser exposure", t.VisibleLaserExposure, "A visible laser makes you at least this bright (0..1).", 0f, 1f, v => t.VisibleLaserExposure = v);
            Bind(lights, "IR light exposure", t.IrLightExposure, "IR illuminator brightness - only to bots wearing NVG.", 0f, 1f, v => t.IrLightExposure = v);
            Bind(lights, "IR laser exposure", t.IrLaserExposure, "IR laser brightness - only to bots wearing NVG.", 0f, 1f, v => t.IrLaserExposure = v);

            Bind(nvg, "NVG neutralize", t.NvgNeutralize, "How much of your darkness advantage a bot's active NVG cancels. 0.7 = 70%.", 0f, 1f, v => t.NvgNeutralize = v);
            Bind(nvg, "Thermal neutralize", t.ThermalNeutralize, "Same for active thermal goggles.", 0f, 1f, v => t.ThermalNeutralize = v);

            Bind(foliage, "Foliage stealth", t.FoliageStealth, "Extra concealment inside or pressed against bushes/trees. 0 = off.", 0f, 1f, v => t.FoliageStealth = v);
            Bind(foliage, "Grass stealth (prone/low)", t.GrassStealth, "Concealment lying in real grass (low crouch gets 45% of it). Off on snow without winter camo.", 0f, 1f, v => t.GrassStealth = v);
            Bind(foliage, "Prone terrain grass stealth", t.ProneTerrainGrassStealth, "Lying on outdoor terrain where the grass has no colliders.", 0f, 1f, v => t.ProneTerrainGrassStealth = v);
            Bind(foliage, "Grass close fade (m)", t.GrassCloseFade, "Grass cover fades to nothing as a bot gets closer than this.", 0f, 50f, v => t.GrassCloseFade = v);

            Bind(camo, "Stillness weight", t.StillnessWeight, "How much moving costs you concealment. 0 = movement never matters.", 0f, 1f, v => t.StillnessWeight = v);
            Bind(camo, "Moving concealment retention", t.MovingConcealmentKeep, "Share of concealment kept while sprinting (walking keeps ~60%).", 0f, 1f, v => t.MovingConcealmentKeep = v);
            Bind(camo, "Camo strength", t.CamoStrength, "Gear colour vs surroundings (woodland in woods, dark in the dark, white on snow; bright gear stands out).", 0f, 2f, v => t.CamoStrength = v);
            Bind(camo, "Inconspicuous cover strength", t.CoverStrength, "Bonus for tucking into corners, under overhangs, behind clutter, especially low and still.", 0f, 1f, v => t.CoverStrength = v);
            Bind(camo, "Silhouette penalty strength", t.SilhouetteStrength, "How much a bright doorway/sky behind you cancels your shadow concealment.", 0f, 1f, v => t.SilhouetteStrength = v);

            Bind(distance, "Enable distance reduction", t.DistanceEnabled,
                "Concealment also shrinks how far bots can see you, not just how fast they notice you.", v => t.DistanceEnabled = v);
            Bind(distance, "Min distance scale", t.MinDistanceScale, "Bot vision range at full concealment, as a share of normal.", 0.25f, 1f, v => t.MinDistanceScale = v);
            Bind(distance, "Min vision distance (m)", t.MinVisionDistance, "Never shrink a bot's range below this: bots always see you up close.", 0f, 50f, v => t.MinVisionDistance = v);

            var comet = Config.Bind(compat, "COMET overlap mode", t.CometMode,
                "Only matters when COMET's light-based detection is on. AutoScale: damp ShadowSight's shadow slowdown so the two don't double-stack. " +
                "FullStack: ignore COMET. DeferShadowToComet: COMET owns shadow speed; ShadowSight keeps vision distance, foliage, lights and flashes.");
            t.CometMode = comet.Value;
            comet.SettingChanged += (_, __) => t.CometMode = comet.Value;
            Bind(compat, "COMET auto scale", t.CometAutoScale, "AutoScale mode: share of ShadowSight's shadow slowdown kept while COMET light detection is on.", 0f, 1f, v => t.CometAutoScale = v);
            Bind(compat, "SAIN night light dedupe", t.SainLightDedupe,
                "SAIN already speeds spotting for your lights/lasers at dusk/night. Share of ShadowSight's own light speedup kept then (day: always full).", 0f, 1f, v => t.SainLightDedupe = v);
            Bind(compat, "Combat memory seconds", t.CombatMemorySeconds,
                "After a bot saw you, concealment barely helps for this long if you stay near where it saw you.", 0f, 30f, v => t.CombatMemorySeconds = v);
            Bind(compat, "Reposition break distance (m)", t.RepositionBreakDistance,
                "Moving this far from where the bot last saw you restores your concealment against it.", 0f, 20f, v => t.RepositionBreakDistance = v);
            Bind(compat, "Engaged concealment keep", t.EngagedConcealmentKeep, "Share of concealment that still counts while a bot is engaged with you.", 0f, 1f, v => t.EngagedConcealmentKeep = v);

            BossScale = Config.Bind(types, "Bosses", 0.5f, Range("Effect scale vs bosses (incl. cultist priests). 0 = bosses ignore lighting."));
            FollowerScale = Config.Bind(types, "Followers", 0.8f, Range("Effect scale vs boss followers and cultist warriors."));
            RaiderScale = Config.Bind(types, "Raiders & Rogues", 0.8f, Range("Effect scale vs raiders, rogues and arena fighters."));
            PmcScale = Config.Bind(types, "PMCs", 1f, Range("Effect scale vs PMC bots."));
            ScavScale = Config.Bind(types, "Scavs & others", 1f, Range("Effect scale vs scavs and everything else."));

            ShowOverlay = Config.Bind(debug, "Show overlay", false,
                "On-screen readout: your light and its parts, ambient, inside/dark zone, COMET/SAIN state, last bot's speed and distance multipliers, sampler cost.");
        }

        static ConfigDescription Range(string text) => new ConfigDescription(text, new AcceptableValueRange<float>(0f, 2f));

        void Bind(string section, string key, float def, string desc, float min, float max, Action<float> apply)
        {
            var e = Config.Bind(section, key, def, new ConfigDescription(desc, new AcceptableValueRange<float>(min, max)));
            apply(e.Value);
            e.SettingChanged += (_, __) => apply(e.Value);
        }

        void Bind(string section, string key, bool def, string desc, Action<bool> apply)
        {
            var e = Config.Bind(section, key, def, desc);
            apply(e.Value);
            e.SettingChanged += (_, __) => apply(e.Value);
        }

        // Polling beats patching a raid-start method that changes names between EFT builds.
        void Update()
        {
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (world != _world)
            {
                _world = world;
                Exposures.Clear();
                VisionSpeedPatch.Clear();
                SceneLightSampler.Reset();
                ModCompat.ResetRaid();
            }
            if (world == null) return;
            if (Exposures.LocalProfileId == null && world.MainPlayer != null) Exposures.LocalProfileId = world.MainPlayer.ProfileId;
            if (!Enabled.Value) return;

            float now = Time.time;
            ModCompat.Tick(now, Tuning);
            SceneLightSampler.Tick(world, now, Tuning);
        }

        void OnGUI()
        {
            if (_world == null || _world.MainPlayer == null) return;
            var me = _world.MainPlayer;
            if (ShowBar.Value) VisibilityBar.Draw(me);
            if (!ShowOverlay.Value || Event.current.type != EventType.Repaint) return;
            var e = Exposures.Get(me.ProfileId);
            float ambient = VisionMath.Ambient(Exposures.SunZenith(Time.time), e.IsInside, Tuning);
            string comet = !ModCompat.CometPresent ? "-" : !ModCompat.CometLightActive ? "off" :
                Tuning.CometMode == CometMode.AutoScale ? "auto" : Tuning.CometMode == CometMode.FullStack ? "full" : "defer";
            var sight = new Sight { Distance = 100f, TypeScale = 1f };
            if (me.AIData != null) Exposures.FillTarget(ref sight, e, me.AIData, Time.time, Tuning);
            float camoDelta = VisionMath.CamoDelta(sight, e.Brightness < 0 ? ambient : e.Brightness, Tuning);
            GUI.Label(new Rect(20, 200, 900, 100),
                $"ShadowSight {Version}  light {(e.Brightness < 0 ? "n/a" : e.Brightness.ToString("F2"))} / amb {ambient:F2}  " +
                $"inside:{(e.IsInside ? "Y" : "N")} darkZone:{(e.IsDarkZone ? "Y" : "N")}  COMET:{comet}  SAIN t x{ModCompat.SainTimeMod:F2}\n" +
                $"probe {(e.Probe < 0 ? "n/a" : e.Probe.ToString("F2"))}  sun {e.Sun:F2}  moon {e.Moon:F2}  lamps {e.Fixtures:F2}  lights {e.Lights}\n" +
                $"foliage {sight.Foliage:F2} (grass {e.Grass:F2})  still {e.Stillness:F2}  camo {camoDelta:+0.00;-0.00} ({e.CamoLabel})  cover {e.Enclosure:F2}  silh {e.Silhouette:F2}\n" +
                $"last bot ({VisionSpeedPatch.LastLocalBot})  speed x{VisionSpeedPatch.LastLocalMultiplier:F2}  dist x{VisionSpeedPatch.LastLocalDistanceScale:F2}  |  " +
                $"sampler {SceneLightSampler.AvgMs:F3} ms (0 cams, {SceneLightSampler.FixtureCount} lamps)");
        }
    }
}
