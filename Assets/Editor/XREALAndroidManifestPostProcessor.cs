#if UNITY_EDITOR && UNITY_ANDROID
using System.IO;
using System.Xml;
using UnityEditor.Android;
using UnityEngine;

/// <summary>
/// Android Gradle プロジェクト生成直後に AndroidManifest.xml へ位置情報権限
/// (ACCESS_FINE_LOCATION / ACCESS_COARSE_LOCATION / INTERNET) を安全に追記する。
/// XREAL SDK が生成する Activity / meta-data を一切上書きしない。
/// </summary>
public class XREALAndroidManifestPostProcessor : IPostGenerateGradleAndroidProject
{
    public int callbackOrder => 99;

    private static readonly string[] RequiredPermissions =
    {
        "android.permission.ACCESS_FINE_LOCATION",
        "android.permission.ACCESS_COARSE_LOCATION",
        "android.permission.CAMERA",
        "android.permission.INTERNET"
    };

    public void OnPostGenerateGradleAndroidProject(string basePath)
    {
        string manifestPath = Path.Combine(basePath, "src", "main", "AndroidManifest.xml");
        if (!File.Exists(manifestPath))
        {
            Debug.LogWarning($"[XREALManifest] AndroidManifest.xml not found at: {manifestPath}");
            return;
        }

        var doc = new XmlDocument();
        doc.Load(manifestPath);

        XmlElement manifestElem = doc.DocumentElement;
        if (manifestElem == null) return;

        const string androidNs = "http://schemas.android.com/apk/res/android";
        bool modified = false;

        foreach (string perm in RequiredPermissions)
        {
            bool exists = false;
            var nodes = manifestElem.GetElementsByTagName("uses-permission");
            foreach (XmlNode node in nodes)
            {
                if (node is XmlElement el && el.GetAttribute("name", androidNs) == perm)
                {
                    exists = true;
                    break;
                }
            }

            if (!exists)
            {
                XmlElement permElem = doc.CreateElement("uses-permission");
                permElem.SetAttribute("name", androidNs, perm);
                manifestElem.AppendChild(permElem);
                modified = true;
                Debug.Log($"[XREALManifest] Added permission: {perm}");
            }
        }

        if (modified)
        {
            doc.Save(manifestPath);
        }
    }
}
#endif
