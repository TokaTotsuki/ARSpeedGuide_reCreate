using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Simple Editor window to set the ARSpeedGuide Google API key into EditorPrefs.
/// This is for editor convenience only — do NOT commit keys to source control.
/// </summary>
public class GoogleApiHelperEditor : EditorWindow
{
    private string apiKey = string.Empty;

    [MenuItem("Tools/ARSpeedGuide/Set Google API Key...")]
    public static void ShowWindow()
    {
        GetWindow<GoogleApiHelperEditor>("ARSPEEDGUIDE API Key");
    }

    private void OnEnable()
    {
        apiKey = PlayerPrefs.GetString("ARSPEEDGUIDE_API_KEY", "");
    }

    private void OnGUI()
    {
        GUILayout.Label("ARSPEEDGUIDE API Key (Editor & Android)", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Set your Google API key. This is saved to PlayerPrefs and works on both Editor and Android builds.", MessageType.Warning);

        EditorGUI.BeginChangeCheck();
        apiKey = EditorGUILayout.TextField("API Key", apiKey);
        if (EditorGUI.EndChangeCheck())
        {
            // allow live edits but don't persist until user presses Save
        }

        EditorGUILayout.Space();
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Save to PlayerPrefs"))
        {
            PlayerPrefs.SetString("ARSPEEDGUIDE_API_KEY", apiKey ?? string.Empty);
            PlayerPrefs.Save();
            Debug.Log("ARSPEEDGUIDE: API key saved to PlayerPrefs (works on Editor & Android).");
        }

        if (GUILayout.Button("Clear PlayerPrefs"))
        {
            PlayerPrefs.DeleteKey("ARSPEEDGUIDE_API_KEY");
            apiKey = string.Empty;
            Debug.Log("ARSPEEDGUIDE: PlayerPrefs API key cleared.");
        }
        EditorGUILayout.EndHorizontal();

        if (GUILayout.Button("Copy from Environment Variable"))
        {
            var env = Environment.GetEnvironmentVariable("ARSPEEDGUIDE_API_KEY");
            if (!string.IsNullOrEmpty(env))
            {
                apiKey = env;
                PlayerPrefs.SetString("ARSPEEDGUIDE_API_KEY", apiKey);
                PlayerPrefs.Save();
                Debug.Log("ARSPEEDGUIDE: Copied API key from environment and saved to PlayerPrefs.");
            }
            else
            {
                Debug.LogWarning("ARSPEEDGUIDE: Environment variable ARSPEEDGUIDE_API_KEY not found.");
            }
        }

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox("For Android APK: API key is read from PlayerPrefs (if set in editor) or from Assets/Resources/ApiKeyConfig.txt (if present).", MessageType.Info);
    }
}
