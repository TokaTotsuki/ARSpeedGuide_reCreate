using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// JSONから読み込んだ歩道データ（緯度経度）を使って経路点をスナップする。
/// LatLng（緯度経度）空間でスナップ処理を行うため、
/// ARCoreとPLATEAUの座標系の違いを気にせず使える。
/// </summary>
public class SidewalkSnapper_fromJSON : MonoBehaviour
{
    [Header("設定")]
    public string JsonFileName   = "sidewalk_data.json";
    public float MaxSnapDistance = 10f; // メートル換算での最大スナップ距離

    [Header("スナップ対象タイプ")]
    [Tooltip("スナップに使用するタイプを指定。空欄なら全タイプ使用。")]
    public List<string> SnapTargetTypes = new List<string> { "sidewalk", "road_left", "road_right" };

    // 緯度経度で保持する歩道ラインリスト
    private List<List<LatLngPoint>> sidewalkSegments = new List<List<LatLngPoint>>();
    private bool isLoaded = false;

    // 緯度1度あたりのメートル（概算）
    private const double MetersPerDegreeLat = 111320.0;

    void Start()
    {
        StartCoroutine(LoadSidewalkDataAsync());
    }

    IEnumerator LoadSidewalkDataAsync()
    {
        string path = Path.Combine(Application.streamingAssetsPath, JsonFileName);

        using (var request = UnityWebRequest.Get(path))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError($"[SidewalkSnapper] JSONが見つかりません: {path}\n{request.error}");
                yield break;
            }

            var root = JsonUtility.FromJson<SidewalkDataRoot>(request.downloadHandler.text);
            if (root?.sidewalks == null)
            {
                Debug.LogError("[SidewalkSnapper] JSONの読み込みに失敗しました。");
                yield break;
            }

            sidewalkSegments.Clear();
            int skippedByType = 0;
            foreach (var line in root.sidewalks)
            {
                if (line.points == null || line.points.Count < 2) continue;

                // タイプフィルタリング: SnapTargetTypesが空でなければ対象タイプのみ使用
                if (SnapTargetTypes != null && SnapTargetTypes.Count > 0)
                {
                    if (!SnapTargetTypes.Contains(line.type))
                    {
                        skippedByType++;
                        continue;
                    }
                }

                sidewalkSegments.Add(line.points);
            }

            isLoaded = true;
            Debug.Log($"[SidewalkSnapper] 読み込み完了: {sidewalkSegments.Count}本を読み込み, {skippedByType}本をタイプフィルタでスキップ (エリア: {root.areaName})");
            Debug.Log($"[SidewalkSnapper] スナップ対象タイプ: {string.Join(", ", SnapTargetTypes)}");
        }
    }

    /// <summary>
    /// LatLngのリストを歩道上にスナップして返す。
    /// DrawRoute() に渡す前の routePath リストに対して呼び出す。
    /// </summary>
    public List<LatLng> SnapLatLngPoints(List<LatLng> routePoints)
    {
        if (!isLoaded || sidewalkSegments.Count == 0)
        {
            Debug.LogWarning("[SidewalkSnapper] データ未読み込みのためスナップをスキップします。");
            return routePoints;
        }

        var result = new List<LatLng>(routePoints.Count);
        int snappedCount = 0;
        int skippedCount = 0;

        foreach (var point in routePoints)
        {
            double dist;
            var snapped = SnapToNearestSidewalk(point.latitude, point.longitude, out dist);

            if (dist <= MaxSnapDistance)
            {
                result.Add(new LatLng { latitude = snapped.latitude, longitude = snapped.longitude });
                snappedCount++;
            }
            else
            {
                // 歩道が遠すぎる場合は元の点を維持
                result.Add(point);
                skippedCount++;
            }
        }

        Debug.Log($"[SidewalkSnapper] スナップ完了: {snappedCount}点スナップ, {skippedCount}点スキップ");
        return result;
    }

    /// <summary>
    /// 緯度経度の1点を最近傍の歩道線分上にスナップする
    /// </summary>
    LatLngPoint SnapToNearestSidewalk(double lat, double lng, out double nearestDistMeters)
    {
        var bestPoint = new LatLngPoint(lat, lng);
        nearestDistMeters = double.MaxValue;

        foreach (var way in sidewalkSegments)
        {
            for (int i = 0; i < way.Count - 1; i++)
            {
                var closest = ClosestPointOnSegmentLatLng(lat, lng, way[i], way[i + 1]);
                double dist = DistanceMeters(lat, lng, closest.latitude, closest.longitude);

                if (dist < nearestDistMeters)
                {
                    nearestDistMeters = dist;
                    bestPoint = closest;
                }
            }
        }

        return bestPoint;
    }

    /// <summary>
    /// 緯度経度の線分(a-b)上への最近傍点を返す
    /// </summary>
    LatLngPoint ClosestPointOnSegmentLatLng(
        double pLat, double pLng,
        LatLngPoint a, LatLngPoint b)
    {
        // 緯度経度を平面座標（メートル）に近似変換して計算
        double cosLat = System.Math.Cos(pLat * System.Math.PI / 180.0);
        double metersPerDegreeLng = MetersPerDegreeLat * cosLat;

        double px = pLng * metersPerDegreeLng;
        double py = pLat * MetersPerDegreeLat;

        double ax = a.longitude * metersPerDegreeLng;
        double ay = a.latitude  * MetersPerDegreeLat;
        double bx = b.longitude * metersPerDegreeLng;
        double by = b.latitude  * MetersPerDegreeLat;

        double abx = bx - ax, aby = by - ay;
        double len2 = abx * abx + aby * aby;

        if (len2 < 1e-10) return a;

        double t = System.Math.Max(0, System.Math.Min(1,
            ((px - ax) * abx + (py - ay) * aby) / len2));

        return new LatLngPoint(
            (ay + t * aby) / MetersPerDegreeLat,
            (ax + t * abx) / metersPerDegreeLng
        );
    }

    /// <summary>
    /// 2点間の距離をメートルで返す（Haversine近似）
    /// </summary>
    double DistanceMeters(double lat1, double lng1, double lat2, double lng2)
    {
        double cosLat  = System.Math.Cos(lat1 * System.Math.PI / 180.0);
        double dLat    = (lat2 - lat1) * MetersPerDegreeLat;
        double dLng    = (lng2 - lng1) * MetersPerDegreeLat * cosLat;
        return System.Math.Sqrt(dLat * dLat + dLng * dLng);
    }
}
