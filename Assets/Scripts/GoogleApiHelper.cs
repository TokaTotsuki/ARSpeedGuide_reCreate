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
    // API キーは環境変数 `ARSPEEDGUIDE_API_KEY` から取得します。
    // (エディタ実行時のみ) EditorPrefs に設定しておくこともできます。

    private static string GetApiKey()
    {
        // まず環境変数を確認
        string key = Environment.GetEnvironmentVariable("ARSPEEDGUIDE_API_KEY");
#if UNITY_EDITOR
        if (string.IsNullOrEmpty(key))
        {
            try
            {
                key = UnityEditor.EditorPrefs.GetString("ARSPEEDGUIDE_API_KEY", "");
            }
            catch { }
        }
#endif
        return key;
    }

    /// <summary>
    /// [旧API用] 指定されたベースURLにAPIキーを付加し、GETリクエストを送信します。
    /// </summary>
    public static async Task<string> SendGetRequest(string baseUrl)
    {
        var apiKey = GetApiKey();
        if (string.IsNullOrEmpty(apiKey))
        {
            Debug.LogError("[GoogleApiHelper] API key not configured. Set ARSPEEDGUIDE_API_KEY environment variable or EditorPrefs.");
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
            Debug.LogError("[GoogleApiHelper] API key not configured. Set ARSPEEDGUIDE_API_KEY environment variable or EditorPrefs.");
            return null;
        }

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