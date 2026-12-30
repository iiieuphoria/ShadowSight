using System;

namespace ShadowSight
{
    [Flags]
    public enum Lights : byte
    {
        None = 0,
        White = 1,
        VisibleLaser = 2,
        IrLight = 4,
        IrLaser = 8,
    }

    /// <summary>Active concealment/exposure modifiers for the HUD icon row.</summary>
    [Flags]
    public enum VisibilityFactors : ushort
    {
        None = 0,
        Shadow = 1 << 0,
        Foliage = 1 << 1,
        Cover = 1 << 2,
        CamoMatch = 1 << 3,
        LitUp = 1 << 4,
        TacticalLight = 1 << 5,
        IrOnly = 1 << 6,
        MuzzleFlash = 1 << 7,
        Moving = 1 << 8,
        CamoMismatch = 1 << 9,
    }

    /// <summary>How ShadowSight shares outdoor shadow speed with COMET's own light-based detection.</summary>
    public enum CometMode
    {
        AutoScale,          // COMET light detection on: damp our pure-shadow speed share
        FullStack,          // ignore COMET, full ShadowSight values
        DeferShadowToComet, // COMET light detection on: COMET owns shadow speed, we keep the rest
    }

    public enum BotClass { Scav, Pmc, Raider, Follower, Boss }

    /// <summary>Live tuning values. Plugin copies config into this; defaults here are the config defaults.</summary>
    public sealed class Tuning
    {
        public bool RelativeToAmbient = true;
        public float Strength = 1f;
        public float MaxSlowdown = 2.5f;
        public float MaxSpeedup = 0.65f;
        public float CloseRange = 10f;
        public float WhiteLightExposure = 0.85f;
        public float VisibleLaserExposure = 0.45f;
        public float IrLightExposure = 0.85f;
        public float IrLaserExposure = 0.45f;
        public float NvgNeutralize = 0.7f;
        public float ThermalNeutralize = 0.9f;
        public float FoliageStealth = 0.4f;
        public float RevealSeconds = 2.5f;          // muzzle flash window after a shot (SAIN's FLARE_TIME is 2.5)
        public float MuzzleFlashExposure = 0.9f;    // unsuppressed shot lights you up this much
        public float SuppressedFlashExposure = 0.1f;
        public bool SuppressorHidesGameFlare = true; // cancel the game's every-shot sight boost when suppressed
        public float NightAmbient = 0.05f;
        public float IndoorAmbient = 0.5f;
        public float BrightnessGain = 1.5f;         // light-probe luminance calibration

        // Night deep shadow (pitch-black interiors/dark zones, where relative mode alone gives almost nothing).
        public float DeepShadowThreshold = 0.06f;
        public float DeepShadowBonus = 0.45f;

        // Combat awareness: concealment kept while the bot is engaged with you.
        public float EngagedConcealmentKeep = 0.15f;
        public float CombatMemorySeconds = 6f;
        public float RepositionBreakDistance = 4f;
        public float HitMemorySeconds = 5f;

        // Vision distance.
        public bool DistanceEnabled = true;
        public float MinDistanceScale = 0.5f;
        public float MinVisionDistance = 14f;

        // Stack compatibility.
        public CometMode CometMode = CometMode.AutoScale;
        public float CometAutoScale = 0.75f;
        public float SainLightDedupe = 0.5f;        // share of our light/laser speedup kept while SAIN's night light boost runs

        // Scene light sampler.
        public float SunStrength = 0.85f;
        public float ShadeFraction = 0.12f;         // share of direct sun that still reaches you in shade
        public float MoonStrength = 0.06f;
        public float OutdoorProbeWeight = 0.3f;     // outdoors the probe is sky fill; sun does the rest
        public float FixtureGain = 0.35f;
        public float DarkZoneCap = 0.15f;
        public float FoliageHoldSeconds = 1.25f;    // bridges EFT's 1 s foliage reset
        public float FoliageDecaySeconds = 0.4f;

