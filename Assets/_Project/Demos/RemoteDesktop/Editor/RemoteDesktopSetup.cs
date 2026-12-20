using CardboardXR.Demos;
using CardboardXR.Demos.RemoteDesktop;
using UnityEngine;

namespace ProjectBootstrap
{
    // Remote Desktop: its app library entry and its starter scene (see DemoSetup). The build adds the
    // entry and makes the scene once, then never overwrites either.
    class RemoteDesktopSetup : DemoSetup
    {
        public override string Name => "RemoteDesktop";

        public override DemoCatalog.Entry Entry => new()
        {
            Id = "remote-desktop",
            Title = "Remote Desktop",
            Description = "View a Windows desktop and optionally control its mouse over the local network.",
            Tagline = "View only by default; enable mouse control when ready",
            Icon = "desktop_windows",
            Tint = new Color(0.20f, 0.35f, 0.55f),
            Requirements = new DemoRequirements { SixDof = Need.Any, Passthrough = Need.Any, Hands = Need.Any },
        };

        public override void BuildScene(string folder)
        {
            new GameObject("RemoteDesktop Demo").AddComponent<RemoteDesktopDemo>();
        }
    }
}
