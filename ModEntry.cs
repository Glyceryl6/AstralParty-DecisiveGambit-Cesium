using CesiumLoader.SDK.Manifests;
using CesiumLoader.SDK.Mods;

namespace DecisiveGambit {
    public static class ModEntry {
        public static void Main() {
            SdkManifest.ExportSidecar();
            ModBase.Run(new DecisiveGambitMod(), tag: "DecisiveGambit");
        }
    }
}