        // M2: stillness, grass, camo, cover, silhouette.
        public float MovingConcealmentKeep = 0.25f;  // share of concealment kept while sprinting
        public float StillnessWeight = 1f;           // 0 = movement never costs concealment
        public float GrassStealth = 0.55f;           // prone in real grass colliders (low crouch gets 45% of it)
        public float ProneTerrainGrassStealth = 0.3f; // prone on outdoor terrain without grass colliders
        public float GrassCloseFade = 15f;
        public float CamoStrength = 1f;
        public float CamoNearFade = 12f;             // camo does nothing closer than this...
        public float CamoFullDistance = 35f;         // ...and fully counts from here
        public float CoverStrength = 0.25f;
        public float SilhouetteStrength = 1f;
    }

    /// <summary>How much a player's visible gear reads as each kind of camouflage, 0..1 per axis.</summary>
    public struct CamoProfile
    {
        public float Darkness, Woodland, Urban, Winter, HighVis;

        public void Add(in CamoProfile o, float w)
        {
            Darkness += o.Darkness * w;
            Woodland += o.Woodland * w;
            Urban += o.Urban * w;
            Winter += o.Winter * w;
            HighVis += o.HighVis * w;
        }

        public void Scale(float k)
        {
            Darkness *= k;
            Woodland *= k;
            Urban *= k;
            Winter *= k;
            HighVis *= k;
        }

        public string Dominant()
        {
            float best = 0.15f;
            string name = "None";
            if (Darkness > best) { best = Darkness; name = "Dark"; }
            if (Woodland > best) { best = Woodland; name = "Woodland"; }
            if (Urban > best) { best = Urban; name = "Urban"; }
            if (Winter > best) { best = Winter; name = "Winter"; }
            if (HighVis > best) name = "HighVis";
            return name;
        }
    }

    /// <summary>Everything known about one bot looking at one target, at one moment.</summary>
    public struct Sight
    {
        public float Ambient;       // expected brightness for time of day / indoors, 0..1
        public float Brightness;    // measured target brightness 0..1, negative = unknown
        public float Foliage;       // 0..1
        public float Distance;      // metres
        public float SinceShot;     // seconds since the target last fired
        public bool Suppressed;     // target's last shot was suppressed
        public float GameFlare;     // the game's own post-shot sight speed boost currently active (1 = none)
        public float TypeScale;     // per bot-type effect scale
        public Lights Lights;
        public bool Nvg;
        public bool Thermal;
        public bool IsInside;
        public bool IsDarkZone;
        public bool Engaged;        // bot sees you now, or saw you here moments ago, or traded hits
        public bool Visible;        // bot currently has you visible
        public bool CometActive;    // COMET's own light-based detection is on
        public float SainTimeMod;   // SAIN's TimeGainSightModifier (>1 = SAIN boosts lights at night), 0/1 = none

        // M2
        public float Moving;        // 0 = still, 1 = sprinting
        public float Grass;         // grass concealment, already posture-qualified (see VisionMath.GrassCover)
        public float Enclosure;     // 0 = open field, 1 = tucked into a corner/under an overhang
        public bool Prone;
        public float PoseLevel;     // EFT pose: 1 = standing, 0 = full crouch
        public CamoProfile Camo;
        public bool NoBackpack;
        public bool OnTerrain;      // standing on outdoor terrain (not floors/roads/rubble)
        public bool Winter;
        public float Silhouette;    // 0..1, backlit against a bright background
    }

    /// <summary>Pure math, no Unity: unit-checked by tests/VisionMathCheck.</summary>
    public static class VisionMath
    {
        /// <summary>
        /// Multiplier on bot time-to-see. &gt;1 = slower to spot (darker than expected), &lt;1 = faster (lit up).
        /// </summary>
        public static float TimeMultiplier(in Sight s, Tuning t)
        {
            float m = Core(s, t, speed: true);
            // The game boosts sight on every shot, suppressor or not (TryPlayShootSound -> UseFlare). Undo it when suppressed;
            // our own flash exposure already decides how visible that shot was.
            if (s.Suppressed && t.SuppressorHidesGameFlare && s.GameFlare > 1f) m *= s.GameFlare;
            return m;
        }

        /// <summary>Total time multiplier bots end up with, including the game's flare boost we didn't undo (for the HUD).</summary>
        public static float TotalTimeMultiplier(in Sight s, Tuning t)
            => TimeMultiplier(s, t) / Math.Max(1f, s.GameFlare);

