using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace ShadowSight
{
    /// <summary>
    /// A player's camo profile from visible gear: material tints where they carry colour, item names where the albedo is a
    /// texture (unreadable on the CPU). Rebuilt only when an outer slot's item or model changes, checked at 0.5 Hz by
    /// reference hash; zero per-frame cost. Works for vanilla and modded gear.
    /// </summary>
    internal static class CamoEvaluator
    {
        static readonly EquipmentSlot[] Slots =
            { EquipmentSlot.ArmorVest, EquipmentSlot.TacticalVest, EquipmentSlot.Backpack, EquipmentSlot.Headwear, EquipmentSlot.FaceCover };
        static readonly int ColorId = Shader.PropertyToID("_Color");
        const int MaxRenderers = 16;

        internal static void Update(Exposure e, Player p, float now)
        {
            if (now < e.NextCamoCheck) return;
            e.NextCamoCheck = now + 2f;
            var equipment = p.Equipment;
            var body = p.PlayerBody;
            if (equipment == null || body == null) return;

            int hash = 17;
            for (int i = 0; i < Slots.Length; i++)
            {
                hash = hash * 31 + (equipment.GetSlot(Slots[i])?.ContainedItem).Id().GetHashCode();
                hash = hash * 31 + ModelOf(body, Slots[i]).Id().GetHashCode(); // models load async after the item
            }
            body.BodySkins.TryGetValue(EBodyModelPart.Body, out var torso);
            body.BodySkins.TryGetValue(EBodyModelPart.Feet, out var legs);
            hash = hash * 31 + torso.Id().GetHashCode();
            hash = hash * 31 + legs.Id().GetHashCode();
            if (hash == e.CamoHash) return;
            e.CamoHash = hash;

            var armor = equipment.GetSlot(EquipmentSlot.ArmorVest)?.ContainedItem;
            var rig = equipment.GetSlot(EquipmentSlot.TacticalVest)?.ContainedItem;
            var pack = equipment.GetSlot(EquipmentSlot.Backpack)?.ContainedItem;
            float torsoGear = armor != null && rig != null ? 0.2f : 0.4f;

            var sum = default(CamoProfile);
            float weight = 0f;
            AddItem(ref sum, ref weight, armor, ModelOf(body, EquipmentSlot.ArmorVest), torsoGear);
            AddItem(ref sum, ref weight, rig, ModelOf(body, EquipmentSlot.TacticalVest), torsoGear);
            AddItem(ref sum, ref weight, pack, ModelOf(body, EquipmentSlot.Backpack), 0.25f);
            AddItem(ref sum, ref weight, equipment.GetSlot(EquipmentSlot.Headwear)?.ContainedItem, ModelOf(body, EquipmentSlot.Headwear), 0.075f);
            AddItem(ref sum, ref weight, equipment.GetSlot(EquipmentSlot.FaceCover)?.ContainedItem, ModelOf(body, EquipmentSlot.FaceCover), 0.075f);
            // Clothing shows where there's no armor/rig. Its textures carry the pattern, so only real tints count.
            float clothing = armor == null && rig == null ? 0.6f : 0.2f;
            if (torso != null && TintOf(torso.gameObject, out var c1)) { sum.Add(c1, clothing * 0.6f); weight += clothing * 0.6f; }
            if (legs != null && TintOf(legs.gameObject, out var c2)) { sum.Add(c2, clothing * 0.4f); weight += clothing * 0.4f; }

            if (weight > 0f) sum.Scale(1f / weight);
            e.Camo = sum;
            e.NoBackpack = pack == null;
            e.CamoLabel = sum.Dominant();
        }

        static GameObject ModelOf(PlayerBody body, EquipmentSlot slot) =>
            body.SlotViews != null && body.SlotViews.TryGetByKey(slot, out var view) && view != null ? view.Model : null;

        static void AddItem(ref CamoProfile sum, ref float weight, Item item, GameObject model, float w)
        {
            if (item == null) return;
            if (!(model != null && TintOf(model, out var profile)))
                profile = CamoClassifier.FromName(item.Template._name + " " + item.Template.Name);
            sum.Add(profile, w);
            weight += w;
        }

        /// <summary>Average camo of the coloured (non-neutral) material tints under a model. False if none carry colour.</summary>
        static bool TintOf(GameObject root, out CamoProfile profile)
        {
            profile = default;
            int count = 0;
            int seen = 0;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(false))
            {
                if (seen++ >= MaxRenderers) break;
                foreach (var m in renderer.sharedMaterials)
                {
                    if (m == null || !m.HasProperty(ColorId)) continue;
                    var c = m.GetColor(ColorId);
                    if (!CamoClassifier.FromColor(c.r, c.g, c.b, out var p)) continue;
                    profile.Add(p, 1f);
                    count++;
                }
            }
            if (count == 0) return false;
            profile.Scale(1f / count);
            return true;
        }
    }
}
