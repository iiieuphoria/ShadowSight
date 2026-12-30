using System;
using System.Collections.Generic;
using EFT;
using UnityEngine;

namespace ShadowSight
{
    /// <summary>
    /// Inconspicuous cover (per human, time-sliced) and backlit silhouettes (per bot-target sightline, cached 0.5 s).
    /// Enclosure: 8 short rays round-robin, 2 per 0.1 s tick while moving (full refresh every 0.4 s), none when still.
    /// Silhouette: 1 ray, only for shadowed targets at 10-100 m, at most 2 Hz per pair.
    /// </summary>
    internal static class CoverProfileProbe
    {
        const float RayLength = 2.2f, UpLength = 1.2f, Tick = 0.1f, BackingLength = 6f;

        // 6 horizontal at 60° + straight up + up-diagonal (low ceilings, stairwells, overhangs; normal 3 m ceilings miss).
        static readonly Vector3[] Dirs =
        {
            new Vector3(1f, 0f, 0f), new Vector3(0.5f, 0f, 0.866f), new Vector3(-0.5f, 0f, 0.866f),
            new Vector3(-1f, 0f, 0f), new Vector3(-0.5f, 0f, -0.866f), new Vector3(0.5f, 0f, -0.866f),
            Vector3.up, new Vector3(0f, 0.8f, 0.6f),
        };

        internal static void Update(Exposure e, Player p, float now)
        {
            if (now < e.NextCoverTick) return;
            e.NextCoverTick = now + Tick;

            Vector3 pos = p.Position;
            if (e.CoverIdle)
            {
                if ((pos - e.CoverCyclePos).sqrMagnitude < 0.1225f) return; // still: zero rays
                e.CoverIdle = false;
            }

            for (int k = 0; k < 2; k++)
            {
                int i = e.CoverRay;
                float len = Dirs[i].y > 0.5f ? UpLength : RayLength;
                e.CoverRays[i] = Physics.Raycast(e.Chest, Dirs[i], out RaycastHit hit, len, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore)
                    ? 0.5f + 0.5f * (1f - hit.distance / len) // closer = stronger
                    : 0f;
                e.CoverRay = (i + 1) % Dirs.Length;
                if (e.CoverRay != 0) continue;

                float sum = 0f;
                for (int r = 0; r < Dirs.Length; r++) sum += e.CoverRays[r];
                e.Enclosure = sum / Dirs.Length;
                e.CoverIdle = (pos - e.CoverCyclePos).sqrMagnitude < 0.1225f;
                e.CoverCyclePos = pos;
                break;
            }
        }

        struct SilhouetteEntry
        {
            public float Next, Value;
        }

        static readonly Dictionary<IntPtr, SilhouetteEntry> Cache = new Dictionary<IntPtr, SilhouetteEntry>(256);

        internal static void Clear() => Cache.Clear();

        /// <summary>Backlit silhouette of the target seen by this bot, 0..1. Cached per (bot, target) for 0.5 s.</summary>
        internal static float Silhouette(EnemyInfo info, BotOwner owner, Exposure e, in Sight s, float now, Tuning t)
        {
            if (t.SilhouetteStrength <= 0f || e.Brightness < 0f || s.Ambient - e.Brightness <= 0.2f || s.Distance < t.CloseRange || s.Distance > 100f)
                return 0f;
            if (Cache.TryGetValue(info.Id(), out var cached) && now < cached.Next) return cached.Value;

            var head = owner.MyHead;
            Vector3 eye = head != null ? head.position : owner.Position + Vector3.up * 1.6f;
            Vector3 away = e.Chest - eye;
            float len = away.magnitude;
            float value = 0f;
            if (len > 0.1f)
            {
                away /= len;
                var sky = SptPort.GameSky.Instance;
                float zenith = Exposures.SunZenith(now);
                if (Physics.Raycast(e.Chest + away * 0.4f, away, out RaycastHit hit, BackingLength, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore))
                {
                    // Backing within 6 m: its light, weighted like the target's own probe (outdoors that's sky fill only).
                    float probe = SceneLightSampler.ProbeBrightness(hit.point, sky, zenith, t);
                    float bg = VisionMath.CombineLight(probe, s.Ambient, e.IsInside || sky == null, 0f, 0f, 0f, false, t);
                    value = VisionMath.Silhouette(true, bg, e.Brightness, false);
                }
                else value = VisionMath.Silhouette(false, VisionMath.Ambient(zenith, false, t), e.Brightness, away.y < -0.15f); // open sky / bright exit
            }

            Cache[info.Id()] = new SilhouetteEntry { Next = now + 0.5f, Value = value };
            return value;
        }
    }
}
