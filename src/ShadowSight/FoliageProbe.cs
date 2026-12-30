using EFT;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace ShadowSight
{
    /// <summary>
    /// Bush and grass cover per human, 3 Hz, and no physics at all while the player hasn't moved 0.35 m or changed posture.
    /// EFT only reports foliage when your capsule is inside a TreeInteractive trigger; this also catches crouching against a
    /// bush edge and lying in tall grass. NonAlloc queries into one shared buffer.
    /// </summary>
    internal static class FoliageProbe
    {
        const float Interval = 0.333f, BushRadius = 1.35f, GrassRadius = 1f;
        static readonly Il2CppReferenceArray<Collider> Buffer = new Il2CppReferenceArray<Collider>(16); // a C# array would be a copy

        internal static void Update(Exposure e, Player p, IAIData ai, float now, Tuning t)
        {
            if (now < e.NextFoliageProbe) return;
            e.NextFoliageProbe = now + Interval;

            Vector3 pos = p.Position;
            bool low = e.Prone || e.PoseLevel < 0.35f;
            if (e.FoliageProbed && low == e.FoliageProbeLow && (pos - e.FoliageProbePos).sqrMagnitude < 0.1225f) return;
            e.FoliageProbed = true;
            e.FoliageProbePos = pos;
            e.FoliageProbeLow = low;

            // Bushes: closeness to each overlapping foliage collider's bounds (1 = inside it).
            Vector3 chest = e.Chest;
            int hits = Physics.OverlapSphereNonAlloc(chest, BushRadius, Buffer, LayersMaskController.Foliage, QueryTriggerInteraction.Collide);
            float sum = 0f;
            for (int i = 0; i < hits; i++)
            {
                var c = Buffer[i];
                if (c == null) continue;
                float d = Vector3.Distance(c.bounds.ClosestPoint(chest), chest);
                sum += 1f - Mathf.Clamp01(d / BushRadius);
            }
            e.BushCover = VisionMath.BushCover(sum);

            // Ground under the feet: outdoor terrain (vs floors, roads, rubble). One short ray, only when moved.
            bool inside = ai.IsInside, onTerrain = false;
            if (!inside && Physics.Raycast(pos + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 1.2f,
                    LayersMaskController.TerrainMask | LayersMaskController.HighPolyCollider, QueryTriggerInteraction.Ignore))
                onTerrain = ((1 << hit.collider.gameObject.layer) & LayersMaskController.TerrainMask) != 0;
            e.OnTerrain = onTerrain;

            // Grass only matters prone or low-crouched: zero cost when standing.
            int grass = 0;
            if (!inside && low)
                grass = Physics.OverlapSphereNonAlloc(pos + Vector3.up * 0.35f, GrassRadius, Buffer, LayersMaskController.Grass, QueryTriggerInteraction.Collide);
            e.Grass = VisionMath.GrassCover(grass, e.Prone, !e.Prone && e.PoseLevel < 0.35f, onTerrain, t);

            for (int i = 0; i < Buffer.Length; i++) Buffer[i] = null; // don't pin scene colliders between probes
        }
    }
}
