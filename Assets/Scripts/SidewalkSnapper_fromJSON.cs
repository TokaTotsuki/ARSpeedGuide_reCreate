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
    [Tooltip("読み込むJSONファイル名のリスト")]
    public List<string> JsonFileNames = new List<string> { "sidewalk_data.json", "sidewalk_hosei-u_laneCenter.json" };
    public float MaxSnapDistance = 10f; // メートル換算での最大スナップ距離

    [Header("スナップ対象タイプ")]
    [Tooltip("スナップに使用するタイプを指定。空欄なら全タイプ使用。")]
    public List<string> SnapTargetTypes = new List<string> { "sidewalk", "road_left", "road_right" };

    // 緯度経度で保持する歩道ラインリスト
    private List<List<LatLngPoint>> sidewalkSegments     = new List<List<LatLngPoint>>(); // 全スナップ対象
    private List<List<LatLngPoint>> sidewalkOnlySegments = new List<List<LatLngPoint>>(); // sidewalk タイプのみ（優先スナップ用）
    private List<List<LatLngPoint>> intersectionRoadwaySegments = new List<List<LatLngPoint>>();
    private List<List<LatLngPoint>> laneCenterSegments   = new List<List<LatLngPoint>>(); // 車線中心線（横断検知用）

    private bool isLoaded = false;

    // 緯度1度あたりのメートル（概算）
    private const double MetersPerDegreeLat = 111320.0;

    void Start()
    {
        StartCoroutine(LoadSidewalkDataAsync());
    }

    IEnumerator LoadSidewalkDataAsync()
    {
        sidewalkSegments.Clear();
        sidewalkOnlySegments.Clear();
        intersectionRoadwaySegments.Clear();
        laneCenterSegments.Clear();

        int totalLoaded = 0;
        int totalSkipped = 0;

        foreach (string fileName in JsonFileNames)
        {
            if (string.IsNullOrEmpty(fileName)) continue;

            string path = Path.Combine(Application.streamingAssetsPath, fileName);
            using (var request = UnityWebRequest.Get(path))
            {
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[SidewalkSnapper] JSONが見つかりません/読み込み失敗: {path}\n{request.error}");
                    continue;
                }

                var root = JsonUtility.FromJson<SidewalkDataRoot>(request.downloadHandler.text);
                if (root?.sidewalks == null)
                {
                    Debug.LogWarning($"[SidewalkSnapper] JSONの解析に失敗しました: {fileName}");
                    continue;
                }

                int skippedByType = 0;
                foreach (var line in root.sidewalks)
                {
                    if (line.points == null || line.points.Count < 2) continue;

                    if (line.type == "crosswalk" || line.type == "crosswalk_edge")
                    {
                        intersectionRoadwaySegments.Add(line.points);
                    }

                    if (line.type == "lane_center")
                    {
                        laneCenterSegments.Add(line.points);
                    }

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

                    // 歩道中心線（sidewalk タイプ）は優先スナップ用リストにも追加
                    if (line.type == "sidewalk")
                        sidewalkOnlySegments.Add(line.points);
                }

                totalLoaded++;
                totalSkipped += skippedByType;
                Debug.Log($"[SidewalkSnapper] ロード成功: {fileName} (エリア: {root.areaName})");
            }
        }

        if (totalLoaded > 0)
        {
            isLoaded = true;
            Debug.Log($"[SidewalkSnapper] 全読み込み完了: {sidewalkSegments.Count}本(歩道等 うち sidewalk:{sidewalkOnlySegments.Count}本), 横断検知用(crosswalk_edge): {intersectionRoadwaySegments.Count}本, 車線中心線(lane_center): {laneCenterSegments.Count}本, {totalSkipped}本スキップ");
            Debug.Log($"[SidewalkSnapper] スナップ対象タイプ: {string.Join(", ", SnapTargetTypes)}");
        }
        else
        {
            Debug.LogError("[SidewalkSnapper] 有効なJSONファイルが1つも読み込めませんでした。");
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
                result.Add(new LatLng
                {
                    latitude  = snapped.latitude,
                    longitude = snapped.longitude,
                    altitude  = snapped.altitude
                });
                snappedCount++;
            }
            else
            {
                // 歩道が遠すぎる場合でも、最寄り線分に標高データがあれば標高だけ補間値を引き継ぐ
                result.Add(new LatLng
                {
                    latitude  = point.latitude,
                    longitude = point.longitude,
                    altitude  = snapped.altitude != 0.0 ? snapped.altitude : point.altitude
                });
                skippedCount++;
            }
        }

        Debug.Log($"[SidewalkSnapper] スナップ完了: {snappedCount}点スナップ, {skippedCount}点スキップ");
        return result;
    }

    /// <summary>
    /// 緯度経度の1点を最近傍の歩道線分上にスナップする。
    /// sidewalk タイプが MaxSnapDistance 以内にあれば優先して採用し、
    /// sidewalk が範囲外の場合のみ road_left / road_right 等にフォールバックする。
    /// </summary>
    LatLngPoint SnapToNearestSidewalk(double lat, double lng, out double nearestDistMeters)
    {
        // ① sidewalk 専用リストで最近傍を探す
        double sidewalkDist = double.MaxValue;
        var sidewalkBest = new LatLngPoint(lat, lng);
        foreach (var way in sidewalkOnlySegments)
        {
            for (int i = 0; i < way.Count - 1; i++)
            {
                var closest = ClosestPointOnSegmentLatLng(lat, lng, way[i], way[i + 1]);
                double dist = DistanceMeters(lat, lng, closest.latitude, closest.longitude);
                if (dist < sidewalkDist)
                {
                    sidewalkDist = dist;
                    sidewalkBest = closest;
                }
            }
        }

        // sidewalk が MaxSnapDistance 以内なら問答無用で採用（road_left/road_right を無視）
        if (sidewalkDist <= MaxSnapDistance)
        {
            nearestDistMeters = sidewalkDist;
            return sidewalkBest;
        }

        // ② sidewalk が遠い場合のみ、全スナップ対象リスト（road_left/road_right 含む）から探す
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
    /// 緯度経度の線分(a-b)上への最近傍点を返す（標高 altitude も内分比 t で線形補間）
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

        double interpAlt;
        if (a.altitude != 0.0 && b.altitude != 0.0)
            interpAlt = a.altitude + t * (b.altitude - a.altitude);
        else if (a.altitude != 0.0)
            interpAlt = a.altitude;
        else
            interpAlt = b.altitude;

        return new LatLngPoint(
            (ay + t * aby) / MetersPerDegreeLat,
            (ax + t * abx) / metersPerDegreeLng,
            interpAlt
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

    /// <summary>
    /// 指定した緯度経度から最寄りの交差点車道境界（横断歩道領域）までの距離（メートル）を返す
    /// </summary>
    public double GetDistanceToNearestCrosswalk(double lat, double lng)
    {
        if (!isLoaded || intersectionRoadwaySegments.Count == 0) return double.MaxValue;

        double nearestDistMeters = double.MaxValue;
        foreach (var way in intersectionRoadwaySegments)
        {
            for (int i = 0; i < way.Count - 1; i++)
            {
                var closest = ClosestPointOnSegmentLatLng(lat, lng, way[i], way[i + 1]);
                double dist = DistanceMeters(lat, lng, closest.latitude, closest.longitude);
                if (dist < nearestDistMeters)
                {
                    nearestDistMeters = dist;
                }
            }
        }
        return nearestDistMeters;
    }

    /// <summary>
    /// 指定した経路線分が交差点車道境界（または横断歩道）と実際に交差するかどうかをチェックし、
    /// 交差する場合は線分始点から交差地点までの距離（メートル）を返す。
    /// 交差しない場合は double.MaxValue を返す。
    /// これにより、道路を横断せず歩道を曲がるだけの交差点では反応しなくなる（案A）。
    /// </summary>
    public double GetDistanceToRouteIntersectionCrossing(
        double lat1, double lng1,   // 経路線分の始点
        double lat2, double lng2)   // 経路線分の終点
    {
        if (!isLoaded || intersectionRoadwaySegments.Count == 0) return double.MaxValue;

        double cosLat = System.Math.Cos(lat1 * System.Math.PI / 180.0);
        double mPerDegLng = MetersPerDegreeLat * cosLat;

        // 経路線分をメートル座標に変換
        double p1x = lng1 * mPerDegLng, p1y = lat1 * MetersPerDegreeLat;
        double p2x = lng2 * mPerDegLng, p2y = lat2 * MetersPerDegreeLat;
        double routeLen = System.Math.Sqrt((p2x - p1x) * (p2x - p1x) + (p2y - p1y) * (p2y - p1y));

        double nearestT = double.MaxValue;

        foreach (var way in intersectionRoadwaySegments)
        {
            for (int i = 0; i < way.Count - 1; i++)
            {
                // 横断歩道/境界線セグメントをメートル座標に変換
                double q1x = way[i].longitude     * mPerDegLng, q1y = way[i].latitude     * MetersPerDegreeLat;
                double q2x = way[i + 1].longitude * mPerDegLng, q2y = way[i + 1].latitude * MetersPerDegreeLat;

                // パラメトリック交差判定
                double dx_r = p2x - p1x, dy_r = p2y - p1y;
                double dx_c = q2x - q1x, dy_c = q2y - q1y;
                double denom = dx_r * dy_c - dy_r * dx_c;

                if (System.Math.Abs(denom) < 1e-10) continue; // 平行

                double t = ((q1x - p1x) * dy_c - (q1y - p1y) * dx_c) / denom;
                double u = ((q1x - p1x) * dy_r - (q1y - p1y) * dx_r) / denom;

                // 両線分の範囲内で実際に交差する場合のみ有効
                if (t >= 0.0 && t <= 1.0 && u >= 0.0 && u <= 1.0)
                {
                    if (t < nearestT) nearestT = t;
                }
            }
        }

        if (nearestT == double.MaxValue) return double.MaxValue;
        return nearestT * routeLen;
    }

    /// <summary>
    /// 後方互換性維持のためのエイリアス
    /// </summary>
    public double GetDistanceToRouteCrosswalkIntersection(double lat1, double lng1, double lat2, double lng2)
        => GetDistanceToRouteIntersectionCrossing(lat1, lng1, lat2, lng2);

    /// <summary>
    /// 指定した経路線分が crosswalk_edge と交差する場合、
    /// 2番目（奥側=渡り終わり側）の交差地点までの距離（メートル）を返す。
    /// 2番目の交差がない場合は double.MaxValue を返す。
    /// </summary>
    public double GetDistanceToSecondIntersectionCrossing(
        double lat1, double lng1,
        double lat2, double lng2)
    {
        if (!isLoaded || intersectionRoadwaySegments.Count == 0) return double.MaxValue;

        double cosLat = System.Math.Cos(lat1 * System.Math.PI / 180.0);
        double mPerDegLng = MetersPerDegreeLat * cosLat;

        double p1x = lng1 * mPerDegLng, p1y = lat1 * MetersPerDegreeLat;
        double p2x = lng2 * mPerDegLng, p2y = lat2 * MetersPerDegreeLat;
        double routeLen = System.Math.Sqrt((p2x - p1x) * (p2x - p1x) + (p2y - p1y) * (p2y - p1y));

        // 全交差の t 値を収集
        var allT = new List<double>();

        foreach (var way in intersectionRoadwaySegments)
        {
            for (int i = 0; i < way.Count - 1; i++)
            {
                double q1x = way[i].longitude     * mPerDegLng, q1y = way[i].latitude     * MetersPerDegreeLat;
                double q2x = way[i + 1].longitude * mPerDegLng, q2y = way[i + 1].latitude * MetersPerDegreeLat;

                double dx_r = p2x - p1x, dy_r = p2y - p1y;
                double dx_c = q2x - q1x, dy_c = q2y - q1y;
                double denom = dx_r * dy_c - dy_r * dx_c;

                if (System.Math.Abs(denom) < 1e-10) continue;

                double t = ((q1x - p1x) * dy_c - (q1y - p1y) * dx_c) / denom;
                double u = ((q1x - p1x) * dy_r - (q1y - p1y) * dx_r) / denom;

                if (t >= 0.0 && t <= 1.0 && u >= 0.0 && u <= 1.0)
                {
                    allT.Add(t);
                }
            }
        }

        if (allT.Count < 2) return double.MaxValue;

        allT.Sort();
        // 2番目の交差（奥側）を返す
        return allT[1] * routeLen;
    }

    /// <summary>
    /// 読み込んだ交差点車道境界（横断検知用）のラインリストを取得する
    /// </summary>
    public List<List<LatLngPoint>> GetCrosswalkSegments()
    {
        return intersectionRoadwaySegments;
    }

    /// <summary>
    /// 車線中心線（lane_center）データが読み込み済みかどうか
    /// </summary>
    public bool HasLaneCenterData => isLoaded && laneCenterSegments.Count > 0;

    /// <summary>
    /// 指定した経路線分が lane_center と交差する場合、
    /// 最初の交差地点までの距離（メートル）を返す。
    /// 交差がない場合は double.MaxValue を返す。
    /// </summary>
    public double GetDistanceToRouteLaneCenterCrossing(
        double lat1, double lng1,
        double lat2, double lng2)
    {
        if (!isLoaded || laneCenterSegments.Count == 0) return double.MaxValue;

        double cosLat = System.Math.Cos(lat1 * System.Math.PI / 180.0);
        double mPerDegLng = MetersPerDegreeLat * cosLat;

        double p1x = lng1 * mPerDegLng, p1y = lat1 * MetersPerDegreeLat;
        double p2x = lng2 * mPerDegLng, p2y = lat2 * MetersPerDegreeLat;
        double routeLen = System.Math.Sqrt((p2x - p1x) * (p2x - p1x) + (p2y - p1y) * (p2y - p1y));
        if (routeLen < 1e-6) return double.MaxValue;

        double nearestT = double.MaxValue;

        foreach (var way in laneCenterSegments)
        {
            for (int i = 0; i < way.Count - 1; i++)
            {
                double q1x = way[i].longitude     * mPerDegLng, q1y = way[i].latitude     * MetersPerDegreeLat;
                double q2x = way[i + 1].longitude * mPerDegLng, q2y = way[i + 1].latitude * MetersPerDegreeLat;

                double dx_r = p2x - p1x, dy_r = p2y - p1y;
                double dx_c = q2x - q1x, dy_c = q2y - q1y;
                double denom = dx_r * dy_c - dy_r * dx_c;

                if (System.Math.Abs(denom) < 1e-10) continue;

                double t = ((q1x - p1x) * dy_c - (q1y - p1y) * dx_c) / denom;
                double u = ((q1x - p1x) * dy_r - (q1y - p1y) * dx_r) / denom;

                if (t >= 0.0 && t <= 1.0 && u >= 0.0 && u <= 1.0)
                {
                    if (t < nearestT) nearestT = t;
                }
            }
        }

        return nearestT == double.MaxValue ? double.MaxValue : nearestT * routeLen;
    }

    /// <summary>
    /// 指定した経路線分上の全 lane_center 交差距離のソート済みリストを返す。
    /// 横断区間の開始（最初）・終了（最後）の判別に使用する。
    /// </summary>
    public List<double> GetAllLaneCenterCrossingsOnSegment(
        double lat1, double lng1,
        double lat2, double lng2)
    {
        var results = new List<double>();
        if (!isLoaded || laneCenterSegments.Count == 0) return results;

        double cosLat = System.Math.Cos(lat1 * System.Math.PI / 180.0);
        double mPerDegLng = MetersPerDegreeLat * cosLat;

        double p1x = lng1 * mPerDegLng, p1y = lat1 * MetersPerDegreeLat;
        double p2x = lng2 * mPerDegLng, p2y = lat2 * MetersPerDegreeLat;
        double routeLen = System.Math.Sqrt((p2x - p1x) * (p2x - p1x) + (p2y - p1y) * (p2y - p1y));
        if (routeLen < 1e-6) return results;

        foreach (var way in laneCenterSegments)
        {
            for (int i = 0; i < way.Count - 1; i++)
            {
                double q1x = way[i].longitude     * mPerDegLng, q1y = way[i].latitude     * MetersPerDegreeLat;
                double q2x = way[i + 1].longitude * mPerDegLng, q2y = way[i + 1].latitude * MetersPerDegreeLat;

                double dx_r = p2x - p1x, dy_r = p2y - p1y;
                double dx_c = q2x - q1x, dy_c = q2y - q1y;
                double denom = dx_r * dy_c - dy_r * dx_c;

                if (System.Math.Abs(denom) < 1e-10) continue;

                double t = ((q1x - p1x) * dy_c - (q1y - p1y) * dx_c) / denom;
                double u = ((q1x - p1x) * dy_r - (q1y - p1y) * dx_r) / denom;

                if (t >= 0.0 && t <= 1.0 && u >= 0.0 && u <= 1.0)
                {
                    results.Add(t * routeLen);
                }
            }
        }

        results.Sort();
        return results;
    }
}
