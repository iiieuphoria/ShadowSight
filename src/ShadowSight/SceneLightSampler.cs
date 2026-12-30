using System.Collections.Generic;
using System.Diagnostics;
using EFT;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace ShadowSight
{
    /// <summary>
    /// Measures how lit each human player is without rendering anything: baked light probes + one sun/moon shadow ray +
    /// nearby lamps from a 2D spatial grid. Samples per human (4 Hz, sooner on movement), never per bot, so every bot looking
    /// at a player reads the cached value. Works the same on a Fika host/headless: probes, sky, lamps and colliders all
    /// exist there for every player's position.
    /// </summary>
    internal static class SceneLightSampler
    {
        const float CellSize = 16f, MaxIndexedRange = 48f, RescanSeconds = 20f, Interval = 0.25f, MinInterval = 0.1f;
        const int LightsPerFrame = 64, MaxLinecasts = 6;

        struct LightFixture
        {
            public Light Light;
            public CullingLightObject Culling;
            public Vector3 Position, Forward;
            public float RangeSqr, InvRange, CosHalfSpot;
            public bool IsSpot;
        }

        sealed class Grid
        {
            public readonly List<LightFixture> Fixtures = new List<LightFixture>(512);
            public readonly Dictionary<long, List<int>> Cells = new Dictionary<long, List<int>>(1024);
            readonly Stack<List<int>> _pool = new Stack<List<int>>();

            public void Clear()
            {
                Fixtures.Clear();
                foreach (var list in Cells.Values)
                {
                    list.Clear();
                    _pool.Push(list);
                }
                Cells.Clear();
            }

            public void Add(in LightFixture f, float range)
            {
                int index = Fixtures.Count;
                Fixtures.Add(f);
                float r = Mathf.Min(range, MaxIndexedRange);
                int x0 = Cell(f.Position.x - r), x1 = Cell(f.Position.x + r), z0 = Cell(f.Position.z - r), z1 = Cell(f.Position.z + r);
                for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    long key = Key(x, z);
                    if (!Cells.TryGetValue(key, out var list)) Cells[key] = list = _pool.Count > 0 ? _pool.Pop() : new List<int>(8);
                    list.Add(index);
                }
            }
        }

        static Grid _live = new Grid(), _building = new Grid();
        static Il2CppArrayBase<Light> _scan;
        static int _scanIndex;
        static float _nextScan;

        static readonly Il2CppStructArray<Vector3> Dirs = new Vector3[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
        static readonly Il2CppStructArray<Color> Colors = new Il2CppStructArray<Color>(6); // the engine writes into it, a C# array would be a copy

        /// <summary>Exponential average of the sampler's own cost per frame (ms), for the overlay.</summary>
        internal static float AvgMs;
        internal static int FixtureCount => _live.Fixtures.Count;

        static int Cell(float v) => Mathf.FloorToInt(v / CellSize);
        static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        internal static void Reset()
        {
            _live.Clear();
            _building.Clear();
            _scan = null;
            _scanIndex = 0;
            _nextScan = 0f;
            AvgMs = 0f;
        }

        internal static void Tick(GameWorld world, float now, Tuning t)
        {
            long start = Stopwatch.GetTimestamp();

            ScanStep(now);
            var players = world.AllAlivePlayersList;
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    var p = players[i];
                    var ai = p != null ? p.AIData : null;
                    if (ai == null || ai.IsAI) continue;
                    var e = Exposures.Get(p.ProfileId);
                    Exposures.Track(e, p, ai, now, t);
                    FoliageProbe.Update(e, p, ai, now, t);
                    CamoEvaluator.Update(e, p, now);
                    CoverProfileProbe.Update(e, p, now);
                    float since = now - e.LastSampleTime;
                    if (since < MinInterval) continue;
                    if (since < Interval && (p.Position - e.SamplePos).sqrMagnitude <= 0.5625f) continue;
                    Sample(p, ai, e, now, t);
                }
            }

            float ms = (float)((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
            AvgMs += (ms - AvgMs) * 0.05f;
        }

        /// <summary>Incremental lamp scan: one FindObjectsByType every 20 s, indexed 64 lights per frame, then swapped in.</summary>
        static void ScanStep(float now)
        {
            if (_scan == null)
            {
                if (now < _nextScan) return;
                _scan = Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
                _scanIndex = 0;
                _building.Clear();
            }

            int end = Mathf.Min(_scanIndex + LightsPerFrame, _scan.Length);
            for (; _scanIndex < end; _scanIndex++)
            {
                var l = _scan[_scanIndex];
                if (l == null || (l.type != LightType.Point && l.type != LightType.Spot) || l.range <= 0.5f) continue;
                // Weapon/helmet/flare lights ride on players; camera lights are effects. Neither is a fixture.
                if (l.GetComponentInParent<Player>() != null || l.GetComponentInParent<Camera>() != null) continue;
                var tr = l.transform;
                _building.Add(new LightFixture
                {
                    Light = l,
                    Culling = l.GetComponent<CullingLightObject>(),
                    Position = tr.position,
                    Forward = tr.forward,
                    RangeSqr = l.range * l.range,
                    InvRange = 1f / l.range,
                    IsSpot = l.type == LightType.Spot,
                    CosHalfSpot = Mathf.Cos(l.spotAngle * 0.5f * Mathf.Deg2Rad),
                }, l.range);
            }

            if (_scanIndex < _scan.Length) return;
            var swap = _live;
            _live = _building;
            _building = swap;
            _building.Clear();
            _scan = null;
            _nextScan = now + RescanSeconds;
        }

        static void Sample(Player p, IAIData ai, Exposure e, float now, Tuning t)
        {
            Vector3 pos = p.Position;
            e.LastSampleTime = now;
            e.SamplePos = pos;

            var bones = p.PlayerBones;
            Vector3 chest = e.Chest;
            Vector3 head = bones != null && bones.Head != null ? bones.Head.position : pos + Vector3.up * 1.4f;

            bool inside = ai.IsInside;
            var place = ai.PlaceInfo;
            bool darkZone = place != null && place.IsDark;
            var sky = SptPort.GameSky.Instance;
            float zenith = Exposures.SunZenith(now);

            // 1. Baked GI.
            float probe = ProbeBrightness(chest, sky, zenith, t);

            // 2. Direct sun / moon: one shadow ray (head, then chest). Foliage canopies count as shade.
            float sun = 0f, moon = 0f;
            if (sky != null)
            {
                Vector3 sd = sky.SunDirection;
                float w = VisionMath.SunWeight(sd.y, t);
                if (w > 0f) sun = w * (Unoccluded(head, sd) || Unoccluded(chest, sd) ? 1f : (inside ? 0f : t.ShadeFraction));
                else if (sky.IsNight)
                {
                    Vector3 md = sky.MoonDirection;
                    if (md.y > 0.05f && Unoccluded(head, md)) moon = t.MoonStrength;
                }
            }

            // 3. Lamps from the grid cell (fixtures are indexed into every cell their range touches).
            float fixtures = 0f;
            int casts = 0;
            if (_live.Cells.TryGetValue(Key(Cell(chest.x), Cell(chest.z)), out var cell))
            {
                var all = _live.Fixtures;
                for (int i = 0; i < cell.Count && casts < MaxLinecasts && fixtures < 1f; i++)
                {
                    var f = all[cell[i]];
                    Vector3 toPlayer = chest - f.Position;
                    float distSqr = toPlayer.sqrMagnitude;
                    if (distSqr > f.RangeSqr || f.Light == null) continue;

                    // CullingLightObject: power switches/shot-out lamps flip IsLightEnabled; its live intensity follows the
                    // *local camera's* distance (wrong for a host judging a remote player), so use the unculled maximum.
                    float intensity;
                    if (f.Culling != null) intensity = f.Culling.IsLightEnabled ? f.Culling.getMaxIntensityFinal() * f.Culling.IntensityMultiplier : 0f;
                    else intensity = f.Light.isActiveAndEnabled ? f.Light.intensity : 0f;
                    if (intensity <= 0f) continue;

                    float dist = Mathf.Sqrt(distSqr);
                    if (f.IsSpot && dist > 0.01f && Vector3.Dot(f.Forward, toPlayer / dist) < f.CosHalfSpot) continue;
                    float falloff = 1f - dist * f.InvRange;
                    float contrib = intensity * Luminance(f.Light.color) * falloff * falloff * t.FixtureGain;
                    if (contrib < 0.015f) continue;

                    casts++;
                    // Stop short of the lamp: its own mesh collider would read as an occluder.
                    Vector3 end = dist > 0.35f ? f.Position + toPlayer * (0.3f / dist) : f.Position;
                    if (Physics.Linecast(chest, end, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore)) continue;
                    fixtures += contrib;
                }
            }

            float ambient = VisionMath.Ambient(zenith, inside, t);
            // EFT 1.0 maps often have no baked Unity lightProbes (probe == -1). Indoors with no direct sun and no
            // lamps, falling back to full indoor ambient would erase all darkness concealment; treat unlit shaded
            // rooms as dim bounce fill instead.
            float effectiveProbe = probe < 0f && inside && sky != null && sun <= 0f && fixtures < 0.05f
                ? ambient * t.OutdoorProbeWeight
                : probe;
            // No sky object = no sun term: let the probe (or the expected ambient) stand for everything instead of reading as shade.
            e.Brightness = VisionMath.CombineLight(effectiveProbe, ambient, inside || sky == null, sun, moon, Mathf.Min(fixtures, 1f), darkZone, t);
            e.Probe = probe;
            e.Sun = sun;
            e.Moon = moon;
            e.Fixtures = fixtures;
            e.IsInside = inside;
            e.IsDarkZone = darkZone;
        }

        /// <summary>
        /// Light-probe brightness at a point, -1 without probe data. Probes are baked once, so they are scaled by time of day
        /// (ponytail: assumes day-baked probes; if night interiors read wrong, give maps a per-map probe scale).
        /// </summary>
        internal static float ProbeBrightness(Vector3 at, SptPort.GameSky sky, float zenith, Tuning t)
        {
            var probes = LightmapSettings.lightProbes;
            if (probes == null || probes.count <= 0) return -1f;
            LightProbes.GetInterpolatedProbe(at, null, out SphericalHarmonicsL2 sh);
            sh.Evaluate(Dirs, Colors);
            float sum = 0f;
            for (int i = 0; i < Colors.Length; i++) sum += Luminance(Colors[i]);
            float tod = sky != null ? VisionMath.Ambient(zenith, false, t) : 1f;
            return VisionMath.BrightnessFromLuminance(sum / Colors.Length * tod, t);
        }

        static bool Unoccluded(Vector3 from, Vector3 dir) =>
            !Physics.Raycast(from + dir * 0.3f, dir, 250f, LayersMaskController.HighPolyWithTerrainNoGrassMask | LayersMaskController.Foliage, QueryTriggerInteraction.Collide);

        static float Luminance(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
    }
}
