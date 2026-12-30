using System;
using System.Collections.Generic;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace ShadowSight
{
    /// <summary>What we know about how visible one human player is. Main thread only.</summary>
    public sealed class Exposure
    {
        public float Brightness = -1f; // 0..1, -1 = no measurement yet
        public float Foliage;          // smoothed foliage 0..1 (bridges EFT's 1 s reset)
        public Lights Lights;
        public bool Suppressed;        // current weapon
        public bool LastShotSuppressed; // latched when the last shot happened
        public bool IsInside, IsDarkZone;

        // Sampler parts, for the debug overlay.
        public float Probe = -1f, Sun, Moon, Fixtures;

        // M2 concealment pillars (all sampled per human, never per bot).
        public float Stillness = 1f, Grass, BushCover, Enclosure, Silhouette;
        public float PoseLevel = 1f;
        public bool Prone, OnTerrain, NoBackpack;
        public CamoProfile Camo;
        public string CamoLabel = "None";

        internal Vector3 Chest;
        internal Vector3 SpeedPos;
        internal float SpeedTime = -1f;
        internal Vector3 FoliageProbePos;
        internal bool FoliageProbed, FoliageProbeLow;
        internal float NextFoliageProbe, NextCamoCheck;
        internal int CamoHash;
        internal readonly float[] CoverRays = new float[8];
        internal int CoverRay;
        internal float NextCoverTick;
        internal Vector3 CoverCyclePos;
        internal bool CoverIdle;

        internal float RemoteFoliage, RemoteFoliageTime = -100f; // reported by a Fika client
        internal FoliageSmoother FoliageSmooth;
        internal Vector3 FoliagePos;
        internal float LastShotSeen;
        internal float NextLightCheck, NextBeamRefresh, LastSampleTime = -100f;
        internal Vector3 SamplePos;
        internal Transform BeamWeaponRoot;
        internal GameObject BeamHelmet;
        internal readonly List<Beam> Beams = new List<Beam>(8);

        internal struct Beam
        {
            public GameObject Go;
            public Lights Kind;
        }
    }

    /// <summary>Per-player exposure registry, keyed by profile id. Main thread only.</summary>
    public static class Exposures
    {
        static readonly Dictionary<string, Exposure> ByProfile = new Dictionary<string, Exposure>();

        /// <summary>Profile id of this machine's own player, or null.</summary>
        public static string LocalProfileId { get; internal set; }

        public static Exposure Get(string profileId)
        {
            if (!ByProfile.TryGetValue(profileId, out var e)) ByProfile[profileId] = e = new Exposure();
            return e;
        }

        /// <summary>Host side: a Fika client reported its own foliage (its AIData foliage isn't simulated here).</summary>
        public static void SetRemoteFoliage(string profileId, float foliage)
        {
            var e = Get(profileId);
            e.RemoteFoliage = foliage;
            e.RemoteFoliageTime = Time.time;
        }

        internal static void Clear()
        {
            ByProfile.Clear();
            LocalProfileId = null;
        }

        /// <summary>Per-frame, per-human bookkeeping that must not miss events: foliage hold, shot latch, lights (2 Hz).</summary>
        internal static void Track(Exposure e, Player player, IAIData ai, float now, Tuning t)
        {
            Vector3 pos = player.Position;
            var bones = player.PlayerBones;
            e.Chest = bones != null && bones.Ribcage != null ? bones.Ribcage.position : pos + Vector3.up * 1.2f;
            e.Prone = player.IsInPronePose;
            e.PoseLevel = player.PoseLevel;

            // Stillness from horizontal position delta: identical for the local player and Fika observed players.
            if (e.SpeedTime < 0f)
            {
                e.SpeedTime = now;
                e.SpeedPos = pos;
            }
            else if (now - e.SpeedTime >= 0.2f)
            {
                float dt = now - e.SpeedTime;
                Vector3 delta = pos - e.SpeedPos;
                delta.y = 0f;
                e.Stillness = VisionMath.StepStillness(e.Stillness, VisionMath.StillnessTarget(delta.magnitude / dt), dt);
                e.SpeedTime = now;
                e.SpeedPos = pos;
            }

            float raw = ai.FoliageIntersectionPercent;
            if (now - e.RemoteFoliageTime < 10f && e.RemoteFoliage > raw) raw = e.RemoteFoliage;
            if (raw > 0.01f) e.FoliagePos = pos;
            e.Foliage = e.FoliageSmooth.Update(raw, now, (pos - e.FoliagePos).sqrMagnitude > 2.25f, t);

            float shot = ai.LastShotTime;
            if (shot != e.LastShotSeen)
            {
                // Latch at the moment of the shot: swapping weapons later can't retroactively suppress a loud one.
                e.LastShotSeen = shot;
                e.LastShotSuppressed = IsSilenced(player);
            }

            if (now < e.NextLightCheck) return;
            e.NextLightCheck = now + 0.5f;
            e.Suppressed = IsSilenced(player);
            e.Lights = ReadLights(e, player, now);
        }

        static bool IsSilenced(Player player) => player.HandsController?.TryCast<Player.FirearmController>() is { } fc && fc.IsSilenced;

        /// <summary>
        /// The game's post-shot sight boost on this player (1 = none). Read-only: FlarePower's getter expires flares,
        /// so on a Fika client (where no bots run locally to read FlarePower) GetFlare stays true forever after the
        /// first shot unless bounded by FLARE_TIME.
        /// </summary>
        internal static float GameFlare(IAIData ai, float sinceShot)
            => ai.GetFlare && sinceShot < BotInternalSettingsController.Core.FLARE_TIME
                ? BotInternalSettingsController.Core.FLARE_POWER
                : 1f;

        /// <summary>Fills the target-side fields of a sight from cached state. Zero allocations.</summary>
        internal static void FillTarget(ref Sight s, Exposure e, IAIData ai, float now, Tuning t)
        {
            s.Ambient = VisionMath.Ambient(SunZenith(now), ai.IsInside, t);
            s.Brightness = e.Brightness;
            s.Foliage = e.Foliage;
            s.SinceShot = VisionMath.SinceShot(now, ai.LastShotTime);
            s.Suppressed = e.LastShotSuppressed;
            s.GameFlare = GameFlare(ai, s.SinceShot);
            s.Lights = e.Lights;
            s.IsInside = ai.IsInside;
            s.IsDarkZone = e.IsDarkZone;
            s.CometActive = ModCompat.CometLightActive;
            s.SainTimeMod = ModCompat.SainTimeMod;

            s.Foliage = Math.Max(e.Foliage, e.BushCover);
            s.Moving = 1f - e.Stillness;
            s.Grass = e.Grass;
            s.Enclosure = e.Enclosure;
            s.Prone = e.Prone;
            s.PoseLevel = e.PoseLevel;
            s.Camo = e.Camo;
            s.NoBackpack = e.NoBackpack;
            s.OnTerrain = e.OnTerrain;
            s.Winter = ModCompat.WinterActive;
        }

        static float _sunZenith = 60f, _nextSunCheck;

        internal static float SunZenith(float now)
        {
            if (now < _nextSunCheck) return _sunZenith;
            _nextSunCheck = now + 1f;
            var sky = SptPort.GameSky.Instance; // TOD_Sky.Instance is null on 5.0
            // ponytail: no sky (some interiors) = treat as dusk; per-map override if a map reads wrong.
            _sunZenith = sky != null ? sky.SunZenith : 93f;
            return _sunZenith;
        }

        /// <summary>
        /// Active weapon and helmet device modes, read the way SAIN does (active beam, child names), but the names are
        /// classified once per weapon/helmet model so the 2 Hz read allocates nothing.
        /// Works on the Fika host for remote players because Fika replays SetLightsState there.
        /// </summary>
        static Lights ReadLights(Exposure e, Player player, float now)
        {
            var hands = player.HandsController;
            var root = hands != null ? hands.WeaponRoot : null;
            GameObject helmet = null;
            var body = player.PlayerBody;
            if (body != null && body.SlotViews != null && body.SlotViews.TryGetByKey(EquipmentSlot.Headwear, out var view) && view != null)
                helmet = view.Model;

            // ponytail: attachments swapped mid-raid on the same weapon show up within 5 s; hook mod changes if that's too slow.
            if (root != e.BeamWeaponRoot || helmet != e.BeamHelmet || now >= e.NextBeamRefresh)
            {
                e.BeamWeaponRoot = root;
                e.BeamHelmet = helmet;
                e.NextBeamRefresh = now + 5f;
                e.Beams.Clear();
                if (root != null) AddBeams(e, root.gameObject);
                if (helmet != null) AddBeams(e, helmet);
            }

            var result = Lights.None;
            var beams = e.Beams;
            for (int i = 0; i < beams.Count; i++)
            {
                var b = beams[i];
                if (b.Go != null && b.Go.activeInHierarchy) result |= b.Kind;
            }
            return result;
        }

        static void AddBeams(Exposure e, GameObject root)
        {
            foreach (var device in root.GetComponentsInChildren<TacticalComboVisualController>(false))
            {
                var beams = device._ligthbeamsTransforms;
                if (beams == null) continue;
                foreach (var beam in beams)
                {
                    if (beam == null) continue;
                    var kind = Lights.None;
                    for (int i = 0; i < beam.childCount; i++)
                    {
                        var name = beam.GetChild(i).name;
                        if (name.StartsWith("light_", StringComparison.OrdinalIgnoreCase)) kind |= Lights.White;
                        else if (name.StartsWith("vis_", StringComparison.OrdinalIgnoreCase)) kind |= Lights.VisibleLaser;
                        else if (name.StartsWith("il_", StringComparison.OrdinalIgnoreCase)) kind |= Lights.IrLight;
                        else if (name.StartsWith("ir_", StringComparison.OrdinalIgnoreCase)) kind |= Lights.IrLaser;
                    }
                    if (kind != Lights.None) e.Beams.Add(new Exposure.Beam { Go = beam.gameObject, Kind = kind });
                }
            }
        }
    }
}
