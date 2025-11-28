using UnityEditor;
using UnityEngine;

public class PlayerPrefsDebugger
{
    [MenuItem("Tools/ARSpeedGuide/Debug - Check API Key in PlayerPrefs")]
    public static void DebugPlayerPrefs()
    {
        string apiKey = PlayerPrefs.GetString("ARSPEEDGUIDE_API_KEY", "(not set)");
        Debug.Log("=== PlayerPrefs Debug ===");
        Debug.Log("ARSPEEDGUIDE_API_KEY value: " + apiKey);
        Debug.Log("ARSPEEDGUIDE_API_KEY length: " + apiKey.Length);
        Debug.Log("Is empty: " + string.IsNullOrEmpty(apiKey));
        Debug.Log("========================");
    }

    [MenuItem("Tools/ARSpeedGuide/Debug - Check GoogleApiHelper Status")]
    public static void DebugGoogleApiHelper()
    {
        Debug.Log("Calling GoogleApiHelper.DebugCheckApiKey()...");
        GoogleApiHelper.DebugCheckApiKey();
    }

    [MenuItem("Tools/ARSpeedGuide/Debug - Clear PlayerPrefs")]
    public static void ClearPlayerPrefs()
    {
        PlayerPrefs.DeleteKey("ARSPEEDGUIDE_API_KEY");
        PlayerPrefs.Save();
        Debug.Log("PlayerPrefs ARSPEEDGUIDE_API_KEY cleared.");
    }
}
