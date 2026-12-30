using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace ShadowSight
{
    /// <summary>
    /// Post-processes the bot "visibility change speed" (how fast a bot's sight of a target fills up).
    /// Runs after SAIN's postfix on the same method; we divide by our own multiplier.
    /// Only runs where bots are simulated (single player, Fika host / headless). ORBIT's CheckLookEnemy
    /// prefix already skips dormant targets, so this never fires for Ghost Mode sleepers.
    /// Hot path: zero allocations, no physics. Everything heavy is cached per human by SceneLightSampler.
    /// </summary>
    public class VisionSpeedPatch : ModulePatch
    {
        sealed class BotInfo
        {
            public ConfigEntry<float> Scale; // live entry so F12 changes apply mid-raid
            public string Role;
            public bool Nvg, Thermal;
            public IntPtr Headwear;
            public ThermalVisionComponent ThermalDevice;
            public float NextCheck;
        }

        static readonly Dictionary<string, BotInfo> Bots = new Dictionary<string, BotInfo>();

        // The speed and the distance of one enemy are worked out back to back in CheckLookEnemy: build once, reuse.
        static IntPtr _lastInfo;
        static int _lastFrame = -1;
        static Sight _lastSight;

        // Debug readout for the local player.
        internal static float LastLocalMultiplier = 1f, LastLocalDistanceScale = 1f;
        internal static string LastLocalBot = "-";

        public VisionSpeedPatch() : base(Plugin.Guid + ".VisionSpeedPatch") { }

        internal static void Clear()
        {
            Bots.Clear();
            CoverProfileProbe.Clear();
            _lastInfo = IntPtr.Zero;
            _lastFrame = -1;
        }

        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(EnemyInfo), nameof(EnemyInfo.GetVisibilityChangeSpeedK));

        [PatchPostfix]
        [HarmonyPriority(Priority.Last)] // after SAIN
        static void Postfix(EnemyInfo __instance, IAIData enemyAiData, ref float __result)
        {
            if (!Plugin.Enabled.Value || enemyAiData == null || enemyAiData.IsAI) return; // humans only: bot-vs-bot (and ORBIT ghost fights) untouched
            if (!TryGetSight(__instance, __instance.Owner, enemyAiData, out var sight, out var bot)) return;

            float m = VisionMath.TimeMultiplier(sight, Plugin.Tuning);
            __result /= m;

            if (enemyAiData.Player.IsYourPlayer)
            {
                LastLocalMultiplier = m;
                LastLocalBot = bot.Role;
            }
        }

        /// <summary>The sight of this bot on this human, built at most once per frame per EnemyInfo.</summary>
        internal static bool TryGetSight(EnemyInfo info, BotOwner owner, IAIData ai, out Sight sight) => TryGetSight(info, owner, ai, out sight, out _);

        static bool TryGetSight(EnemyInfo info, BotOwner owner, IAIData ai, out Sight sight, out BotInfo bot)
        {
            sight = default;
            bot = null;
            var target = ai.Player;
            if (target == null || owner == null) return false;

            float now = Time.time;
            bot = GetBot(owner, now);
            int frame = Time.frameCount;
            if (info.Id() == _lastInfo && frame == _lastFrame)
            {
                sight = _lastSight;
                return true;
            }

            var t = Plugin.Tuning;
            var e = Exposures.Get(target.ProfileId);
            Exposures.FillTarget(ref sight, e, ai, now, t);
            sight.Distance = info.Distance;
            sight.TypeScale = bot.Scale.Value;
            sight.Nvg = bot.Nvg;
            sight.Thermal = bot.Thermal;
            sight.Visible = info.IsVisible;
            sight.Engaged = VisionMath.Engaged(info.IsVisible, info.HaveSeenPersonal, now - info.PersonalLastSeenTime,
                (target.Position - info.PersonalLastPos).sqrMagnitude, now - info.LastGetHitTime, now - info.LastDoHitTime, t);
            sight.Silhouette = CoverProfileProbe.Silhouette(info, owner, e, sight, now, t);
            if (target.IsYourPlayer) e.Silhouette = sight.Silhouette;

            _lastInfo = info.Id();
            _lastFrame = frame;
            _lastSight = sight;
            return true;
        }

        static BotInfo GetBot(BotOwner owner, float now)
        {
            if (!Bots.TryGetValue(owner.ProfileId, out var info))
            {
                var role = owner.Profile.Info.Settings.Role.ToString();
                Bots[owner.ProfileId] = info = new BotInfo { Role = role, Scale = ScaleFor(owner, role) };
            }

            if (now >= info.NextCheck)
            {
                info.NextCheck = now + 1f;
                info.Nvg = owner.NightVision != null && owner.NightVision.UsingNow;
                info.Thermal = UsingThermal(info, owner.GetPlayer);
            }
            return info;
        }

        // Read-only look at the headwear tree, walked only when the helmet changes; never moves items.
        static bool UsingThermal(BotInfo info, Player player)
        {
            var head = player?.Equipment?.GetSlot(EquipmentSlot.Headwear)?.ContainedItem;
            if (head.Id() != info.Headwear)
            {
                info.Headwear = head.Id();
                info.ThermalDevice = null;
                if (head != null)
                {
                    foreach (var item in head.GetAllItems())
                    {
                        if (!item.TryGetItemComponent(out ThermalVisionComponent th)) continue;
                        info.ThermalDevice = th;
                        break;
                    }
                }
            }
            var device = info.ThermalDevice;
            return device != null && device.Togglable != null && device.Togglable.On;
        }

        static ConfigEntry<float> ScaleFor(BotOwner owner, string role)
        {
            switch (VisionMath.ClassOf(role, owner.Boss != null && owner.Boss.IamBoss))
            {
                case BotClass.Boss: return Plugin.BossScale;
                case BotClass.Follower: return Plugin.FollowerScale;
                case BotClass.Raider: return Plugin.RaiderScale;
                case BotClass.Pmc: return Plugin.PmcScale;
                default: return Plugin.ScavScale;
            }
        }
    }
}
