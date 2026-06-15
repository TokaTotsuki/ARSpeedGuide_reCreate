using UnityEngine;
using UnityEditor;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

/// <summary>
/// Unity Editor上でGoogle Routes APIを使用してルートデータを取得し、
/// 歩道スナップ前後の経路をLeafletマップ(HTML)として出力して比較するツール。
/// Tools > Route Snap Debugger から起動。
/// </summary>
public class RouteDataExporter : EditorWindow
{
    // ── 入力フィールド ──────────────────────────────
    private double _originLatitude       = 35.6939;
    private double _originLongitude      = 139.7354;
    private double _destinationLatitude  = 35.6908;
    private double _destinationLongitude = 139.7356;

    private string _jsonFileName     = "sidewalk_hosei-u.json";
    private float  _maxSnapDistance  = 10f;

    // ── 結果データ ──────────────────────────────────
    private string       _encodedPolyline = "";
    private List<LatLng> _originalPath    = null;
    private List<LatLng> _snappedPath     = null;
    private int          _distanceMeters  = 0;
    private string       _duration        = "";
    private int          _snappedCount    = 0;
    private int          _skippedCount    = 0;

    // ── UI状態 ─────────────────────────────────────
    private bool    _isLoading     = false;
    private string  _statusMessage = "";
    private bool    _isError       = false;
    private Vector2 _scrollPos     = Vector2.zero;

    // ── 歩道データ ──────────────────────────────────
    private List<SidewalkLineInternal> _sidewalkLines = null;
    private static readonly List<string> SnapTargetTypes = new List<string>
        { "sidewalk", "road_left", "road_right" };
    private const double MetersPerDegreeLat = 111320.0;

    // ─────────────────────────────────────────────────
    [MenuItem("Tools/Route Snap Debugger")]
    public static void ShowWindow()
    {
        var win = GetWindow<RouteDataExporter>("Route Snap Debugger");
        win.minSize = new Vector2(480, 600);
    }

    private void OnGUI()
    {
        _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

        EditorGUILayout.LabelField("Route Snap Debugger", EditorStyles.whiteLargeLabel);
        EditorGUILayout.Space(6);

        // ── 起点 ────────────────────────────────────
        EditorGUILayout.LabelField("起点 (Origin)", EditorStyles.boldLabel);
        _originLatitude  = EditorGUILayout.DoubleField("緯度 (Latitude)",  _originLatitude);
        _originLongitude = EditorGUILayout.DoubleField("経度 (Longitude)", _originLongitude);
        EditorGUILayout.Space(4);

        // ── 目的地 ───────────────────────────────────
        EditorGUILayout.LabelField("目的地 (Destination)", EditorStyles.boldLabel);
        _destinationLatitude  = EditorGUILayout.DoubleField("緯度 (Latitude)",  _destinationLatitude);
        _destinationLongitude = EditorGUILayout.DoubleField("経度 (Longitude)", _destinationLongitude);
        EditorGUILayout.Space(4);

        // ── プリセット ───────────────────────────────
        EditorGUILayout.LabelField("プリセット", EditorStyles.boldLabel);
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("法政大学→市ヶ谷駅", GUILayout.Height(30)))
        {
            _originLatitude      = 35.6939; _originLongitude      = 139.7354;
            _destinationLatitude = 35.6908; _destinationLongitude = 139.7356;
            _jsonFileName        = "sidewalk_hosei-u.json";
        }
        if (GUILayout.Button("東京駅→新宿駅", GUILayout.Height(30)))
        {
            _originLatitude      = 35.6812; _originLongitude      = 139.7671;
            _destinationLatitude = 35.6895; _destinationLongitude = 139.6917;
        }
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.Space(8);

        // ── スナップ設定 ─────────────────────────────
        EditorGUILayout.LabelField("スナップ設定", EditorStyles.boldLabel);
        _jsonFileName     = EditorGUILayout.TextField("JSON ファイル名",       _jsonFileName);
        _maxSnapDistance  = EditorGUILayout.FloatField("最大スナップ距離 (m)", _maxSnapDistance);
        EditorGUILayout.HelpBox("スナップ対象タイプ: sidewalk / road_left / road_right", MessageType.None);
        EditorGUILayout.Space(8);

        // ── 実行ボタン ───────────────────────────────
        GUI.enabled = !_isLoading;
        if (GUILayout.Button(_isLoading ? "処理中..." : "ルートを取得してスナップ比較", GUILayout.Height(36)))
            _ = FetchAndSnap();
        GUI.enabled = true;
        EditorGUILayout.Space(6);

