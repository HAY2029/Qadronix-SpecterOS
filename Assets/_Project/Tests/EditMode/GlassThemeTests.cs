using System;
using CardboardXR.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Stereo.Tests
{
    public class GlassThemeTests
    {
        float m_Previous;

        [SetUp]
        public void SetUp()
        {
            m_Previous = GlassTheme.Transparency;
            GlassTheme.ClearRegistered();
        }

        [TearDown]
        public void TearDown()
        {
            GlassTheme.ClearRegistered();
            GlassTheme.SetTransparency(m_Previous);
        }

        [Test]
        public void TransparencyIsClampedBetween40And95Percent()
        {
            Assert.AreEqual(0.40f, GlassTheme.ClampTransparency(0.1f), 1e-5f);
            Assert.AreEqual(0.95f, GlassTheme.ClampTransparency(0.99f), 1e-5f);
            Assert.AreEqual(0.60f, GlassTheme.ClampTransparency(0.60f), 1e-5f);
            Assert.AreEqual(0.40f, GlassTheme.MinTransparency, 1e-5f);
            Assert.AreEqual(0.95f, GlassTheme.MaxTransparency, 1e-5f);
            Assert.GreaterOrEqual(GlassTheme.DefaultTransparency, GlassTheme.MinTransparency);
            Assert.LessOrEqual(GlassTheme.DefaultTransparency, GlassTheme.MaxTransparency);
        }

        [Test]
        public void GlassAlphaIsOneMinusTransparency()
        {
            Assert.AreEqual(0.60f, GlassTheme.GlassAlpha(0.40f), 1e-5f);
            Assert.AreEqual(0.45f, GlassTheme.GlassAlpha(0.55f), 1e-5f);
            Assert.AreEqual(0.05f, GlassTheme.GlassAlpha(0.95f), 1e-5f);
            Assert.AreEqual(0.05f, GlassTheme.GlassAlpha(2f), 1e-5f, "values above the range clamp to 95%");
        }

        [Test]
        public void GlassColorKeepsTintAndAppliesAlpha()
        {
            var baseColor = new Color(0.2f, 0.4f, 0.6f, 1f);
            var glass = GlassTheme.GlassColor(baseColor, 0.8f);
            Assert.AreEqual(0.2f, glass.r, 1e-5f);
            Assert.AreEqual(0.4f, glass.g, 1e-5f);
            Assert.AreEqual(0.6f, glass.b, 1e-5f);
            Assert.AreEqual(0.2f, glass.a, 1e-5f);
            var thinner = GlassTheme.GlassColor(baseColor, 0.8f, 0.5f);
            Assert.AreEqual(0.1f, thinner.a, 1e-5f);
        }

        [Test]
        public void BorderIsLightAndKeepsItsHue()
        {
            var border = GlassTheme.BorderColor(new Color(0.82f, 0.74f, 1f, 0.26f));
            Assert.AreEqual(0.82f, border.r, 1e-5f);
            Assert.AreEqual(0.74f, border.g, 1e-5f);
            Assert.AreEqual(1f, border.b, 1e-5f);
            Assert.AreEqual(GlassTheme.BorderAlpha, border.a, 1e-5f);
        }

        [Test]
        public void SliderMapsToTransparencyRange()
        {
            Assert.AreEqual(0.40f, GlassTheme.TransparencyFromSlider(0f), 1e-5f);
            Assert.AreEqual(0.95f, GlassTheme.TransparencyFromSlider(1f), 1e-5f);
            Assert.AreEqual(0.675f, GlassTheme.TransparencyFromSlider(0.5f), 1e-5f);
            Assert.AreEqual(0.5f, GlassTheme.SliderFromTransparency(0.675f), 1e-5f);
            Assert.AreEqual(0f, GlassTheme.SliderFromTransparency(0.1f), 1e-5f);
            Assert.AreEqual(1f, GlassTheme.SliderFromTransparency(2f), 1e-5f);
            Assert.AreEqual(0.8f,
                GlassTheme.SliderFromTransparency(GlassTheme.TransparencyFromSlider(0.8f)), 1e-5f);
        }

        [Test]
        public void GlassButtonFollowsTransparencyAndKeepsSelectedFloor()
        {
            var container = new Color(0.8f, 0.8f, 0.9f, 1f);
            Assert.AreEqual(0.2f, GlassTheme.ButtonGlass(container, false, 0.8f).a, 1e-5f);
            Assert.AreEqual(GlassTheme.SelectedButtonFloor,
                GlassTheme.ButtonGlass(container, true, 0.8f).a, 1e-5f);
            Assert.AreEqual(0.60f, GlassTheme.ButtonGlass(container, true, 0.4f).a, 1e-5f);
            var translucent = new Color(0.8f, 0.8f, 0.9f, 0.5f);
            Assert.AreEqual(0.1f, GlassTheme.ButtonGlass(translucent, false, 0.8f).a, 1e-5f);
        }

        [Test]
        public void DefaultIsReadableAndResetRestoresIt()
        {
            Assert.LessOrEqual(GlassTheme.DefaultTransparency, 0.60f, "default glass is opaque enough to read text");
            Assert.GreaterOrEqual(GlassTheme.DefaultTransparency, GlassTheme.MinTransparency);
            GlassTheme.SetTransparency(0.95f);
            GlassTheme.ResetToDefault();
            Assert.AreEqual(GlassTheme.DefaultTransparency, GlassTheme.Transparency, 1e-5f);
            Assert.AreEqual(GlassTheme.DefaultTransparency, PlayerPrefs.GetFloat(GlassTheme.PrefsKey, -1f), 1e-5f);
        }

        [Test]
        public void SetTransparencySavesClampsAndNotifies()
        {
            var calls = 0;
            Action handler = () => calls++;
            GlassTheme.Changed += handler;
            try
            {
                GlassTheme.SetTransparency(0.1f);
                Assert.AreEqual(0.40f, GlassTheme.Transparency, 1e-5f);
                Assert.AreEqual(0.40f, PlayerPrefs.GetFloat(GlassTheme.PrefsKey, -1f), 1e-5f);

                GlassTheme.SetTransparency(0.97f);
                Assert.AreEqual(0.95f, GlassTheme.Transparency, 1e-5f);
                Assert.AreEqual(0.95f, PlayerPrefs.GetFloat(GlassTheme.PrefsKey, -1f), 1e-5f);

                GlassTheme.SetTransparency(0.70f);
                Assert.AreEqual(0.70f, GlassTheme.Transparency, 1e-5f);
                Assert.AreEqual(3, calls);
            }
            finally
            {
                GlassTheme.Changed -= handler;
            }
        }

        [Test]
        public void RegisteredSurfacesFollowTransparencyAndThemeChanges()
        {
            var go = new GameObject("Glass Surface Test");
            try
            {
                var image = go.AddComponent<Image>();
                GlassTheme.SetTransparency(0.80f);
                GlassTheme.Register(image, new Color(0.2f, 0.3f, 0.4f, 1f));
                Assert.AreEqual(0.2f, image.color.a, 1e-5f);
                Assert.AreEqual(0.2f, image.color.r, 1e-5f);

                GlassTheme.SetTransparency(0.95f);
                Assert.AreEqual(0.05f, image.color.a, 1e-5f);

                GlassTheme.UpdateBase(image, new Color(1f, 0f, 0f, 1f));
                Assert.AreEqual(1f, image.color.r, 1e-5f);
                Assert.AreEqual(0.05f, image.color.a, 1e-5f, "theme change keeps the glass alpha");

                GlassTheme.SetTransparency(0.50f);
                Assert.AreEqual(0.5f, image.color.a, 1e-5f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void SoftShadowAddsTwoLayersBehindTheSurface()
        {
            var parentGo = new GameObject("Shadow Parent", typeof(RectTransform));
            var surfaceGo = new GameObject("Surface", typeof(RectTransform));
            try
            {
                var parent = (RectTransform)parentGo.transform;
                var surface = (RectTransform)surfaceGo.transform;
                surface.SetParent(parent, false);
                surface.sizeDelta = new Vector2(400f, 200f);
                surfaceGo.AddComponent<Image>();

                GlassTheme.AddSoftShadow(surface, 32f);

                Assert.AreEqual(3, parent.childCount);
                Assert.AreEqual(2, surface.GetSiblingIndex(), "the surface draws on top of its shadows");
                for (var i = 0; i < 2; i++)
                {
                    var shadow = parent.GetChild(i);
                    var image = shadow.GetComponent<Image>();
                    Assert.IsNotNull(image);
                    Assert.IsFalse(image.raycastTarget);
                    Assert.Greater(image.color.a, 0f);
                    Assert.Greater(((RectTransform)shadow).sizeDelta.x, 400f);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parentGo);
                UnityEngine.Object.DestroyImmediate(surfaceGo);
            }
        }
    }
}
