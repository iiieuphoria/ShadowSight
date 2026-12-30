using BepInEx;
using BepInEx.Unity.IL2CPP;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using Fika.Core.Main.Utils;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;
using UnityEngine;

namespace ShadowSight.FikaSync
{
    /// <summary>
    /// Client -> host: "this is my foliage cover". Brightness is no longer sent: the host samples every human's light itself
    /// (SceneLightSampler needs no camera). Foliage is client-simulated (EFT's FoliageIntersectionSystem runs on the owner),
    /// so it still has to travel. Bots only run on the host, so nothing flows back.
    /// </summary>
    public struct ExposurePacket : INetSerializable
    {
        public string ProfileId;
        public byte Foliage; // 0..254

        public void Serialize(NetDataWriter writer)
        {
            writer.Put(ProfileId, 64);
            writer.Put(Foliage);
        }

        public void Deserialize(NetDataReader reader)
        {
            ProfileId = reader.GetString();
            Foliage = reader.GetByte();
        }
    }

    [BepInPlugin("com.iieuphoria.shadowsight.fikasync", "Euphoria-ShadowSightFikaSync", Plugin.Version)]
    [BepInDependency(Plugin.Guid)]
    [BepInDependency("com.fika.core")]
    public class FikaSyncPlugin : BasePlugin
    {
        const byte Unsent = 255;

        ConfigEntry<float> _sendRate;
        ConfigEntry<int> _threshold;

        IFikaNetworkManager _net;
        float _nextCheck, _lastSend;
        byte _sentFoliage = Unsent;

        public sealed class Runner : MonoBehaviour
        {
            internal static FikaSyncPlugin Owner;
            public Runner(System.IntPtr pointer) : base(pointer) { }
            void Update() => Owner.Update();
        }

        public override void Load()
        {
            Runner.Owner = this;
            AddComponent<Runner>();
            _sendRate = Config.Bind("Sync", "Sends per second", 2f,
                new ConfigDescription("Max foliage updates per second sent to the host (only when the value changes).", new AcceptableValueRange<float>(0.2f, 10f)));
            _threshold = Config.Bind("Sync", "Change threshold", 8,
                new ConfigDescription("Only send when foliage moved by at least this much (0-254 scale). Entering/leaving cover always sends; a keepalive goes out every 5 s.",
                    new AcceptableValueRange<int>(1, 64)));

            // Plugin-lifetime subscriptions: no unsubscribe needed.
            FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerCreatedEvent>(OnNetworkCreated);
            FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerDestroyedEvent>(OnNetworkDestroyed);
        }

        void OnNetworkCreated(FikaNetworkManagerCreatedEvent e)
        {
            _net = e.Manager;
            _net.RegisterPacket<ExposurePacket>(OnPacket);
            _sentFoliage = Unsent;
            _lastSend = 0f;
        }

        void OnNetworkDestroyed(FikaNetworkManagerDestroyedEvent e) => _net = null;

        static void OnPacket(ExposurePacket p)
        {
            if (!FikaBackendUtils.IsServer || string.IsNullOrEmpty(p.ProfileId)) return;
            Exposures.SetRemoteFoliage(p.ProfileId, p.Foliage / 254f);
        }

        void Update()
        {
            if (_net == null || !FikaBackendUtils.IsClient || Time.time < _nextCheck) return;
            _nextCheck = Time.time + 1f / _sendRate.Value;

            var id = Exposures.LocalProfileId;
            var me = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance.MainPlayer : null;
            if (id == null || me == null || me.AIData == null) return;

            // The local sampler's smoothed value: already bridges EFT's 1 s foliage reset, so the host sees no flicker.
            byte foliage = (byte)Mathf.RoundToInt(Mathf.Clamp01(Exposures.Get(id).Foliage) * 254f);
            bool zeroEdge = (foliage == 0) != (_sentFoliage == 0); // entering/leaving cover must never sit under the threshold
            bool changed = _sentFoliage == Unsent || zeroEdge || Mathf.Abs(foliage - _sentFoliage) >= _threshold.Value;
            if (!changed && Time.time - _lastSend < 5f) return;

            var packet = new ExposurePacket { ProfileId = id, Foliage = foliage };
            _net.SendData(ref packet, DeliveryMethod.Sequenced, false);
            _sentFoliage = foliage;
            _lastSend = Time.time;
        }
    }
}