        // ── ステータス ───────────────────────────────
        if (!string.IsNullOrEmpty(_statusMessage))
            EditorGUILayout.HelpBox(_statusMessage, _isError ? MessageType.Error : MessageType.Info);

        // ── 結果表示 ─────────────────────────────────
        if (_originalPath != null && _snappedPath != null)
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("=== 結果 ===", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("距離",     $"{_distanceMeters}m  ({_distanceMeters / 1000.0:F2}km)");
            EditorGUILayout.LabelField("所要時間", _duration);
            EditorGUILayout.Space(4);

            // スナップ統計
            var box = new GUIStyle(EditorStyles.helpBox);
            EditorGUILayout.BeginVertical(box);
            EditorGUILayout.LabelField("スナップ統計", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("スナップ前の経路点数",  $"{_originalPath.Count} 点");
            EditorGUILayout.LabelField("スナップ後の経路点数",  $"{_snappedPath.Count} 点");
            EditorGUILayout.LabelField("スナップ成功",          $"{_snappedCount} 点  (歩道10m以内)");
            EditorGUILayout.LabelField("スキップ (歩道遠すぎ)", $"{_skippedCount} 点");
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("スナップ前後の座標比較 (最初の5点)", EditorStyles.boldLabel);
            int cnt = System.Math.Min(5, _originalPath.Count);
            for (int i = 0; i < cnt; i++)
            {
                var o = _originalPath[i];
                var s = _snappedPath[i];
                double d = DistMeters(o.latitude, o.longitude, s.latitude, s.longitude);
                EditorGUILayout.LabelField($"[{i}] 元",  $"{o.latitude:F6}, {o.longitude:F6}");
                EditorGUILayout.LabelField($"      後",  $"{s.latitude:F6}, {s.longitude:F6}  ({d:F1}m 移動)");
                EditorGUILayout.Space(2);
            }

            EditorGUILayout.Space(8);
            if (GUILayout.Button("Leafletマップ(HTML)を生成してブラウザで開く", GUILayout.Height(36)))
                ExportLeafletMap();
        }

        EditorGUILayout.EndScrollView();
    }

    // ─────────────────────────────────────────────────
    private async Task FetchAndSnap()
    {
        _isLoading = true; _isError = false;
        _statusMessage = "ルートを取得中...";
        _originalPath = null; _snappedPath = null;
        Repaint();
        try
        {
            const string url       = "https://routes.googleapis.com/directions/v2:computeRoutes";
            const string fieldMask = "routes.polyline.encodedPolyline,routes.distanceMeters,routes.duration";
            var body = new
            {
                origin      = new { location = new { latLng = new { latitude = _originLatitude,      longitude = _originLongitude } } },
                destination = new { location = new { latLng = new { latitude = _destinationLatitude, longitude = _destinationLongitude } } },
                travelMode  = "WALK"
            };
            string resp = await GoogleApiHelper.SendPostRequest(url, JsonConvert.SerializeObject(body), fieldMask);
            if (string.IsNullOrEmpty(resp)) throw new System.Exception("APIからの応答なし。APIキーを確認してください。");

            var rr = JsonConvert.DeserializeObject<NewRouteResponse>(resp);
            if (rr?.routes == null || rr.routes.Count == 0) throw new System.Exception("有効なルートが見つかりませんでした。");

            var route = rr.routes[0];
            _encodedPolyline = route.polyline.encodedPolyline;
            _distanceMeters  = route.distanceMeters;
            _duration        = route.duration;

            var decoded = ARNavigationManager_snap.DecodePolyline(_encodedPolyline);
            decoded.Insert(0, new LatLng { latitude = _originLatitude, longitude = _originLongitude });
            _originalPath = new List<LatLng>(decoded);

            _statusMessage = "歩道JSONを読み込み中..."; Repaint();
            LoadSidewalkJson();

            _statusMessage = "スナップ処理中..."; Repaint();
            _snappedPath = ApplySnap(new List<LatLng>(decoded), out _snappedCount, out _skippedCount);

            _statusMessage = $"完了！ スナップ成功 {_snappedCount} 点 / スキップ {_skippedCount} 点";
            Debug.Log($"[RouteSnapDebugger] {_statusMessage}");
        }
        catch (System.Exception ex)
        {
            _isError = true; _statusMessage = ex.Message;
            Debug.LogError($"[RouteSnapDebugger] {ex.Message}");
        }
        finally { _isLoading = false; Repaint(); }
    }

