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
        public override int Order => 5;

        public override DemoCatalog.Entry Entry => new()
        {
            Id = "remote-desktop",
            Title = "الحاسوب / ويندوز",
            Description = "View and control a Windows PC over the local network: video on port 7890, mouse and keyboard control on 7891, found automatically on the LAN.",
            Tagline = "شاشة الحاسوب مع الماوس والاختصارات عبر الشبكة",
            Icon = "desktop_windows",
            Tint = new Color(0.20f, 0.35f, 0.55f),
            Requirements = new DemoRequirements { SixDof = Need.On, Passthrough = Need.Any, Hands = Need.On },
        };

        public override void BuildScene(string folder)
        {
            new GameObject("RemoteDesktop Demo").AddComponent<RemoteDesktopDemo>();
        }
    }
}
