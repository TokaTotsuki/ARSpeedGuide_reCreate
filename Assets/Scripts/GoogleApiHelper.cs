// GoogleApiHelper.cs
using UnityEngine;
using UnityEngine.Networking;
using System;
using System.Threading.Tasks;
using System.Text;

/// <summary>
/// Google APIへの非同期リクエストを処理する静的ヘルパークラス。
/// </summary>
public static class GoogleApiHelper
{
    // API キーの取得優先順位:
    // 1. PlayerPrefs (エディタ/Android で共通) - ユーザーが設定可能
    // 2. 環境変数 (エディタのみ - ビルド時注入用)
    // 3. Resources/apikey.txt (ビルド時に埋め込み可能)

    private const string PREFS_KEY = "ARSPEEDGUIDE_API_KEY";

    public static void SetApiKeyInPlayerPrefs(string apiKey)
    {
        PlayerPrefs.SetString(PREFS_KEY, apiKey ?? "");
        PlayerPrefs.Save();
        Debug.Log("[GoogleApiHelper] API key saved to PlayerPrefs: " + (apiKey.Length > 10 ? apiKey.Substring(0, 10) + "..." : "***"));
    }

    /// <summary>
    /// デバッグ用: 現在の API キー設定状態を確認
    /// </summary>
    public static void DebugCheckApiKey()
    {
        Debug.Log("[GoogleApiHelper] ===== API Key Debug Info =====");
        
        string playerPrefsKey = PlayerPrefs.GetString(PREFS_KEY, "");
        Debug.Log("[GoogleApiHelper] PlayerPrefs: " + (string.IsNullOrEmpty(playerPrefsKey) ? "(empty)" : playerPrefsKey.Substring(0, Mathf.Min(10, playerPrefsKey.Length)) + "..."));
        
        string envKey = Environment.GetEnvironmentVariable("ARSPEEDGUIDE_API_KEY") ?? "";
        Debug.Log("[GoogleApiHelper] Environment: " + (string.IsNullOrEmpty(envKey) ? "(empty)" : envKey.Substring(0, Mathf.Min(10, envKey.Length)) + "..."));
        
        try
        {
            var configAsset = Resources.Load<TextAsset>("ApiKeyConfig");
            Debug.Log("[GoogleApiHelper] Resources/ApiKeyConfig.txt: " + (configAsset == null ? "(not found)" : (configAsset.text.Trim().Length > 0 ? configAsset.text.Trim().Substring(0, Mathf.Min(10, configAsset.text.Length)) + "..." : "(empty)")));
        }
        catch (System.Exception ex)
        {
            Debug.Log("[GoogleApiHelper] Resources/ApiKeyConfig.txt: Error - " + ex.Message);
        }
        
        Debug.Log("[GoogleApiHelper] Current Key Source: " + (GetApiKey() == playerPrefsKey && !string.IsNullOrEmpty(playerPrefsKey) ? "PlayerPrefs" : 
                                                             (GetApiKey() == envKey && !string.IsNullOrEmpty(envKey) ? "Environment" : "Resources or None")));
        Debug.Log("[GoogleApiHelper] =============================");
    }