        /// <summary>Scale on the bot's effective vision range, in [MinDistanceScale, 1]. Only concealment shrinks it.</summary>
        public static float DistanceScale(in Sight s, Tuning t)
        {
            if (!t.DistanceEnabled || s.Visible || t.MaxSlowdown <= 1f) return 1f;
            float m = Core(s, t, speed: false);
            if (m <= 1f) return 1f;
            float f = Clamp((m - 1f) / (t.MaxSlowdown - 1f), 0f, 1f);
            return 1f - f * (1f - t.MinDistanceScale);
        }

        /// <summary>Change to add to the sensor-distance result so the range becomes range*scale, never below MinVisionDistance.</summary>
        public static float DistanceDelta(float currentRange, float scale, Tuning t)
        {
            float target = Math.Max(t.MinVisionDistance, currentRange * scale);
            return target < currentRange ? target - currentRange : 0f;
        }

        static float Core(in Sight s, Tuning t, bool speed)
        {
            float b0 = s.Brightness < 0f ? s.Ambient : s.Brightness;
            float b = b0;
            if ((s.Lights & Lights.White) != 0) b = Math.Max(b, t.WhiteLightExposure);
            if ((s.Lights & Lights.VisibleLaser) != 0) b = Math.Max(b, t.VisibleLaserExposure);
            // ponytail: IR only matters to NVG; thermal (LWIR) doesn't show 850nm IR devices.
            if (s.Nvg && (s.Lights & Lights.IrLight) != 0) b = Math.Max(b, t.IrLightExposure);
            if (s.Nvg && (s.Lights & Lights.IrLaser) != 0) b = Math.Max(b, t.IrLaserExposure);
            // SAIN already speeds spotting for lights/lasers whenever its time modifier is > 1 (dusk/night): keep only part of ours.
            if (speed && s.SainTimeMod > 1.01f && b > b0) b = b0 + (b - b0) * t.SainLightDedupe;
            // Muzzle flash is a light source: blinding at night, nothing in daylight (b is already high), small when suppressed.
            if (s.SinceShot < t.RevealSeconds) b = Math.Max(b, s.Suppressed ? t.SuppressedFlashExposure : t.MuzzleFlashExposure);

            // Relative: SAIN already handles "it's night", we only add deviation from the expected light level.
            float shadow, deep = 0f;
            if (t.RelativeToAmbient)
            {
                shadow = s.Ambient - b;
                // ...except a pitch-black interior at night, where "expected" is already ~0 and relative mode gives nothing.
                if (t.DeepShadowThreshold > 0f && b < t.DeepShadowThreshold && (s.IsInside || s.IsDarkZone || b < 0.02f))
                    deep = Clamp((t.DeepShadowThreshold - b) / t.DeepShadowThreshold, 0f, 1f) * t.DeepShadowBonus * (1f - s.Ambient);
            }
            else shadow = 1f - 2f * b;

            // A dark figure against a bright doorway/sky is easy to see: silhouetting eats the darkness share.
            float dark = (Math.Max(shadow, 0f) * ShadowShare(s, t, speed) + deep) * (1f - Clamp(s.Silhouette, 0f, 1f) * t.SilhouetteStrength);
            float grass = s.Winter && s.Camo.Winter < 0.5f ? 0f : s.Grass * (t.GrassCloseFade > 0f ? Clamp(s.Distance / t.GrassCloseFade, 0f, 1f) : 1f);
            float camo = CamoDelta(s, b, t) * CamoFade(s.Distance, t);
            float cover = Clamp(s.Enclosure, 0f, 1f) * (s.Prone ? 1f : 1f - 0.5f * Clamp(s.PoseLevel, 0f, 1f)) * t.CoverStrength;
            // Motion contrast: moving costs most concealment, holding still keeps all of it.
            float keep = 1f - t.StillnessWeight * (1f - t.MovingConcealmentKeep) * Clamp(s.Moving, 0f, 1f);

            // Cap before the engaged gate: stacking every pillar can't buy immunity from a bot that is already on you.
            float conceal = Math.Min(Math.Max(dark, 0f) + s.Foliage * t.FoliageStealth + grass + Math.Max(camo, 0f) + cover, 1f) * keep;
            if (s.Engaged) conceal *= t.EngagedConcealmentKeep;
            float d = Clamp(conceal + Math.Min(shadow, 0f) + Math.Min(camo, 0f), -1f, 1f);

            float m = d >= 0f ? 1f + d * (t.MaxSlowdown - 1f) : 1f + d * (1f - t.MaxSpeedup);
            m = 1f + (m - 1f) * t.Strength * s.TypeScale;

            if (m > 1f)
            {
                // ponytail: goggles also cancel the foliage share of the slowdown; split it out if thermal-vs-bush matters.
                if (s.Thermal) m = 1f + (m - 1f) * (1f - t.ThermalNeutralize);
                else if (s.Nvg) m = 1f + (m - 1f) * (1f - t.NvgNeutralize);
                if (t.CloseRange > 0f && s.Distance < t.CloseRange) m = 1f + (m - 1f) * (s.Distance / t.CloseRange);
            }
            return Clamp(m, 0.1f, 10f);
        }

