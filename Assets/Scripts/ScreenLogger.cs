using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Debug.Logの内容をスマホ画面上に表示するデバッグ用スクリプト。
/// 任意のGameObjectにアタッチするだけで動作する。
/// </summary>
public class ScreenLogger : MonoBehaviour
{
    [Tooltip("表示するログの最大行数")]
    public int MaxLines = 15;

    [Tooltip("フィルター文字列（空欄なら全ログ表示）")]
    public string Filter = "SidewalkSnapper";

    private Queue<string> logQueue = new Queue<string>();
    private GUIStyle style;

    void OnEnable()
    {
        Application.logMessageReceived += HandleLog;
    }

    void OnDisable()
    {
        Application.logMessageReceived -= HandleLog;
    }

    void HandleLog(string message, string stackTrace, LogType type)
    {
        if (!string.IsNullOrEmpty(Filter) && !message.Contains(Filter)) return;

        string prefix = type == LogType.Error   ? "<color=red>[E]</color> "
                      : type == LogType.Warning ? "<color=yellow>[W]</color> "
                      : "<color=white>[I]</color> ";

        logQueue.Enqueue(prefix + message);
        while (logQueue.Count > MaxLines)
            logQueue.Dequeue();
    }

    void OnGUI()
    {
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label)
            {
                fontSize  = 28,
                wordWrap  = true,
                richText  = true,
                alignment = TextAnchor.UpperLeft
            };
        }

        // 半透明の背景
        GUI.color = new Color(0, 0, 0, 0.6f);
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height * 0.4f), Texture2D.whiteTexture);
        GUI.color = Color.white;

        string text = string.Join("\n", logQueue);
        GUI.Label(new Rect(10, 10, Screen.width - 20, Screen.height * 0.4f), text, style);
    }
}
