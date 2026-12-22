using CardboardXR.Demos;
using UnityEditor;
using UnityEngine;

namespace ProjectBootstrap
{
    // Qadronix Cyber Rush XR: the neon target materials, a dark floor grid, and the game demo.
    class CyberRushSetup : DemoSetup
    {
        public override string Name => "CyberRush";
        public override int Order => 7;

        public override DemoCatalog.Entry Entry => new()
        {
            Id = "cyber-rush",
            Title = "Qadronix Cyber Rush XR",
            Description = "Fast neon space action around you: look at a target to lock on and fire, blast drones, armored " +
                          "shells, exploding chain-reaction cores and bosses, build a combo and trigger Overdrive slow-mo.",
            Tagline = "أكشن نيون: صوّب بنظرك وفجّر الرؤوس المتسلسلة",
            Icon = "bolt",
            Tint = new Color(0.42f, 0.16f, 0.62f),
            Requirements = new DemoRequirements { SixDof = Need.On, Passthrough = Need.Off, Hands = Need.On },
        };

        public override void BuildScene(string folder)
        {
            var unlit = DemoAssets.Unlit;
            // White: each target is colored with a property block.
            var orb = StereoBuilder.CreateMaterial("Target", unlit, Color.white, null, 1f, folder);
            var halo = StereoBuilder.CreateMaterial("Target Halo", unlit, Color.white, null, 1f, folder);
            DemoAssets.MakeAdditive(halo);

            var demo = new GameObject("CyberRush Demo").AddComponent<CyberRushDemo>();
            var serializedDemo = new SerializedObject(demo);
            serializedDemo.FindProperty("m_OrbMaterial").objectReferenceValue = orb;
            serializedDemo.FindProperty("m_HaloMaterial").objectReferenceValue = halo;
            serializedDemo.FindProperty("m_ImpactMaterial").objectReferenceValue = halo;
            serializedDemo.ApplyModifiedPropertiesWithoutUndo();

            var environment = DemoAssets.Environment();
            var grid = StereoBuilder.SaveAsset(DemoAssets.CreateGridTexture(), $"{folder}/Grid.asset");
            const float floorSize = 40f;
            DemoAssets.Floor(environment.transform,
                StereoBuilder.CreateMaterial("CyberRush Floor", unlit, Color.white, grid, floorSize / 0.5f, folder), floorSize);
        }
    }
}