        /// <summary>Share of the pure-shadow concealment ShadowSight applies, given COMET. Distance is never COMET's, so always full.</summary>
        static float ShadowShare(in Sight s, Tuning t, bool speed)
        {
            if (!speed || !s.CometActive) return 1f;
            switch (t.CometMode)
            {
                case CometMode.AutoScale: return t.CometAutoScale;
                case CometMode.DeferShadowToComet: return 0f;
                default: return 1f;
            }
        }

        /// <summary>Signed camo bonus (+ blends in, - stands out) for the current surroundings, before distance fade.</summary>
        public static float CamoDelta(in Sight s, float brightness, Tuning t)
        {
            var c = s.Camo;
            float d;
            if (brightness < 0.25f) d = 0.20f * (c.Darkness - c.Winter - c.HighVis);                                    // dark space
            else if (!s.IsInside && s.Winter) d = 0.25f * c.Winter - 0.15f * c.Darkness - 0.15f * c.HighVis;          // open snow
            else if (!s.IsInside && (s.Foliage > 0.1f || s.OnTerrain)) d = 0.25f * c.Woodland - 0.05f * c.Darkness - 0.15f * c.HighVis; // woods/grass
            else d = 0.15f * (c.Urban + 0.5f * c.Darkness) - 0.15f * c.HighVis;                                        // urban / lit indoors
            if (s.NoBackpack) d += 0.03f; // smaller, less boxy outline
            return Clamp(d, -0.25f, 0.25f) * t.CamoStrength;
        }

        /// <summary>Camo fools eyes at range, not at 5 metres.</summary>
        public static float CamoFade(float distance, Tuning t)
            => t.CamoFullDistance <= t.CamoNearFade ? 1f : Clamp((distance - t.CamoNearFade) / (t.CamoFullDistance - t.CamoNearFade), 0f, 1f);

        /// <summary>Stillness the player is heading to at this horizontal speed (m/s).</summary>
        public static float StillnessTarget(float speed)
        {
            if (speed <= 0.15f) return 1f;
            if (speed <= 1.5f) return 1f - 0.55f * (speed - 0.15f) / 1.35f;
            if (speed < 3.5f) return 0.45f * (1f - (speed - 1.5f) / 2f);
            return 0f;
        }

        /// <summary>Stillness drops fast when you move (~0.2 s) and settles slowly when you stop (~0.8 s).</summary>
        public static float StepStillness(float current, float target, float dt)
            => target < current ? Math.Max(target, current - dt * 5f) : Math.Min(target, current + dt * 1.25f);

        /// <summary>Bush cover from overlapping foliage colliders: sum of per-collider closeness (1 = at its centre).</summary>
        public static float BushCover(float sumCloseness) => Clamp(sumCloseness * 0.4f, 0f, 1f);

        /// <summary>Grass concealment: real grass colliders when prone/low, else a modest bonus for lying on outdoor terrain.</summary>
        public static float GrassCover(int grassHits, bool prone, bool lowCrouch, bool proneOnTerrain, Tuning t)
        {
            if (grassHits > 0) return prone ? t.GrassStealth : lowCrouch ? t.GrassStealth * 0.45f : 0f;
            return prone && proneOnTerrain ? t.ProneTerrainGrassStealth : 0f;
        }

