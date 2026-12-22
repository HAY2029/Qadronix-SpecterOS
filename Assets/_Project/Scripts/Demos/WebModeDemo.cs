using CardboardXR.Hands;
using CardboardXR.Stereo;
using UnityEngine;

namespace CardboardXR.Demos
{
    // Web Mode: the app library's web app. On enter it puts the floating spatial browser into web
    // mode (favorites for Google search and the EasyEDA editor, web-style address handling) and
    // opens it in front of the user through WindowDeck; minimize and close keep their usual Dock
    // behavior. On leave it restores the browser's normal home page and hides it. Logs [WebMode].
    public class WebModeDemo : Demo
    {
        CoreServices m_Core;

        public override void OnDemoEnter(CoreServices core)
        {
            m_Core = core;
            core.Placer.ObjectPrefab = null;
            var browser = core.Browser;
            if (browser == null)
            {
                Debug.LogWarning("[WebMode] The spatial browser is not available");
                return;
            }
            browser.SetWebMode(true);
            WindowDeck.Open(WindowRegistry.BrowserId);
            browser.RecenterWindow();
            Debug.Log("[WebMode] Ready: browser opened in web mode");
        }

        public override void OnDemoExit(CoreServices core)
        {
            var browser = core != null ? core.Browser : null;
            if (browser != null)
            {
                browser.SetWebMode(false);
                browser.Close();
            }
            m_Core = null;
            Debug.Log("[WebMode] Leaving");
        }
    }
}
