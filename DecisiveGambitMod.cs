using CesiumLoader.SDK.Mods;
using DecisiveGambit.Features.Battle;
using UnityEngine.SceneManagement;

namespace DecisiveGambit {
    public sealed class DecisiveGambitMod : ModBase {
        private DecisiveGambitService? _service;
        public override string Name => "DecisiveGambit";
        public override string Version => "0.1.3";
        public override string Description => "在战斗中自动准备、判断必死局面并果断闪避，减少犹豫与等待，增添一搏的刺激感。";
        public override void OnInitialize() => _service = new DecisiveGambitService(this);
        public override void OnUpdate() => _service?.Tick();
        public override void OnSceneLoaded(Scene scene, LoadSceneMode mode) => _service?.Clear();
        public override void OnSceneUnloaded(Scene scene) => _service?.Clear();
        public override void OnUnload() { _service?.Clear(); _service = null; }
    }
}