        /// <summary>
        /// Backlit silhouette 0..1. hitBacking: something solid within 6 m behind the target (bgLight = its light);
        /// otherwise open background (bgLight = sky/outside light). groundBeyond: the sightline points down into the ground.
        /// </summary>
        public static float Silhouette(bool hitBacking, float bgLight, float playerLight, bool groundBeyond)
        {
            float diff = bgLight - playerLight;
            if (hitBacking) return diff <= 0.4f ? 0f : 0.35f + 0.15f * Clamp((diff - 0.4f) / 0.3f, 0f, 1f);
            if (groundBeyond) return 0f;
            return diff <= 0.45f ? 0f : 0.4f + 0.4f * Clamp((diff - 0.45f) / 0.4f, 0f, 1f);
        }

        /// <summary>Whether the bot is in a fight with this target: concealment mostly stops counting.</summary>
        public static bool Engaged(bool visible, bool haveSeen, float sinceSeen, float movedSqrSinceSeen, float sinceGetHit, float sinceDoHit, Tuning t)
        {
            if (visible) return true;
            float r = t.RepositionBreakDistance;
            if (haveSeen && sinceSeen < t.CombatMemorySeconds && movedSqrSinceSeen < r * r) return true;
            return sinceGetHit < t.HitMemorySeconds || sinceDoHit < t.HitMemorySeconds;
        }

        /// <summary>Seconds since the target's last shot; LastShotTime 0 means "never shot".</summary>
        public static float SinceShot(float now, float lastShotTime) => lastShotTime <= 0f ? 999f : now - lastShotTime;

        /// <summary>Bot type bucket from its WildSpawnType name.</summary>
        public static BotClass ClassOf(string role, bool isBoss)
        {
            if (isBoss || role.StartsWith("boss", StringComparison.Ordinal) || role == "sectantPriest" || role == "sectactPriestEvent" ||
                role == "sectantPredvestnik") return BotClass.Boss;
            if (role.StartsWith("follower", StringComparison.Ordinal) || role.StartsWith("sectant", StringComparison.Ordinal) ||
                role == "tagillaHelperAgro") return BotClass.Follower;
            if (role == "pmcBot" || role == "exUsec" || role.StartsWith("arenaFighter", StringComparison.Ordinal)) return BotClass.Raider;
            if (role == "pmcBEAR" || role == "pmcUSEC") return BotClass.Pmc;
            // ponytail: unknown modded roles (ORBIT factions etc.) fall back by name; add an explicit table if one misreads.
            if (role.IndexOf("pmc", StringComparison.OrdinalIgnoreCase) >= 0 && !role.StartsWith("infected", StringComparison.Ordinal)) return BotClass.Pmc;
            return BotClass.Scav;
        }

        /// <summary>Expected light level from sun zenith angle (deg): full day above 84°, full night below 102°.</summary>
        public static float Ambient(float sunZenithDeg, bool inside, Tuning t)
        {
            float day = Clamp((102f - sunZenithDeg) / 18f, 0f, 1f);
            float a = t.NightAmbient + (1f - t.NightAmbient) * day;
            return inside ? a * t.IndoorAmbient : a;
        }

        /// <summary>Light-probe mean luminance (linear) to perceptual brightness 0..1.</summary>
        public static float BrightnessFromLuminance(float meanLuminance, Tuning t)
            => Clamp((float)Math.Sqrt(Math.Max(0f, meanLuminance * t.BrightnessGain)), 0f, 1f);

        /// <summary>Direct-sun weight from the sun direction's height (y of the unit vector toward the sun).</summary>
        public static float SunWeight(float sunY, Tuning t) => sunY <= 0.02f ? 0f : Clamp((sunY - 0.02f) / 0.23f, 0f, 1f) * t.SunStrength;

        /// <summary>
        /// Combines the sampler's parts into one brightness 0..1.
        /// probe: light-probe brightness, negative = no probe data (falls back to the expected ambient).
        /// sun/moon/fixtures: direct contributions, already occlusion-weighted.
        /// </summary>
        public static float CombineLight(float probe, float ambient, bool inside, float sun, float moon, float fixtures, bool darkZone, Tuning t)
        {
            float p = (probe < 0f ? ambient : probe) * (inside ? 1f : t.OutdoorProbeWeight);
            float b = p + sun + moon + fixtures;
            // Coarse/brightened probes over-light rooms the level designers marked dark: cap unless a real lamp is on you.
            if (darkZone && fixtures < 0.05f) b = Math.Min(b, t.DarkZoneCap);
            return Clamp(b, 0f, 1f);
        }

