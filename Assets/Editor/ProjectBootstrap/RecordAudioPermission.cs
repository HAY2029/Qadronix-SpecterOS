using System.IO;
using System.Xml;
using UnityEditor.Android;

namespace ProjectBootstrap
{
    // Declares RECORD_AUDIO so AICommandController's Microphone.Start() has the permission on every
    // Android 13+ device, where a missing declaration fails or crashes on first use. The user is
    // still asked at runtime by Application.RequestUserAuthorization.
    class RecordAudioPermission : IPostGenerateGradleAndroidProject
    {
        const string k_AndroidNamespace = "http://schemas.android.com/apk/res/android";
        const string k_Permission = "android.permission.RECORD_AUDIO";

        public int callbackOrder => 1;

        // path is the generated unityLibrary module.
        public void OnPostGenerateGradleAndroidProject(string path)
        {
            var manifestPath = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            var document = new XmlDocument();
            document.Load(manifestPath);
            var manifest = document.DocumentElement;
            foreach (XmlElement permission in manifest.GetElementsByTagName("uses-permission"))
            {
                if (permission.GetAttribute("name", k_AndroidNamespace) == k_Permission)
                    return;
            }

            var element = document.CreateElement("uses-permission");
            element.SetAttribute("name", k_AndroidNamespace, k_Permission);
            manifest.PrependChild(element);
            document.Save(manifestPath);
        }
    }
}
