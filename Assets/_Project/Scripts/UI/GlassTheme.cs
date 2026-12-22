using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.UI
{
    /// <summary>
    /// Glass look for the app's spatial windows: a saved transparency value (40% to 95%), see-through
    /// surfaces in the windows' own dark tint, a light border and a soft layered shadow. No shaders:
    /// each surface is a plain uGUI Image whose alpha is set from the value, and a shadow is two dark
    /// rounded Images behind it. Text stays readable at 95% because the font materials carry a soft
    /// dark underlay (MaterialAssets). Registered images are updated once when the value changes, so
    /// there are no per-frame allocations.
    /// </summary>
    public static class GlassTheme
    {
        public const float MinTransparency = 0.40f;
        public const float MaxTransparency = 0.95f;
        // 45% see-through: dark enough that text stays easy to read against the real world.
        public const float DefaultTransparency = 0.45f;
        public const string PrefsKey = "CardboardXR.GlassTransparency";
        public const float BorderAlpha = M3Theme.k_GlassBorderAlpha;
        public const float ShadowOpacity = 0.30f;
        public const float SelectedButtonFloor = 0.35f;

        struct Registration
        {
            public Image Image;
            public Color BaseColor;
            public float AlphaScale;
        }

        static readonly List<Registration> s_Registered = new();
        static float s_Transparency = -1f;
        static Sprite s_Ring;
        const float k_RingThicknessPx = 7f;

        /// <summary>The saved see-through amount, 0.40 (most tint) to 0.95 (almost clear).</summary>
        public static float Transparency
        {
            get
            {
                if (s_Transparency < 0f)
                    s_Transparency = ClampTransparency(PlayerPrefs.GetFloat(PrefsKey, DefaultTransparency));
                return s_Transparency;
            }
        }

        /// <summary>Raised after the transparency changes (settings slider and glass buttons follow it).</summary>
        public static event Action Changed;

        public static float ClampTransparency(float value) => Mathf.Clamp(value, MinTransparency, MaxTransparency);

        /// <summary>Surface opacity for a transparency value: 40% -> 0.60, 95% -> 0.05. Pure.</summary>
        public static float GlassAlpha(float transparency) => 1f - ClampTransparency(transparency);

        /// <summary>The base colour with the glass alpha for this transparency. Pure.</summary>
        public static Color GlassColor(Color baseColor, float transparency, float alphaScale = 1f) =>
            new(baseColor.r, baseColor.g, baseColor.b,
                Mathf.Clamp01(GlassAlpha(transparency) * Mathf.Max(0f, alphaScale)));

        /// <summary>A light border colour: the base hue at a fixed low alpha, readable at any transparency. Pure.</summary>
        public static Color BorderColor(Color baseColor) =>
            new(baseColor.r, baseColor.g, baseColor.b, BorderAlpha);

        /// <summary>Maps the slider's 0..1 position to 40%..95%. Pure.</summary>
        public static float TransparencyFromSlider(float fraction) =>
            Mathf.Lerp(MinTransparency, MaxTransparency, Mathf.Clamp01(fraction));

        /// <summary>Maps 40%..95% back to the slider's 0..1 position. Pure.</summary>
        public static float SliderFromTransparency(float transparency) =>
            Mathf.InverseLerp(MinTransparency, MaxTransparency, ClampTransparency(transparency));

        /// <summary>
        /// Fill colour for a glass button (such as an AirKeyboard key): the transparency drives its
        /// alpha, and a selected button keeps a floor so it still reads as on. Pure.
        /// </summary>
        public static Color ButtonGlass(Color container, bool selected, float transparency)
        {
            var alpha = Mathf.Max(GlassAlpha(transparency), selected ? SelectedButtonFloor : 0f);
            return new Color(container.r, container.g, container.b, Mathf.Clamp01(alpha * Mathf.Clamp01(container.a)));
        }

        public static void SetTransparency(float value)
        {
            var clamped = ClampTransparency(value);
            s_Transparency = clamped;
            PlayerPrefs.SetFloat(PrefsKey, clamped);
            PlayerPrefs.Save();
            ApplyRegistered();
            Changed?.Invoke();
        }

        /// <summary>Returns the glass to its readable default (the Reset button).</summary>
        public static void ResetToDefault() => SetTransparency(DefaultTransparency);

        /// <summary>Registers a surface Image; it is recoloured now and whenever the slider changes. The
        /// image's RGB comes from baseColor and its alpha from the glass transparency.</summary>
        public static void Register(Image image, Color baseColor, float alphaScale = 1f)
        {
            if (image == null)
                return;
            for (var i = s_Registered.Count - 1; i >= 0; i--)
            {
                if (s_Registered[i].Image == null)
                {
                    s_Registered.RemoveAt(i);
                    continue;
                }
                if (ReferenceEquals(s_Registered[i].Image, image))
                    s_Registered.RemoveAt(i);
            }
            s_Registered.Add(new Registration { Image = image, BaseColor = baseColor, AlphaScale = alphaScale });
            image.color = GlassColor(baseColor, Transparency, alphaScale);
        }

        /// <summary>Changes a registered surface's base tint (for example the browser's night/day theme)
        /// without touching its glass alpha or any other window.</summary>
        public static void UpdateBase(Image image, Color baseColor)
        {
            if (image == null)
                return;
            for (var i = 0; i < s_Registered.Count; i++)
            {
                if (!ReferenceEquals(s_Registered[i].Image, image))
                    continue;
                var entry = s_Registered[i];
                entry.BaseColor = baseColor;
                s_Registered[i] = entry;
                image.color = GlassColor(baseColor, Transparency, entry.AlphaScale);
                return;
            }
            image.color = GlassColor(baseColor, Transparency);
        }

        public static void ApplyRegistered()
        {
            var transparency = Transparency;
            for (var i = s_Registered.Count - 1; i >= 0; i--)
            {
                var entry = s_Registered[i];
                if (entry.Image == null)
                {
                    s_Registered.RemoveAt(i);
                    continue;
                }
                entry.Image.color = GlassColor(entry.BaseColor, transparency, entry.AlphaScale);
            }
        }

        public static void ClearRegistered() => s_Registered.Clear();

        /// <summary>Stops a surface following the glass transparency (for example when the HUD
        /// switches from transparent glass to an opaque or generated background).</summary>
        public static void Unregister(Image image)
        {
            if (image == null)
                return;
            for (var i = s_Registered.Count - 1; i >= 0; i--)
            {
                if (s_Registered[i].Image == null || ReferenceEquals(s_Registered[i].Image, image))
                    s_Registered.RemoveAt(i);
            }
        }

        /// <summary>
        /// Adds a soft shadow behind a surface: two dark rounded Images, slightly larger and lower,
        /// so the window lifts off the real world without a blur shader.
        /// </summary>
        public static void AddSoftShadow(RectTransform surface, float radius, float spread = 6f, float offsetY = -4f)
        {
            if (surface == null || surface.parent == null)
                return;
            if (!(surface.parent is RectTransform parent))
                return;
            AddShadowLayer(surface, parent, radius, spread * 2f, offsetY - spread * 0.5f, ShadowOpacity * 0.55f);
            AddShadowLayer(surface, parent, radius, spread, offsetY, ShadowOpacity);
        }

        // A white rounded-rectangle ring as a nine-sliced sprite (the same circle as M3Shapes.Round, with
        // its middle cut out). Borders use it instead of a filled rounded rectangle, so at 95%
        // transparency nothing lies behind the glass body and the real world shows through.
        static Sprite RingSprite
        {
            get
            {
                if (s_Ring != null)
                    return s_Ring;
                const int size = M3Shapes.k_Size;
                const float outer = size / 2f;
                const float inner = outer - k_RingThicknessPx;
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
                {
                    name = "M3 Ring",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear,
                };
                var pixels = new Color32[size * size];
                for (var y = 0; y < size; y++)
                {
                    for (var x = 0; x < size; x++)
                    {
                        var dx = x + 0.5f - outer;
                        var dy = y + 0.5f - outer;
                        var distance = Mathf.Sqrt(dx * dx + dy * dy);
                        var alpha = Mathf.Clamp01(outer - distance + 0.5f) * Mathf.Clamp01(distance - inner + 0.5f);
                        pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                    }
                }
                texture.SetPixels32(pixels);
                texture.Apply(true);
                var slice = k_RingThicknessPx + 2f;
                s_Ring = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                    SpriteMeshType.FullRect, new Vector4(slice, slice, slice, slice));
                s_Ring.name = "M3 Ring";
                s_Ring.hideFlags = s_Ring.texture.hideFlags = HideFlags.DontSave;
                return s_Ring;
            }
        }

        /// <summary>Turns a surface Image into a hollow rounded border ring: only the rim is drawn,
        /// so the border never colours the see-through middle of a glass window.</summary>
        public static void ApplyRing(Image image, float radius)
        {
            if (image == null)
                return;
            var size = image.rectTransform.rect.size;
            if (size.x <= 0f || size.y <= 0f)
                size = image.rectTransform.sizeDelta;
            var clamped = Mathf.Max(0.01f, Mathf.Min(radius, Mathf.Min(size.x, size.y) / 2f));
            image.sprite = RingSprite;
            image.type = Image.Type.Sliced;
            image.fillCenter = false;
            image.pixelsPerUnitMultiplier = M3Shapes.PixelsPerUnitMultiplier(clamped);
        }

        static void AddShadowLayer(RectTransform surface, RectTransform parent, float radius, float grow, float offsetY,
            float alpha)
        {
            var go = new GameObject("Soft Shadow", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchoredPosition = surface.anchoredPosition + new Vector2(0f, offsetY);
            rect.sizeDelta = surface.sizeDelta + Vector2.one * (2f * grow);
            var image = go.AddComponent<Image>();
            image.color = new Color(0f, 0f, 0f, alpha);
            image.raycastTarget = false;
            M3Shapes.Apply(image, radius > 0f ? radius + grow : grow);
            go.transform.SetSiblingIndex(surface.GetSiblingIndex());
        }
    }
}