    private void LoadSidewalkJson()
    {
        string path = Path.Combine(Application.streamingAssetsPath, _jsonFileName);
        if (!File.Exists(path)) { Debug.LogWarning($"[RouteSnapDebugger] JSON not found: {path}"); _sidewalkLines = null; return; }
        var root = JsonUtility.FromJson<SidewalkDataRoot>(File.ReadAllText(path));
        if (root?.sidewalks == null) { _sidewalkLines = null; return; }
        _sidewalkLines = root.sidewalks
            .Where(l => l.points != null && l.points.Count >= 2 && SnapTargetTypes.Contains(l.type))
            .Select(l => new SidewalkLineInternal { type = l.type, points = l.points })
            .ToList();
        Debug.Log($"[RouteSnapDebugger] 歩道JSON: {_sidewalkLines.Count} 本読み込み");
    }

    private List<LatLng> ApplySnap(List<LatLng> pts, out int snapped, out int skipped)
    {
        snapped = 0; skipped = 0;
        var result = new List<LatLng>(pts.Count);
        if (_sidewalkLines == null || _sidewalkLines.Count == 0) return new List<LatLng>(pts);
        foreach (var pt in pts)
        {
            double d;
            var s = SnapToNearest(pt.latitude, pt.longitude, out d);
            if (d <= _maxSnapDistance) { result.Add(new LatLng { latitude = s.latitude, longitude = s.longitude }); snapped++; }
            else { result.Add(pt); skipped++; }
        }
        return result;
    }

    private LatLngPoint SnapToNearest(double lat, double lng, out double nearestDist)
    {
        var best = new LatLngPoint(lat, lng); nearestDist = double.MaxValue;
        foreach (var way in _sidewalkLines)
            for (int i = 0; i < way.points.Count - 1; i++)
            {
                var c = ClosestOnSeg(lat, lng, way.points[i], way.points[i + 1]);
                double d = DistMeters(lat, lng, c.latitude, c.longitude);
                if (d < nearestDist) { nearestDist = d; best = c; }
            }
        return best;
    }

    private LatLngPoint ClosestOnSeg(double pLat, double pLng, LatLngPoint a, LatLngPoint b)
    {
        double cosLat = System.Math.Cos(pLat * System.Math.PI / 180.0);
        double mpdLng = MetersPerDegreeLat * cosLat;
        double px = pLng * mpdLng, py = pLat * MetersPerDegreeLat;
        double ax = a.longitude * mpdLng, ay = a.latitude * MetersPerDegreeLat;
        double bx = b.longitude * mpdLng, by = b.latitude * MetersPerDegreeLat;
        double abx = bx - ax, aby = by - ay, len2 = abx * abx + aby * aby;
        if (len2 < 1e-10) return a;
        double t = System.Math.Max(0, System.Math.Min(1, ((px - ax) * abx + (py - ay) * aby) / len2));
        return new LatLngPoint((ay + t * aby) / MetersPerDegreeLat, (ax + t * abx) / mpdLng);
    }

    private double DistMeters(double lat1, double lng1, double lat2, double lng2)
    {
        double c = System.Math.Cos(lat1 * System.Math.PI / 180.0);
        double dLat = (lat2 - lat1) * MetersPerDegreeLat, dLng = (lng2 - lng1) * MetersPerDegreeLat * c;
        return System.Math.Sqrt(dLat * dLat + dLng * dLng);
    }

