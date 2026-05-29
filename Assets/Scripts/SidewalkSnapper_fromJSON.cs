using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// JSONから読み込んだ歩道データを使って経路点をスナップする。
/// Android実機対応版（UnityWebRequestで読み込み）
/// </summary>
public class SidewalkSnapper_fromJSON : MonoBehaviour
{
    [Header("設定")]
    [Tooltip("StreamingAssetsフォルダ内のJSONファイル名")]
    public string JsonFileName = "sidewalk_data.json";

    [Tooltip("この距離（メートル）以内の歩道にのみスナップする")]
    public float MaxSnapDistance = 10f;

    private List<List<Vector3>> sidewalkSegments = new List<List<Vector3>>();
    private bool isLoaded = false;

    void Start()
    {
        StartCoroutine(LoadSidewalkDataAsync());
    }

    IEnumerator LoadSidewalkDataAsync()
    {
        // AndroidではStreamingAssetsへのアクセスにUnityWebRequestが必要
        string path = Path.Combine(Application.streamingAssetsPath, JsonFileName);

        // Android/iOS は jar:file:// や http:// 形式になるため
        // UnityWebRequest を使って読み込む
        using (var request = UnityWebRequest.Get(path))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError($"[SidewalkSnapper] JSONが見つかりません: {path}\n{request.error}");
                yield break;
            }

            string json = request.downloadHandler.text;
            var root = JsonUtility.FromJson<SidewalkDataRoot>(json);

            if (root?.sidewalks == null)
            {
                Debug.LogError("[SidewalkSnapper] JSONの読み込みに失敗しました。");
                yield break;
            }

            sidewalkSegments.Clear();
            foreach (var line in root.sidewalks)
            {
                if (line.points == null || line.points.Count < 2) continue;
                var pts = new List<Vector3>();
                foreach (var p in line.points)
                    pts.Add(p.ToVector3());
                sidewalkSegments.Add(pts);
            }

            isLoaded = true;
            Debug.Log($"[SidewalkSnapper] 読み込み完了: {sidewalkSegments.Count}本 (エリア: {root.areaName})");
        }
    }

    /// <summary>
    /// 経路点リストを歩道上にスナップして返す。
    /// ARNavigationManager_snap から呼び出す。
    /// </summary>
    public List<Vector3> SnapRoutePoints(List<Vector3> routePoints)
    {
        if (!isLoaded || sidewalkSegments.Count == 0)
        {
            Debug.LogWarning("[SidewalkSnapper] データ未読み込みのためスナップをスキップします。");
            return routePoints;
        }

        var result = new List<Vector3>(routePoints.Count);
        int snappedCount = 0;
        int skippedCount = 0;

        foreach (var point in routePoints)
        {
            float dist;
            var snapped = SnapToNearestSidewalk(point, out dist);

            if (dist <= MaxSnapDistance)
            {
                result.Add(snapped);
                snappedCount++;
            }
            else
            {
                result.Add(point);
                skippedCount++;
            }
        }

        Debug.Log($"[SidewalkSnapper] スナップ完了: {snappedCount}点スナップ, {skippedCount}点スキップ");
        return result;
    }

    Vector3 SnapToNearestSidewalk(Vector3 point, out float nearestDist)
    {
        var bestPoint = point;
        nearestDist = float.MaxValue;

        foreach (var way in sidewalkSegments)
        {
            for (int i = 0; i < way.Count - 1; i++)
            {
                var closest = ClosestPointOnSegment(point, way[i], way[i + 1]);
                float dist = Vector3.Distance(point, closest);
                if (dist < nearestDist)
                {
                    nearestDist = dist;
                    bestPoint   = closest;
                }
            }
        }

        return bestPoint;
    }

    Vector3 ClosestPointOnSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        float len2 = ab.sqrMagnitude;
        if (len2 < 1e-6f) return a;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2);
        return a + t * ab;
    }
}
