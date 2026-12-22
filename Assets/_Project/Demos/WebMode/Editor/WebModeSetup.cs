using CardboardXR.Demos;
using UnityEngine;

namespace ProjectBootstrap
{
    // Web Mode: its app library entry and its starter scene (see DemoSetup). The build adds the
    // entry and makes the scene once, then never overwrites either.
    class WebModeSetup : DemoSetup
    {
        public override string Name => "WebMode";
        public override int Order => 6;

        public override DemoCatalog.Entry Entry => new()
        {
            Id = "web-mode",
            Title = "وضع الويب",
            Description = "Floating web browser with an address bar and keyboard input, quick Google and EasyEDA favorites, " +
                          "and open in the system browser or on the paired Windows PC.",
            Tagline = "متصفح عائم مع مفضلة Google وEasyEDA",
            Icon = "explore",
            Tint = new Color(0.13f, 0.52f, 0.47f),
            Requirements = new DemoRequirements { SixDof = Need.Any, Passthrough = Need.Any, Hands = Need.Any },
        };

        public override void BuildScene(string folder)
        {
            new GameObject("Web Mode Demo").AddComponent<WebModeDemo>();
        }
    }
}