    private static string GetApiKey()
    {
        // 優先順位 1: PlayerPrefs (エディタ/Android 共通、最優先)
        string key = PlayerPrefs.GetString(PREFS_KEY, "");
        if (!string.IsNullOrEmpty(key))
        {
            Debug.Log("[GoogleApiHelper] API key loaded from PlayerPrefs: " + (key.Length > 5 ? key.Substring(0, 5) + "..." : "***"));
            return key;
        }

        Debug.Log("[GoogleApiHelper] No API key in PlayerPrefs. Trying environment variable...");

        // 優先順位 2: 環境変数 (エディタのみ、CI/CD 環境用)
        key = Environment.GetEnvironmentVariable("ARSPEEDGUIDE_API_KEY");
        if (!string.IsNullOrEmpty(key))
        {
            Debug.Log("[GoogleApiHelper] API key loaded from environment variable.");
            return key;
        }

        Debug.Log("[GoogleApiHelper] No environment variable. Trying Resources config...");

        // 優先順位 3: Resources フォルダの設定ファイル
        try
        {
            var configAsset = Resources.Load<TextAsset>("ApiKeyConfig");
            if (configAsset != null)
            {
                key = configAsset.text.Trim();
                if (!string.IsNullOrEmpty(key))
                {
                    Debug.Log("[GoogleApiHelper] API key loaded from Resources/ApiKeyConfig.txt: " + (key.Length > 5 ? key.Substring(0, 5) + "..." : "***"));
                    return key;
                }
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[GoogleApiHelper] Failed to load Resources config: " + ex.Message);
        }

        Debug.LogError("[GoogleApiHelper] No API key found in any source!");
        return "";
    }

    /// <summary>
    /// [旧API用] 指定されたベースURLにAPIキーを付加し、GETリクエストを送信します。
    /// </summary>
    public static async Task<string> SendGetRequest(string baseUrl)
    {
        var apiKey = GetApiKey();
        if (string.IsNullOrEmpty(apiKey))
        {
            Debug.LogError("[GoogleApiHelper] API key not configured.\n" +
                "Options:\n" +
                "1. (Android/Editor) Call SetApiKeyInPlayerPrefs() or use Tools → ARSpeedGuide → Set Google API Key\n" +
                "2. (Editor) Set environment variable ARSPEEDGUIDE_API_KEY\n" +
                "3. (Android) Place API key in Assets/Resources/ApiKeyConfig.txt");
            return null;
        }

        string url = $"{baseUrl}&key={apiKey}";
        using (UnityWebRequest webRequest = UnityWebRequest.Get(url))
        {
            var operation = webRequest.SendWebRequest();
            while (!operation.isDone)
            {
                await Task.Yield();
            }

            if (webRequest.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError($"[API GET Error] URL: {webRequest.url} - Error: {webRequest.error}\nResponse: {webRequest.downloadHandler.text}");
                return null;
            }
            else
            {
                return webRequest.downloadHandler.text;
            }
        }
    }

    /// <summary>
    /// [新API用] 指定されたURLにPOSTリクエストを送信します。
    /// </summary>
    /// <param name="url">APIのエンドポイントURL</param>
    /// <param name="jsonRequestBody">POSTするJSON形式の文字列</param>
    /// <param name="fieldMask">レスポンスに含めるフィールドを指定するマスク</param>
    /// <returns>成功した場合はJSONレスポンス文字列、失敗した場合はnull</returns>
    public static async Task<string> SendPostRequest(string url, string jsonRequestBody, string fieldMask)
    {
        var apiKey = GetApiKey();
        if (string.IsNullOrEmpty(apiKey))
        {
            Debug.LogError("[GoogleApiHelper] API key not configured.\n" +
                "Options:\n" +
                "1. (Android/Editor) Call SetApiKeyInPlayerPrefs() or use Tools → ARSpeedGuide → Set Google API Key\n" +
                "2. (Editor) Set environment variable ARSPEEDGUIDE_API_KEY\n" +
                "3. (Android) Place API key in Assets/Resources/ApiKeyConfig.txt");
            return null;
        }

        Debug.Log("[GoogleApiHelper] Sending POST request to: " + url);
        Debug.Log("[GoogleApiHelper] Using API Key: " + (apiKey.Length > 10 ? apiKey.Substring(0, 10) + "..." : "***"));
        Debug.Log("[GoogleApiHelper] Field Mask: " + fieldMask);

        using (UnityWebRequest webRequest = new UnityWebRequest(url, "POST"))
        {
            byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonRequestBody);
            webRequest.uploadHandler = new UploadHandlerRaw(bodyRaw);
            webRequest.downloadHandler = new DownloadHandlerBuffer();

            // 新しいAPI用のヘッダー設定
            webRequest.SetRequestHeader("Content-Type", "application/json");
            webRequest.SetRequestHeader("X-Goog-Api-Key", apiKey);
            webRequest.SetRequestHeader("X-Goog-FieldMask", fieldMask);

            Debug.Log($"[API POST Request] URL: {url}\nBody: {jsonRequestBody}");

            var operation = webRequest.SendWebRequest();
            while (!operation.isDone)
            {
                await Task.Yield();
            }

            if (webRequest.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError($"[API POST Error] URL: {url} - Error: {webRequest.error}\nResponse: {webRequest.downloadHandler.text}");
                return null;
            }
            else
            {
                Debug.Log($"[API POST Response] {webRequest.downloadHandler.text}");
                return webRequest.downloadHandler.text;
            }
        }
    }
}