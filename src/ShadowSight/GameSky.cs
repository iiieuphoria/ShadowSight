using System;
using System.Reflection;
using HarmonyLib;
using RenderStackStructure.PbrSkyStructure;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SptPort
{
    /// <summary>
    /// The sky of 5.0 (PbrSky, a feature of the game's renderer) under the names that mods for 4.1 know from TOD_Sky.
    /// Call Enable() once; Instance is null while no sky runs (menu, hideout, indoor maps).
    /// </summary>
    internal sealed class GameSky
    {
        private static GameSky _instance;
        private static int _seenFrame = -1000;
        private readonly PbrSky _sky;

        /// <summary>Called right after the game has set the sun's light and the sky's colours for this frame.</summary>
        public static event Action<GameSky> Updated;

        public static GameSky Instance => _instance != null && Time.frameCount - _seenFrame < 5 ? _instance : null;

        private GameSky(PbrSky sky) => _sky = sky;

        public static void Enable() => new SkyPatch().Enable();

        public PbrSkyProfile Profile => _sky.Profile;
        public Vector3 SunDirection => _sky.SunDirection;
        public Vector3 MoonDirection => _sky.MoonDirection;
        /// <summary>Degrees between straight up and the sun: 0 above you, 90 at the horizon.</summary>
        public float SunZenith => Vector3.Angle(Vector3.up, _sky.SunDirection);
        // The 5.0 sky isn't turned with its object: both are world directions
        public Vector3 LocalSunDirection => _sky.SunDirection;
        public Vector3 LocalMoonDirection => _sky.MoonDirection;
        public Color SunLightColor => _sky._colorValues.SunLightColor;
        public Color MoonLightColor => _sky._colorValues.MoonLightColor;
        public Color SunSkyColor => _sky._colorValues.SunSkyColor;
        public Color MoonSkyColor => _sky._colorValues.MoonSkyColor;
        public Color SunMeshColor => _sky._colorValues.SunMeshColor;
        public Color MoonMeshColor => _sky._colorValues.MoonMeshColor;
        public float SunVisibility => _sky.SunVisibility;
        public float ClearSky => _sky.ClearSky;
        public float LevelRotation => _sky.LevelRotation;
        public bool IsNight => _sky._lightSourcesValues.IsNight;
        public Light Sun => _sky.Sun;

        private sealed class SkyPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(PbrSky), nameof(PbrSky.LateUpdate));

            [PatchPostfix]
            private static void Postfix(PbrSky __instance)
            {
                if (_instance == null || _instance._sky.Pointer != __instance.Pointer) _instance = new GameSky(__instance);
                _seenFrame = Time.frameCount;
                Updated?.Invoke(_instance);
            }
        }
    }
}