        /// <summary>Time multiplier to a 0..1 "how visible am I" for the HUD: 0 = fully hidden, 0.5 = normal, 1 = lit up.</summary>
        public static float Visibility(float multiplier, Tuning t)
        {
            if (multiplier >= 1f)
                return t.MaxSlowdown > 1f ? Clamp(0.5f - 0.5f * (multiplier - 1f) / (t.MaxSlowdown - 1f), 0f, 0.5f) : 0.5f;
            return t.MaxSpeedup < 1f ? Clamp(0.5f + 0.5f * (1f - multiplier) / (1f - t.MaxSpeedup), 0.5f, 1f) : 0.5f;
        }

        /// <summary>Active concealment and exposure factors for the HUD icon strip.</summary>
        public static VisibilityFactors ActiveFactors(in Sight s, Tuning t)
        {
            var f = VisibilityFactors.None;
            float b0 = s.Brightness < 0f ? s.Ambient : s.Brightness;
            float b = b0;

            bool visLight = (s.Lights & (Lights.White | Lights.VisibleLaser)) != 0;
            bool irLight = (s.Lights & (Lights.IrLight | Lights.IrLaser)) != 0;
            if ((s.Lights & Lights.White) != 0) b = Math.Max(b, t.WhiteLightExposure);
            if ((s.Lights & Lights.VisibleLaser) != 0) b = Math.Max(b, t.VisibleLaserExposure);
            if (visLight) f |= VisibilityFactors.TacticalLight;
            else if (irLight) f |= VisibilityFactors.TacticalLight | VisibilityFactors.IrOnly;

            bool shotFlare = (s.SinceShot < t.RevealSeconds && (!s.Suppressed || t.SuppressedFlashExposure > b0 + 0.05f))
                || (s.GameFlare > 1.01f && !(s.Suppressed && t.SuppressorHidesGameFlare));
            if (s.SinceShot < t.RevealSeconds)
                b = Math.Max(b, s.Suppressed ? t.SuppressedFlashExposure : t.MuzzleFlashExposure);
            if (shotFlare) f |= VisibilityFactors.MuzzleFlash;

            float envShadow = t.RelativeToAmbient ? s.Ambient - b0 : 1f - 2f * b0;
            float deep = 0f;
            if (t.RelativeToAmbient && t.DeepShadowThreshold > 0f && b < t.DeepShadowThreshold && (s.IsInside || s.IsDarkZone || b < 0.02f))
                deep = Clamp((t.DeepShadowThreshold - b) / t.DeepShadowThreshold, 0f, 1f) * t.DeepShadowBonus * (1f - s.Ambient);

            float shadow = t.RelativeToAmbient ? s.Ambient - b : 1f - 2f * b;
            float dark = Math.Max(shadow, 0f) + deep;
            if (dark > 0.08f) f |= VisibilityFactors.Shadow;
            else if (envShadow < -0.08f) f |= VisibilityFactors.LitUp;

            float grass = s.Winter && s.Camo.Winter < 0.5f ? 0f : s.Grass;
            if (s.Foliage > 0.1f || grass > 0.05f) f |= VisibilityFactors.Foliage;

            float cover = Clamp(s.Enclosure, 0f, 1f) * (s.Prone ? 1f : 1f - 0.5f * Clamp(s.PoseLevel, 0f, 1f)) * t.CoverStrength;
            if (cover > 0.04f) f |= VisibilityFactors.Cover;

            float camo = CamoDelta(s, b, t);
            if (camo > 0.04f) f |= VisibilityFactors.CamoMatch;
            else if (camo < -0.04f) f |= VisibilityFactors.CamoMismatch;

            bool hasConcealment = dark > 0.08f || s.Foliage > 0.1f || grass > 0.05f || cover > 0.04f || camo > 0.04f;
            if (hasConcealment && t.StillnessWeight > 0f && s.Moving > 0.25f) f |= VisibilityFactors.Moving;

            return f;
        }

        public static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
    }

