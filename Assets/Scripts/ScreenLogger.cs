using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Debug.Logの内容をスマホ画面上に表示するデバッグ用スクリプト。
/// エラー/警告は常に表示。通常ログはFilterキーワードでフィルタリング。
/// </summary>
public class ScreenLogger : MonoBehaviour
{
    [Tooltip("表示するログの最大行数")]
    public int MaxLines = 20;

    [Tooltip("通常ログのフィルター文字列（カンマ区切りで複数指定可。空欄なら全ログ表示）")]
    public string Filter = "[Reroute],[ArrivalTime],[Speed],[Navigation],[Movement],[Route],[SidewalkSnap],[DrawRoute]";

    private Queue<string> logQueue = new Queue<string>();
    private GUIStyle style;
    private string[] _filterKeywords;

    void OnEnable()
    {
        ParseFilter();
        Application.logMessageReceived += HandleLog;
    }

    void OnDisable()
    {
        Application.logMessageReceived -= HandleLog;
    }

    private void ParseFilter()
    {
        if (string.IsNullOrEmpty(Filter))
        {
            _filterKeywords = null;
        }
        else
        {
            _filterKeywords = Filter.Split(',');
            for (int i = 0; i < _filterKeywords.Length; i++)
                _filterKeywords[i] = _filterKeywords[i].Trim();
        }
    }

    void HandleLog(string message, string stackTrace, LogType type)
    {
        // エラー・例外は出所を問わず必ず表示
        bool isError = (type == LogType.Error || type == LogType.Exception || type == LogType.Assert);

        if (!isError)
        {
            // 通常ログ・警告はフィルターで判定
            if (_filterKeywords != null && _filterKeywords.Length > 0)
            {
                bool matched = false;
                foreach (var kw in _filterKeywords)
                {
                    if (!string.IsNullOrEmpty(kw) && message.Contains(kw))
                    {
                        matched = true;
                        break;
                    }
                }
                if (!matched) return;
            }
        }

        string prefix = type == LogType.Error     ? "<color=red>[ERR]</color> "
                      : type == LogType.Exception ? "<color=red>[EXC]</color> "
                      : type == LogType.Warning   ? "<color=yellow>[WRN]</color> "
                      : "<color=white>[INF]</color> ";

        // メッセージが長い場合は末尾を省略
        string displayMsg = message.Length > 120 ? message.Substring(0, 120) + "..." : message;

        logQueue.Enqueue(prefix + displayMsg);
        while (logQueue.Count > MaxLines)
            logQueue.Dequeue();
    }

    void OnGUI()
    {
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label)
            {
                fontSize  = 26,
                wordWrap  = true,
                richText  = true,
                alignment = TextAnchor.UpperLeft
            };
        }

        // 半透明の背景
        GUI.color = new Color(0, 0, 0, 0.65f);
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height * 0.45f), Texture2D.whiteTexture);
        GUI.color = Color.white;

        string text = string.Join("\n", logQueue);
        GUI.Label(new Rect(10, 10, Screen.width - 20, Screen.height * 0.45f), text, style);
    }
}
