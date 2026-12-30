using System;
using System.Reflection;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace ShadowSight
{
    /// <summary>
    /// Shrinks the bot's effective vision range at a concealed human. EFT drops line of sight when
    /// LookSensor.VisibleDist + addSensorDistance &lt; distance. 5.0 copied GetAdditionalSensorDistance into its caller, so the
    /// distance is changed where it is used, for each body part. SAIN's prefix on the same method adds its own range first,
    /// so the current range is VisibleDist + addSensorDistance and we only ever subtract from it.
    /// Never below MinVisionDistance, never while the bot already sees the target.
    /// </summary>
    public class VisionDistancePatch : ModulePatch
    {
        // All parts of one enemy are checked back to back: work the scale out once.
        static IntPtr _bot;
        static int _target;
        static int _frame = -1;
        static float _scale;

        public VisionDistancePatch() : base(Plugin.Guid + ".VisionDistancePatch") { }

        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(EnemyPartVision), nameof(EnemyPartVision.CalculatePartVisibility));

        [PatchPrefix, HarmonyPriority(Priority.Last)]
        static void Prefix(BotOwner owner, EnemyPart enemyPart, ref float addSensorDistance)
        {
            var t = Plugin.Tuning;
            // The game passes -1 for a blinded bot
            if (addSensorDistance < 0f || !Plugin.Enabled.Value || !t.DistanceEnabled || owner == null || owner.LookSensor == null) return;
            var person = enemyPart.EnemyPlayer;
            var ai = person?.AIData;
            if (ai == null || ai.IsAI) return;

            int frame = Time.frameCount;
            if (frame != _frame || owner.Id() != _bot || person.Id != _target)
            {
                _frame = frame;
                _bot = owner.Id();
                _target = person.Id;
                _scale = owner.EnemiesController.EnemyInfos.TryGetValue(person, out var info) && VisionSpeedPatch.TryGetSight(info, owner, ai, out var sight)
                    ? VisionMath.DistanceScale(sight, t) : 1f;
                if (ai.Player.IsYourPlayer) VisionSpeedPatch.LastLocalDistanceScale = _scale;
            }
            if (_scale >= 1f) return;
            addSensorDistance += VisionMath.DistanceDelta(owner.LookSensor.VisibleDist + addSensorDistance, _scale, t);
        }
    }
}