    /// <summary>
    /// Holds EFT's FoliageIntersectionPercent across its once-a-second reset (FoliageIntersectionSystem.LateUpdate clears it),
    /// then fades it out. Pure: the caller decides "moved away from the bush".
    /// </summary>
    public struct FoliageSmoother
    {
        public float Held, LastHit;

        public float Update(float raw, float now, bool movedAway, Tuning t)
        {
            if (raw > 0.01f)
            {
                Held = raw;
                LastHit = now;
                return raw;
            }
            if (movedAway) Held = 0f;
            float since = now - LastHit;
            if (since <= t.FoliageHoldSeconds) return Held;
            return t.FoliageDecaySeconds <= 0f ? 0f : Held * VisionMath.Clamp(1f - (since - t.FoliageHoldSeconds) / t.FoliageDecaySeconds, 0f, 1f);
        }
    }

    /// <summary>Classifies gear into camo axes from material tint or item name. Pure; runs only on equipment change.</summary>
    public static class CamoClassifier
    {
        static readonly string[] Woodland = { "camo", "multicam", "woodland", "olive", "od", "ranger", "green", "flora", "emr", "atacs", "moss", "ghillie", "boonie", "chimera", "jack_pyke", "pyke" };
        static readonly string[] Dark = { "black", "shadow", "night", "dark", "stealth", "balaclava", "ghost", "blk" };
        static readonly string[] Urban = { "grey", "gray", "wolf", "coyote", "tan", "fde", "sand", "urban", "arid", "khaki" };
        static readonly string[] Winter = { "white", "snow", "winter", "arctic", "alp" };
        static readonly string[] HighVis = { "pilgrim", "untar", "blueberry", "yellow", "orange", "red", "santa", "idea" };

        /// <summary>From a material tint. False when the tint is neutral white (texture-driven albedo: use the name instead).</summary>
        public static bool FromColor(float r, float g, float b, out CamoProfile p)
        {
            p = default;
            RgbToHsv(r, g, b, out float h, out float s, out float v);
            // White or light-grey tints are multipliers on a texture we can't read on the CPU: not a colour.
            if (s < 0.06f && v > 0.6f) return false;
            if (v < 0.25f) p.Darkness = 1f;
            else if (v > 0.72f && s < 0.18f) p.Winter = 1f;
            else if (s > 0.65f && v > 0.45f) p.HighVis = 1f;
            else if (h >= 55f && h <= 165f && s >= 0.12f && s <= 0.65f && v < 0.55f) p.Woodland = 1f;
            else if (s < 0.18f && v >= 0.25f && v <= 0.65f) p.Urban = 1f;
            else if (h >= 20f && h < 55f && s >= 0.15f && s <= 0.6f && v <= 0.75f) { p.Urban = 0.7f; p.Woodland = 0.3f; } // tan/coyote
            return true;
        }

        /// <summary>From an item's template name(s). Short keywords match whole words only ("od" is not "body").</summary>
        public static CamoProfile FromName(string name)
        {
            var p = default(CamoProfile);
            if (string.IsNullOrEmpty(name)) return p;
            var lower = name.ToLowerInvariant();
            var words = lower.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            if (Any(lower, words, Woodland)) p.Woodland = 1f;
            if (Any(lower, words, Dark)) p.Darkness = 1f;
            if (Any(lower, words, Urban)) p.Urban = 1f;
            if (Any(lower, words, Winter)) p.Winter = 1f;
            if (Any(lower, words, HighVis)) p.HighVis = 1f;
            return p;
        }

        static readonly char[] Separators = { ' ', '_', '-', '(', ')', '.', ',', '/', '"', '\'', '[', ']' };

        static bool Any(string lower, string[] words, string[] keys)
        {
            foreach (var k in keys)
                if (k.Length > 3 ? lower.Contains(k) : Array.IndexOf(words, k) >= 0) return true;
            return false;
        }

        public static void RgbToHsv(float r, float g, float b, out float h, out float s, out float v)
        {
            float max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min;
            v = max;
            s = max <= 0f ? 0f : delta / max;
            if (delta <= 0f) { h = 0f; return; }
            if (max == r) h = 60f * (((g - b) / delta) % 6f);
            else if (max == g) h = 60f * ((b - r) / delta + 2f);
            else h = 60f * ((r - g) / delta + 4f);
            if (h < 0f) h += 360f;
        }
    }
}
