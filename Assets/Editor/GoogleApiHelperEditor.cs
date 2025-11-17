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
        apiKey = EditorPrefs.GetString("ARSPEEDGUIDE_API_KEY", "");
    }

    private void OnGUI()
    {
        GUILayout.Label("ARSPEEDGUIDE API Key (Editor only)", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Set your Google API key for editor testing only. Do not commit keys to source control.", MessageType.Warning);

        EditorGUI.BeginChangeCheck();
        apiKey = EditorGUILayout.TextField("API Key", apiKey);
        if (EditorGUI.EndChangeCheck())
        {
            // allow live edits but don't persist until user presses Save
        }

        EditorGUILayout.Space();
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Save to EditorPrefs"))
        {
            EditorPrefs.SetString("ARSPEEDGUIDE_API_KEY", apiKey ?? string.Empty);
            Debug.Log("ARSPEEDGUIDE: API key saved to EditorPrefs (editor-only).");
        }

        if (GUILayout.Button("Clear EditorPrefs"))
        {
            EditorPrefs.DeleteKey("ARSPEEDGUIDE_API_KEY");
            apiKey = string.Empty;
            Debug.Log("ARSPEEDGUIDE: EditorPrefs API key cleared.");
        }
        EditorGUILayout.EndHorizontal();

        if (GUILayout.Button("Copy from Environment Variable"))
        {
            var env = Environment.GetEnvironmentVariable("ARSPEEDGUIDE_API_KEY");
            if (!string.IsNullOrEmpty(env))
            {
                apiKey = env;
                EditorPrefs.SetString("ARSPEEDGUIDE_API_KEY", apiKey);
                Debug.Log("ARSPEEDGUIDE: Copied API key from environment and saved to EditorPrefs.");
            }
            else
            {
                Debug.LogWarning("ARSPEEDGUIDE: Environment variable ARSPEEDGUIDE_API_KEY not found.");
            }
        }

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox("Reminder: Remove any real keys before creating commits or pushing to remotes. Use CI secrets for builds.", MessageType.Info);
    }
}