    // ─────────────────────────────────────────────────
    private void ExportLeafletMap()
    {
        if (_originalPath == null || _snappedPath == null) return;

        string origJs     = ToJsArray(_originalPath);
        string snapJs     = ToJsArray(_snappedPath);
        string sidewalkJs = SidewalkJs();
        double cLat = _originalPath.Average(p => p.latitude);
        double cLng = _originalPath.Average(p => p.longitude);

        string html = $@"<!DOCTYPE html>
<html lang=""ja""><head>
<meta charset=""UTF-8"">
<title>Route Snap Debugger {System.DateTime.Now:yyyy-MM-dd HH:mm}</title>
<meta name=""viewport"" content=""width=device-width,initial-scale=1"">
<link rel=""stylesheet"" href=""https://unpkg.com/leaflet@1.9.4/dist/leaflet.css""/>
<script src=""https://unpkg.com/leaflet@1.9.4/dist/leaflet.js""></script>
<style>
  body{{margin:0;font-family:sans-serif}}
  #map{{height:100vh;width:100vw}}
  #legend{{position:fixed;bottom:20px;left:12px;z-index:1000;background:rgba(0,0,0,.75);color:#fff;padding:12px 16px;border-radius:10px;font-size:13px;line-height:1.9}}
  #info{{position:fixed;top:10px;left:50%;transform:translateX(-50%);z-index:1000;background:rgba(0,0,0,.78);color:#fff;padding:10px 20px;border-radius:8px;font-size:13px;text-align:center;white-space:nowrap}}
</style>
</head><body>
<div id=""map""></div>
<div id=""info"">
  起点 → 目的地 &nbsp;|&nbsp; 距離: {_distanceMeters}m &nbsp;|&nbsp; 所要時間: {_duration}<br>
  スナップ成功: {_snappedCount}点 / スキップ: {_skippedCount}点 &nbsp;|&nbsp; JSON: {_jsonFileName}
</div>
<div id=""legend"">
  <b>凡例</b><br>
  <span style=""color:#ef4444"">━ ━</span> スナップ前（元ルート）<br>
  <span style=""color:#22c55e"">━━</span> スナップ後（修正ルート）<br>
  <span style=""color:#93c5fd"">━━</span> 歩道データ（JSON）<br>
  <span style=""color:#facc15"">━━</span> スナップによる移動量
</div>
<script>
const map = L.map('map').setView([{cLat:F6},{cLng:F6}],18);
const sat = L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{{z}}/{{y}}/{{x}}',{{attribution:'Esri',maxZoom:21}});
const osm = L.tileLayer('https://{{s}}.tile.openstreetmap.org/{{z}}/{{x}}/{{y}}.png',{{attribution:'OSM',maxZoom:19}});
sat.addTo(map);

// 歩道JSON（青細線）
const sw={sidewalkJs};
sw.forEach(s=>L.polyline(s,{{color:'#93c5fd',weight:2,opacity:0.55}}).addTo(map));

// スナップ前（赤・破線）
const orig={origJs};
L.polyline(orig,{{color:'#ef4444',weight:4,opacity:0.85,dashArray:'10,7'}}).addTo(map);

// スナップ後（緑）
const snap={snapJs};
L.polyline(snap,{{color:'#22c55e',weight:5,opacity:0.95}}).addTo(map);

// 起点・終点マーカー
L.circleMarker(orig[0],{{radius:9,color:'#22c55e',fillColor:'#fff',fillOpacity:1,weight:3}}).bindTooltip('起点').addTo(map);
L.circleMarker(snap[snap.length-1],{{radius:9,color:'#f97316',fillColor:'#fff',fillOpacity:1,weight:3}}).bindTooltip('目的地').addTo(map);

// スナップによる移動量を黄色線で表示
orig.forEach((o,i)=>{{
  const s=snap[i]; if(!s) return;
  const c=Math.cos(o[0]*Math.PI/180);
  const d=Math.sqrt(Math.pow((o[0]-s[0])*111320,2)+Math.pow((o[1]-s[1])*111320*c,2));
  if(d>0.8) L.polyline([o,s],{{color:'#facc15',weight:1.5,opacity:0.8}}).addTo(map);
}});

L.control.layers({{'衛星 (ESRI)':sat,'OpenStreetMap':osm}}).addTo(map);
</script></body></html>";

        string savePath = Path.Combine(
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop),
            $"RouteSnapDebug_{System.DateTime.Now:yyyyMMdd_HHmmss}.html");
        File.WriteAllText(savePath, html, System.Text.Encoding.UTF8);
        Debug.Log($"[RouteSnapDebugger] HTML保存: {savePath}");
        System.Diagnostics.Process.Start(savePath);
    }

    private string ToJsArray(List<LatLng> pts)
        => "[" + string.Join(",", pts.Select(p => $"[{p.latitude:F8},{p.longitude:F8}]")) + "]";

    private string SidewalkJs()
    {
        if (_sidewalkLines == null || _sidewalkLines.Count == 0) return "[]";
        return "[" + string.Join(",",
            _sidewalkLines.Select(l => "[" + string.Join(",", l.points.Select(p => $"[{p.latitude:F8},{p.longitude:F8}]")) + "]")) + "]";
    }

    private class SidewalkLineInternal
    {
        public string type;
        public List<LatLngPoint> points;
    }
}
