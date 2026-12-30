using System;
using System.Reflection;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace ShadowSight
{
    /// <summary>
    /// Read-only soft reflection into SAIN and COMET state. Never patches either mod. Polled slowly from Plugin.Update
    /// (boxing reads at 1 Hz / 0.2 Hz), and the hot vision patches only read the cached fields below.
    /// </summary>
    internal static class ModCompat
    {
        internal const string SainGuid = "me.sol.sain", CometGuid = "com.chazut.comet";

        internal static bool SainPresent, CometPresent;
        /// <summary>COMET's raid config has light-based detection on (it already slows spotting in shadow).</summary>
        internal static bool CometLightActive;
        /// <summary>SAIN's TimeGainSightModifier (&gt;1 at dusk/night, when SAIN boosts lights itself). 1 = none.</summary>
        internal static float SainTimeMod = 1f;
        /// <summary>Winter map (snow), read once per raid from SAIN's GameWorldComponent. False without SAIN.</summary>
        internal static bool WinterActive;

        static FieldInfo _cometInstance, _cometConfig;
        static PropertyInfo _cometEnabled, _cometLight;
        static PropertyInfo _sainManager, _sainTimeVision, _sainTimeGain;
        static PropertyInfo _sainWorld, _sainLocation, _sainWinter;
        static float _nextSain, _nextComet;
        static bool _loggedComet, _winterRead;

        internal static void Init()
        {
            SainPresent = IL2CPPChainloader.Instance.Plugins.ContainsKey(SainGuid);
            CometPresent = IL2CPPChainloader.Instance.Plugins.ContainsKey(CometGuid);
            try
            {
                if (SainPresent)
                {
                    var manager = AccessTools.TypeByName("SAIN.Components.BotManagerComponent");
                    var time = AccessTools.TypeByName("SAIN.Components.BotController.TimeClass");
                    _sainManager = manager != null ? AccessTools.Property(manager, "Instance") : null;
                    _sainTimeVision = manager != null ? AccessTools.Property(manager, "TimeVision") : null;
                    _sainTimeGain = time != null ? AccessTools.Property(time, "TimeGainSightModifier") : null;
                    if (_sainManager == null || _sainTimeVision == null || _sainTimeGain == null)
                        Plugin.Log.LogWarning("SAIN found, but its TimeGainSightModifier is not where expected; SAIN night-light dedupe off.");
                    var world = AccessTools.TypeByName("SAIN.Components.GameWorldComponent");
                    var location = AccessTools.TypeByName("SAIN.Components.LocationClass");
                    _sainWorld = world != null ? AccessTools.Property(world, "Instance") : null;
                    _sainLocation = world != null ? AccessTools.Property(world, "Location") : null;
                    _sainWinter = location != null ? AccessTools.Property(location, "WinterActive") : null;
                }
                if (CometPresent)
                {
                    var plugin = AccessTools.TypeByName("Comet.Client.Plugin");
                    var config = AccessTools.TypeByName("Comet.Core.CometConfig");
                    _cometInstance = plugin != null ? AccessTools.Field(plugin, "Instance") : null;
                    _cometConfig = plugin != null ? AccessTools.Field(plugin, "config") : null;
                    _cometEnabled = config != null ? AccessTools.Property(config, "Enabled") : null;
                    _cometLight = config != null ? AccessTools.Property(config, "LightBasedDetection") : null;
                    if (_cometInstance == null || _cometConfig == null || _cometEnabled == null || _cometLight == null)
                        Plugin.Log.LogWarning("COMET found, but its LightBasedDetection setting is not where expected; treating it as off.");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Mod compatibility lookup failed: " + ex.Message);
            }
        }

        internal static void ResetRaid()
        {
            CometLightActive = false;
            SainTimeMod = 1f;
            WinterActive = false;
            _nextSain = _nextComet = 0f;
            _loggedComet = _winterRead = false;
        }

        internal static void Tick(float now, Tuning t)
        {
            if (now >= _nextSain && _sainTimeGain != null)
            {
                _nextSain = now + 1f;
                try
                {
                    var manager = _sainManager.GetValue(null);
                    var time = manager != null ? _sainTimeVision.GetValue(manager) : null;
                    SainTimeMod = time != null ? (float)_sainTimeGain.GetValue(time) : 1f;
                    if (!_winterRead && _sainWinter != null)
                    {
                        var world = _sainWorld.GetValue(null);
                        var location = world != null ? _sainLocation.GetValue(world) : null;
                        if (location != null)
                        {
                            WinterActive = (bool)_sainWinter.GetValue(location);
                            _winterRead = true;
                            if (WinterActive) Plugin.Log.LogInfo("Winter map: snow camo rules on, grass cover off.");
                        }
                    }
                }
                catch (Exception ex)
                {
                    _sainTimeGain = null;
                    SainTimeMod = 1f;
                    Plugin.Log.LogWarning("Reading SAIN time modifier failed, dedupe off: " + ex.Message);
                }
            }

            if (now >= _nextComet && _cometLight != null)
            {
                _nextComet = now + 5f; // COMET's raid config arrives shortly after raid start
                try
                {
                    var plugin = _cometInstance.GetValue(null);
                    var config = plugin != null ? _cometConfig.GetValue(plugin) : null;
                    CometLightActive = config != null && (bool)_cometEnabled.GetValue(config) && (bool)_cometLight.GetValue(config);
                }
                catch (Exception ex)
                {
                    _cometLight = null;
                    CometLightActive = false;
                    Plugin.Log.LogWarning("Reading COMET config failed, treating light detection as off: " + ex.Message);
                }

                if (CometLightActive && !_loggedComet)
                {
                    _loggedComet = true;
                    if (t.CometMode == CometMode.AutoScale)
                        Plugin.Log.LogInfo("COMET LightBasedDetection is active; auto-scaling ShadowSight shadow slowdown to avoid double-stacking " +
                                           "(disable COMET LightBasedDetection in COMET UI for full ShadowSight control).");
                    else
                        Plugin.Log.LogInfo($"COMET LightBasedDetection is active; COMET overlap mode = {t.CometMode}.");
                }
            }
        }
    }
}
