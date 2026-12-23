using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace CardboardXR.UI
{
    // The fonts the Material UI is set in, as TextMesh Pro font assets: Roboto in two weights and
    // Material Icons (Round). Kept in Resources so UI built at runtime in any scene finds them; the
    // editor's MaterialAssets step makes it.
    public class M3Assets : ScriptableObject
    {
        public const string k_ResourcePath = "M3Assets";

        [SerializeField] TMP_FontAsset m_Regular;
        [SerializeField] TMP_FontAsset m_Medium;
        [SerializeField] TMP_FontAsset m_Icons;
        [SerializeField] Sprite m_Round;

        static M3Assets s_Instance;
        static bool s_ArabicChecked;

        public static M3Assets Instance
        {
            get
            {
                if (s_Instance == null)
                    s_Instance = Resources.Load<M3Assets>(k_ResourcePath);
                if (s_Instance != null && !s_ArabicChecked)
                {
                    s_ArabicChecked = true;
                    s_Instance.EnsureArabicFallback();
                }
                return s_Instance;
            }
        }

        public TMP_FontAsset Regular => m_Regular;
        public TMP_FontAsset Medium => m_Medium;
        public TMP_FontAsset Icons => m_Icons;
        // M3Shapes' rounded sprite, saved so UI built in the editor keeps it.
        public Sprite Round => m_Round;

        public void Set(TMP_FontAsset regular, TMP_FontAsset medium, TMP_FontAsset icons, Sprite round)
        {
            m_Regular = regular;
            m_Medium = medium;
            m_Icons = icons;
            m_Round = round;
        }

        // Roboto has no Arabic letters. The build step normally adds the Amiri fallback to the saved
        // Roboto assets; this makes the same fallback when running in the editor or a build whose
        // assets were not generated, so Arabic never draws as empty boxes.
        void EnsureArabicFallback()
        {
            var needsRegular = NeedsArabicFallback(m_Regular);
            var needsMedium = NeedsArabicFallback(m_Medium);
            if (!needsRegular && !needsMedium)
                return;
            var arabic = Resources.Load<TMP_FontAsset>("Arabic SDF");
            if (arabic == null)
            {
                var font = Resources.Load<Font>("Amiri-Regular");
                if (font != null)
                {
                    arabic = TMP_FontAsset.CreateFontAsset(font, 64, 8, GlyphRenderMode.SDFAA, 1024, 1024,
                        AtlasPopulationMode.Dynamic, enableMultiAtlasSupport: true);
                    if (arabic != null)
                    {
                        arabic.name = "Arabic SDF";
                        if (arabic.material != null)
                        {
                            // Use the mobile SDF shader the built Roboto assets use, so the shader is
                            // present in the player and matches their look.
                            var shader = Shader.Find("TextMeshPro/Mobile/Distance Field") ??
                                         Shader.Find("TextMeshPro/Distance Field");
                            if (shader != null)
                                arabic.material.shader = shader;
                        }
                    }
                }
            }
            if (arabic == null)
                return;
            if (needsRegular)
                AddFallback(m_Regular, arabic);
            if (needsMedium)
                AddFallback(m_Medium, arabic);
        }

        static bool NeedsArabicFallback(TMP_FontAsset font)
        {
            if (font == null)
                return false;
            var fallbacks = font.fallbackFontAssetTable;
            if (fallbacks == null)
                return true;
            for (var i = 0; i < fallbacks.Count; i++)
            {
                var fallback = fallbacks[i];
                if (fallback != null && (fallback.name == "Arabic SDF" ||
                                          fallback.name.IndexOf("Amiri", System.StringComparison.OrdinalIgnoreCase) >= 0))
                    return false;
            }
            return true;
        }

        static void AddFallback(TMP_FontAsset font, TMP_FontAsset fallback)
        {
            if (font == null || fallback == null)
                return;
            if (font.fallbackFontAssetTable == null)
                font.fallbackFontAssetTable = new System.Collections.Generic.List<TMP_FontAsset>();
            if (!font.fallbackFontAssetTable.Contains(fallback))
                font.fallbackFontAssetTable.Add(fallback);
        }
    }
}
