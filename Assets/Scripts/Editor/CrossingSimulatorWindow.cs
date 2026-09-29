using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 経路横断シミュレーター
/// RouteDataExporter の「シミュレーターで開く」ボタン経由、
/// またはエンコードポリライン＋JSONを直接入力して使用します。
/// </summary>
public class CrossingSimulatorWindow : EditorWindow
{
    // ─── 内部型定義 ─────────────────────────────────────────────────
    [Serializable] private class SWRoot { public List<SWLine> sidewalks; }
    [Serializable] private class SWLine { public string type; public List<SWPt> points; }
    [Serializable] private class SWPt  { public double latitude, longitude; }

    private struct LLP { public double lat, lng; public LLP(double la, double lo) { lat = la; lng = lo; } }

    // ─── 静的データストア (RouteDataExporter からデータを受け取る) ──
    private static List<LLP> s_route;
    private static List<List<LLP>> s_laneCenters;
    private static List<List<LLP>> s_crosswalkEdges;

    // ─── ルートデータ ───────────────────────────────────────────────
    private List<LLP> _routePts     = new List<LLP>();
    private List<List<LLP>> _lcSegs = new List<List<LLP>>();
    private List<List<LLP>> _cwSegs = new List<List<LLP>>();
    private List<float> _segDists   = new List<float>();
    private float _totalDist        = 0f;
    private List<(float s, float e)> _crossZones = new List<(float, float)>();
    private bool _routeReady        = false;

    // ─── 入力フィールド ─────────────────────────────────────────────
    private string _encodedPolyline = "";
    private DefaultAsset _jsonAsset;

    // ─── シミュレーションパラメーター ──────────────────────────────
    private float _charSpeed            = 1.5f;
    private float _laneCrossingStopDist = 1.5f;
    private float _crossingResumeProx   = 3.0f;
    private float _maxDistFromUser      = 15f;
    private float _mergeDist            = 5.0f;
    private float _minExitMeters        = 10.0f;
    private float _progTolMeters        = 3.0f;

    // ─── シミュレーション状態 ────────────────────────────────────────
    private float _charProg   = 0f;
    private float _userProg   = 0f;
    private bool  _isPlaying  = false;
    private bool  _crossStop  = false;
    private bool  _crossGrace = false;
    private bool  _isPaused   = false;
    private float _stopProg   = 0f;
    private float _exitProg   = 0f;

    // ─── UI ─────────────────────────────────────────────────────────
    private string _statusText  = "ルートをロードしてください";
    private List<string> _log   = new List<string>();
    private Vector2 _scroll;
    private double  _lastTime;
    private bool    _showParams  = false;
    private bool    _draggingUser = false;
    private float   _userSpeed   = 1.5f;
    private bool    _isUserPlaying = false;
    private float   _mapZoom     = 1f;
    private Vector2 _mapOffset   = Vector2.zero;
    private Vector2 _dragStart;

    // ─── マップ ──────────────────────────────────────────────────────
    private Rect   _mapRect;
    private double _minLat, _maxLat, _minLng, _maxLng;
    private const float MapH = 320f;

    // ─── 色 ──────────────────────────────────────────────────────────
    private static readonly Color CRoute  = new Color(0.3f, 0.9f, 1.0f);
    private static readonly Color CCross  = new Color(1.0f, 0.5f, 0.1f);
    private static readonly Color CLC     = new Color(1.0f, 0.1f, 0.9f, 0.75f);
    private static readonly Color CCW     = new Color(1.0f, 0.85f, 0.2f, 0.6f);
    private static readonly Color CChar   = new Color(0.3f, 0.55f, 1.0f);
    private static readonly Color CUser   = new Color(0.2f, 0.95f, 0.4f);
    private static readonly Color CBg     = new Color(0.12f, 0.13f, 0.16f);

    // ─── メニュー ──────────────────────────────────────────────────
    [MenuItem("Tools/Route Crossing Simulator")]
    public static void Open()
    {
        var w = GetWindow<CrossingSimulatorWindow>("Crossing Sim");
        w.minSize = new Vector2(520, 800);
        if (s_route != null && s_route.Count > 1) w.ApplyStaticData();
    }

    /// <summary>RouteDataExporter から呼ぶエントリポイント</summary>
    public static void OpenFromExporter(
        List<LatLngPoint> route,
        List<List<LatLngPoint>> laneCenters,
        List<List<LatLngPoint>> crosswalkEdges)
    {
        s_route          = route.Select(p => new LLP(p.latitude, p.longitude)).ToList();
        s_laneCenters    = laneCenters?.Select(l => l.Select(p => new LLP(p.latitude, p.longitude)).ToList()).ToList()
                           ?? new List<List<LLP>>();
        s_crosswalkEdges = crosswalkEdges?.Select(l => l.Select(p => new LLP(p.latitude, p.longitude)).ToList()).ToList()
                           ?? new List<List<LLP>>();

        var w = GetWindow<CrossingSimulatorWindow>("Crossing Sim");
        w.minSize = new Vector2(520, 800);
        w.ApplyStaticData();
    }

    // ─── Unity コールバック ───────────────────────────────────────
    private void OnEnable()
    {
        EditorApplication.update += Tick;
        _lastTime = EditorApplication.timeSinceStartup;
    }
    private void OnDisable() { EditorApplication.update -= Tick; }

    private void Tick()
    {
        double now = EditorApplication.timeSinceStartup;
        float  dt  = (float)(now - _lastTime);
        _lastTime  = now;
        if (!_routeReady) return;

        if (_isPlaying && !_crossStop && !_isPaused)
        {
            float dp = _totalDist > 0f ? _charSpeed * dt / _totalDist : 0f;
            _charProg = Mathf.Clamp01(_charProg + dp);
            if (_charProg >= 1f) { _isPlaying = false; _statusText = "✅ 目的地到着！"; }
        }

        if (_isUserPlaying)
        {
            float dp = _totalDist > 0f ? _userSpeed * dt / _totalDist : 0f;
            _userProg = Mathf.Clamp01(_userProg + dp);
            if (_userProg >= 1f) { _isUserPlaying = false; }
        }

        StepStateMachine();
        Repaint();
    }

    // ─── OnGUI ───────────────────────────────────────────────────
    private void OnGUI()
    {
        EditorGUILayout.LabelField("Route Crossing Simulator", EditorStyles.whiteLargeLabel);

        // マップ（スクロールビューの外）
        DrawMapSection();
        GUILayout.Space(4);

        // 操作パネル（スクロール可）
        _scroll = EditorGUILayout.BeginScrollView(_scroll);
        DrawLoadSection();
        GUILayout.Space(6);
        DrawControlsSection();
        GUILayout.Space(6);
        DrawStatusSection();
        GUILayout.Space(6);
        DrawParamSection();
        EditorGUILayout.EndScrollView();
    }

    // ─── セクション描画 ──────────────────────────────────────────
    private void DrawMapSection()
    {
        EditorGUILayout.LabelField("ルートマップ  （左ドラッグ: ユーザー位置 / 右ドラッグ: 視点移動 / ホイール: ズーム）", EditorStyles.boldLabel);
        _mapRect = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none,
                       GUILayout.ExpandWidth(true), GUILayout.Height(MapH));

        if (Event.current.type == EventType.Repaint) RenderMap();

        var e = Event.current;
        if (_routeReady && _mapRect.Contains(e.mousePosition))
        {
            if (e.type == EventType.ScrollWheel)
            {
                float zoomFactor = e.delta.y > 0 ? 0.9f : 1.1f;
                _mapZoom *= zoomFactor;
                e.Use();
            }
            else if (e.type == EventType.MouseDown)
            {
                if (e.button == 0) { _draggingUser = true; SetUserFromMouse(e.mousePosition); e.Use(); }
                else if (e.button == 1 || e.button == 2) { _dragStart = e.mousePosition; e.Use(); }
            }
            else if (e.type == EventType.MouseDrag)
            {
                if (_draggingUser && e.button == 0) { SetUserFromMouse(e.mousePosition); e.Use(); }
                else if (e.button == 1 || e.button == 2) { _mapOffset += (e.mousePosition - _dragStart); _dragStart = e.mousePosition; e.Use(); }
            }
        }
        if (e.type == EventType.MouseUp) _draggingUser = false;
        
        if (GUI.Button(new Rect(_mapRect.x + 5, _mapRect.y + 5, 80, 20), "視点リセット", EditorStyles.miniButton))
        {
            _mapZoom = 1f; _mapOffset = Vector2.zero;
        }

        EditorGUILayout.BeginHorizontal();
        ColorLabel("▲ キャラクター", CChar); GUILayout.Space(8);
        ColorLabel("● ユーザー",     CUser); GUILayout.Space(8);
        ColorLabel("━ 横断ゾーン",   CCross); GUILayout.Space(8);
        ColorLabel("━ lane_center",  CLC);
        EditorGUILayout.EndHorizontal();
    }

    private void DrawLoadSection()
    {
        EditorGUILayout.LabelField("データ読み込み", EditorStyles.boldLabel);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);

        _jsonAsset = (DefaultAsset)EditorGUILayout.ObjectField("歩道 JSON", _jsonAsset, typeof(DefaultAsset), false);
        EditorGUILayout.LabelField("エンコードポリライン（Google Directions API 出力）");
        _encodedPolyline = EditorGUILayout.TextArea(_encodedPolyline, GUILayout.Height(36));

        if (GUILayout.Button("ポリライン + JSON でロード", GUILayout.Height(28)))
        {
            if (_jsonAsset == null || _encodedPolyline.Length < 5)
                EditorUtility.DisplayDialog("エラー", "JSON ファイルとエンコードポリラインを指定してください。", "OK");
            else
                LoadFromPolylineAndJson();
        }

        if (s_route != null && s_route.Count > 1)
        {
            EditorGUILayout.HelpBox($"RouteDataExporter のデータ利用可能 ({s_route.Count} 点)", MessageType.None);
            if (GUILayout.Button("Exporter のデータを読み込む", GUILayout.Height(28)))
                ApplyStaticData();
        }

        EditorGUILayout.EndVertical();
    }

    private void DrawControlsSection()
    {
        // ─ キャラクター ─
        EditorGUILayout.LabelField("キャラクター", EditorStyles.boldLabel);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        _charSpeed = EditorGUILayout.Slider("速度 (m/s)", _charSpeed, 0.3f, 4.0f);

        EditorGUILayout.BeginHorizontal();
        GUI.enabled = _routeReady;
        if (GUILayout.Button(_isPlaying ? "⏸ 停止" : "▶ 自動前進", GUILayout.Height(28)))
        { _isPlaying = !_isPlaying; _lastTime = EditorApplication.timeSinceStartup; }
        if (GUILayout.Button("↺ リセット", GUILayout.Height(28))) ResetSim();
        GUI.enabled = true;
        EditorGUILayout.EndHorizontal();

        if (_routeReady)
            EditorGUILayout.LabelField($"進行度: {_charProg * 100f:F1}%  ({_charProg * _totalDist:F0}m / {_totalDist:F0}m)");
        EditorGUILayout.EndVertical();

        GUILayout.Space(4);

        // ─ ユーザー ─
        EditorGUILayout.LabelField("ユーザー位置", EditorStyles.boldLabel);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);

        _userSpeed = EditorGUILayout.Slider("速度 (m/s)", _userSpeed, 0.3f, 4.0f);

        EditorGUILayout.BeginHorizontal();
        GUI.enabled = _routeReady;
        if (GUILayout.Button(_isUserPlaying ? "⏸ 停止" : "▶ 自動前進", GUILayout.Height(28)))
        { _isUserPlaying = !_isUserPlaying; _lastTime = EditorApplication.timeSinceStartup; }
        GUI.enabled = true;
        EditorGUILayout.EndHorizontal();

        float newU = EditorGUILayout.Slider("進行度 (%)", _userProg * 100f, 0f, 100f) / 100f;
        if (Mathf.Abs(newU - _userProg) > 0.0001f) _userProg = newU;

        float distM = Mathf.Abs(_charProg - _userProg) * _totalDist;
        EditorGUILayout.LabelField($"ユーザー: {_userProg * _totalDist:F0}m  キャラとの差: {distM:F1}m");

        EditorGUILayout.BeginHorizontal();
        GUI.enabled = _routeReady;
        float step = _totalDist > 0f ? 1f / _totalDist : 0.01f;
        if (GUILayout.Button("◀ 1m"))         _userProg = Mathf.Clamp01(_userProg - step);
        if (GUILayout.Button("キャラに合わせる")) _userProg = _charProg;
        if (GUILayout.Button("1m ▶"))         _userProg = Mathf.Clamp01(_userProg + step);
        GUI.enabled = true;
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.EndVertical();
    }

    private void DrawStatusSection()
    {
        EditorGUILayout.LabelField("状態", EditorStyles.boldLabel);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);

        string badge = _crossStop  ? "🚦 横断停止"  :
                       _crossGrace ? "✅ グレース中" :
                       _isPaused   ? "⏸ 距離停止"  : "🚶 通常移動";
        Color  col   = _crossStop  ? CCross : _crossGrace ? CUser : Color.white;
        var prev = GUI.color; GUI.color = col;
        EditorGUILayout.LabelField(badge, EditorStyles.boldLabel);
        GUI.color = prev;

        EditorGUILayout.LabelField(_statusText, EditorStyles.wordWrappedLabel);
        if (_crossStop || _crossGrace)
            EditorGUILayout.LabelField($"stopProg={_stopProg:F3}  exitProg={_exitProg:F3}  (距離残り={((_exitProg-_stopProg)*_totalDist):F1}m)");

        EditorGUILayout.EndVertical();

        GUILayout.Space(4);
        EditorGUILayout.LabelField("イベントログ", EditorStyles.boldLabel);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.MaxHeight(110));
        int start = Mathf.Max(0, _log.Count - 7);
        for (int i = start; i < _log.Count; i++)
            EditorGUILayout.LabelField(_log[i], EditorStyles.miniLabel);
        EditorGUILayout.EndVertical();
    }

    private void DrawParamSection()
    {
        _showParams = EditorGUILayout.Foldout(_showParams, "横断検知パラメーター（詳細）");
        if (!_showParams) return;

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        _laneCrossingStopDist = EditorGUILayout.FloatField("停止距離 LaneCrossingStopDist (m)", _laneCrossingStopDist);
        _crossingResumeProx   = EditorGUILayout.FloatField("再開近接 CrossingResumeProx (m)",   _crossingResumeProx);
        _maxDistFromUser      = EditorGUILayout.FloatField("最大離間 MaxDistFromUser (m)",       _maxDistFromUser);
        _mergeDist            = EditorGUILayout.FloatField("ゾーンマージ MergeDist (m)",          _mergeDist);
        _progTolMeters        = EditorGUILayout.FloatField("GPS許容誤差 ProgTol (m)",            _progTolMeters);
        _minExitMeters        = EditorGUILayout.FloatField("出口最小保証 MinExit (m)",           _minExitMeters);
        if (GUILayout.Button("横断ゾーン再計算", GUILayout.Height(24))) { ComputeZones(); Repaint(); }
        EditorGUILayout.EndVertical();
    }

    // ─── マップ描画 ──────────────────────────────────────────────
    private void RenderMap()
    {
        EditorGUI.DrawRect(_mapRect, CBg);
        if (!_routeReady || _routePts.Count < 2)
        {
            GUI.Label(_mapRect, "ルートをロードしてください", EditorStyles.centeredGreyMiniLabel);
            return;
        }

        foreach (var seg in _lcSegs)
            for (int i = 0; i < seg.Count - 1; i++)
                Line(ToMap(seg[i]), ToMap(seg[i+1]), CLC, 1);

        foreach (var seg in _cwSegs)
            for (int i = 0; i < seg.Count - 1; i++)
                Line(ToMap(seg[i]), ToMap(seg[i+1]), CCW, 1);

        float acc = 0f;
        for (int i = 0; i < _routePts.Count - 1; i++)
        {
            float sl  = i < _segDists.Count ? _segDists[i] : 0f;
            float mid = acc + sl * 0.5f;
            bool inZ  = _crossZones.Any(z => mid >= z.s && mid <= z.e);
            Line(ToMap(_routePts[i]), ToMap(_routePts[i+1]), inZ ? CCross : CRoute, 2);
            acc += sl;
        }

        Circle(ProgToMap(_userProg), 6f, CUser);
        Triangle(ProgToMap(_charProg), 8f, CChar);
    }

    // ─── 状態機械 ────────────────────────────────────────────────
    private void StepStateMachine()
    {
        if (!_routeReady) return;

        float charDist   = _charProg * _totalDist;
        float distFromUs = Mathf.Abs(_charProg - _userProg) * _totalDist;
        float progTol    = _totalDist > 0f ? _progTolMeters / _totalDist : 0.02f;

        // [A] 横断停止中
        if (_crossStop)
        {
            bool progOK  = _userProg >= _stopProg - progTol;
            bool closeOK = distFromUs <= _crossingResumeProx;
            if (progOK || closeOK)
            {
                _crossStop = false; _crossGrace = true;
                Log($"[Crossing] グレース開始  userProg={_userProg:F3} stopProg={_stopProg:F3} dist={distFromUs:F1}m ({(progOK ? "progress" : "proximity")})");
            }
            else
            {
                _statusText = $"🚦 横断待機中\nuserProg={_userProg:F3} / stopProg={_stopProg:F3}(±{progTol:F3})  dist={distFromUs:F1}m";
                return;
            }
        }

        // [B] グレース中
        if (_crossGrace)
        {
            if (_charProg >= _exitProg)
            {
                _crossGrace = false;
                Log($"[Crossing] グレース解除  charProg={_charProg:F3} exitProg={_exitProg:F3}");
            }
            _statusText = $"✅ 横断中（グレース）  {_charProg * 100f:F0}% → 出口 {_exitProg * 100f:F0}%";
        }

        // [C] 距離停止
        if (_isPaused)
        {
            if (distFromUs <= _maxDistFromUser * 0.6f) { _isPaused = false; Log($"[Pause] 再開  dist={distFromUs:F1}m"); }
            else { _statusText = $"⏸ 距離停止中 ({distFromUs:F1}m)"; return; }
        }
        else if (distFromUs > _maxDistFromUser && !_crossGrace)
        {
            _isPaused = true;
            Log($"[Pause] 停止  dist={distFromUs:F1}m");
        }

        // [D] 横断手前チェック
        if (!_crossGrace && !_crossStop)
        {
            float dtc = DistToCrossing(charDist);
            if (dtc <= _laneCrossingStopDist)
            {
                _crossStop = true; _stopProg = _charProg;
                float exitM = CalcExitDist(charDist);
                _exitProg = _totalDist > 0f ? exitM / _totalDist : _charProg + 0.05f;
                float minE = _stopProg + (_totalDist > 0f ? _minExitMeters / _totalDist : 0.05f);
                if (_exitProg <= _stopProg) { _exitProg = Mathf.Min(minE, 1f); }

                _statusText = "🚦 車道横断手前で待機中\nユーザーの到着をお待ちください";
                Log($"[Crossing] 停止  stopProg={_stopProg:F3}  exitProg={_exitProg:F3}  dtc={dtc:F2}m");
                return;
            }
        }

        if (!_crossStop && !_crossGrace && !_isPaused)
            _statusText = $"🚶 移動中  {_charProg * 100f:F0}%  ({charDist:F0}m / {_totalDist:F0}m)";
    }

    // ─── 横断距離計算 ────────────────────────────────────────────
    private float DistToCrossing(float charDist)
    {
        bool useLane = _lcSegs.Count > 0;
        var  segs    = useLane ? _lcSegs : _cwSegs;
        if (segs.Count == 0) return float.MaxValue;

        float acc = 0f;
        for (int i = 0; i < _routePts.Count - 1; i++)
        {
            float sl = i < _segDists.Count ? _segDists[i] : 0f;
            if (acc + sl >= charDist - 1f)
            {
                var cs = Crossings(_routePts[i], _routePts[i+1], sl, segs);
                if (cs.Count > 0)
                {
                    float td = acc + cs[0];
                    if (td >= charDist - 1f) return Mathf.Max(0f, td - charDist);
                }
            }
            acc += sl;
            if (acc > charDist + 120f) break;
        }
        return float.MaxValue;
    }

    private float CalcExitDist(float charDist)
    {
        bool useLane = _lcSegs.Count > 0;
        var  segs    = useLane ? _lcSegs : _cwSegs;
        float latest = charDist;
        float acc    = 0f;

        for (int i = 0; i < _routePts.Count - 1; i++)
        {
            float sl = i < _segDists.Count ? _segDists[i] : 0f;
            if (acc + sl >= charDist - 1f)
            {
                foreach (var c in Crossings(_routePts[i], _routePts[i+1], sl, segs))
                {
                    float abs = acc + c;
                    if (abs >= charDist - 1f && abs <= latest + _mergeDist + 20f)
                        if (abs > latest) latest = abs;
                }
                if (acc > charDist + _mergeDist + 30f) break;
            }
            acc += sl;
        }
        return latest;
    }

    private List<float> Crossings(LLP p1, LLP p2, float segLen, List<List<LLP>> refSegs)
    {
        var res    = new List<float>();
        double cos = Math.Cos(p1.lat * Math.PI / 180.0);
        double mL  = 111320.0 * cos;
        double rx1 = p1.lng * mL, ry1 = p1.lat * 111320.0;
        double rx2 = p2.lng * mL, ry2 = p2.lat * 111320.0;

        foreach (var way in refSegs)
        for (int i = 0; i < way.Count - 1; i++)
        {
            double qx1 = way[i].lng   * mL, qy1 = way[i].lat   * 111320.0;
            double qx2 = way[i+1].lng * mL, qy2 = way[i+1].lat * 111320.0;
            double drx = rx2-rx1, dry = ry2-ry1;
            double dcx = qx2-qx1, dcy = qy2-qy1;
            double den = drx*dcy - dry*dcx;
            if (Math.Abs(den) < 1e-10) continue;
            double t = ((qx1-rx1)*dcy - (qy1-ry1)*dcx) / den;
            double u = ((qx1-rx1)*dry - (qy1-ry1)*drx) / den;
            if (t >= 0 && t <= 1 && u >= 0 && u <= 1) res.Add((float)(t * segLen));
        }
        res.Sort();
        return res;
    }

    // ─── データロード ────────────────────────────────────────────
    private void LoadFromPolylineAndJson()
    {
        var decoded = DecodePolyline(_encodedPolyline);
        if (decoded.Count < 2) { EditorUtility.DisplayDialog("エラー", "ポリラインのデコードに失敗しました。", "OK"); return; }

        string path = Path.GetFullPath(AssetDatabase.GetAssetPath(_jsonAsset));
        if (!File.Exists(path)) { EditorUtility.DisplayDialog("エラー", "JSON ファイルが見つかりません。", "OK"); return; }
        var root = JsonUtility.FromJson<SWRoot>(File.ReadAllText(path));
        if (root?.sidewalks == null) { EditorUtility.DisplayDialog("エラー", "JSON の解析に失敗。", "OK"); return; }

        _routePts = decoded.Select(p => new LLP(p.lat, p.lng)).ToList();
        _lcSegs   = root.sidewalks
                        .Where(l => l.type == "lane_center" && l.points?.Count >= 2)
                        .Select(l => l.points.Select(p => new LLP(p.latitude, p.longitude)).ToList())
                        .ToList();
        _cwSegs   = root.sidewalks
                        .Where(l => (l.type == "crosswalk_edge" || l.type == "crosswalk") && l.points?.Count >= 2)
                        .Select(l => l.points.Select(p => new LLP(p.latitude, p.longitude)).ToList())
                        .ToList();
        FinishLoad();
    }

    private void ApplyStaticData()
    {
        if (s_route == null || s_route.Count < 2) return;
        _routePts = new List<LLP>(s_route);
        _lcSegs   = s_laneCenters    ?? new List<List<LLP>>();
        _cwSegs   = s_crosswalkEdges ?? new List<List<LLP>>();
        FinishLoad();
    }

    private void FinishLoad()
    {
        _segDists.Clear(); _totalDist = 0f;
        for (int i = 0; i < _routePts.Count - 1; i++)
        {
            float d = SegLen(_routePts[i], _routePts[i+1]);
            _segDists.Add(d); _totalDist += d;
        }

        var allPts = _routePts
            .Concat(_lcSegs.SelectMany(s => s))
            .Concat(_cwSegs.SelectMany(s => s)).ToList();
        _minLat = allPts.Min(p => p.lat); _maxLat = allPts.Max(p => p.lat);
        _minLng = allPts.Min(p => p.lng); _maxLng = allPts.Max(p => p.lng);
        double padLat = (_maxLat - _minLat) * 0.12 + 0.0001;
        double padLng = (_maxLng - _minLng) * 0.12 + 0.0001;
        _minLat -= padLat; _maxLat += padLat;
        _minLng -= padLng; _maxLng += padLng;

        ResetSim();
        ComputeZones();
        _routeReady = true;
        _statusText = $"ロード完了: {_routePts.Count}点 / {_totalDist:F0}m / LC:{_lcSegs.Count} CW:{_cwSegs.Count}";
        Log(_statusText);
        Repaint();
    }

    private void ResetSim()
    {
        _charProg = 0f; _userProg = 0f; _isPlaying = false; _isUserPlaying = false;
        _crossStop = false; _crossGrace = false; _isPaused = false;
        _mapZoom = 1f; _mapOffset = Vector2.zero;
        _statusText = "リセット済み"; _log.Clear();
    }

    private void ComputeZones()
    {
        _crossZones.Clear();
        if (_routePts.Count < 2) return;
        bool useLane = _lcSegs.Count > 0;
        var  segs    = useLane ? _lcSegs : _cwSegs;
        float acc    = 0f;
        const float HW = 3f;

        for (int i = 0; i < _routePts.Count - 1; i++)
        {
            float sl = i < _segDists.Count ? _segDists[i] : 0f;
            foreach (var c in Crossings(_routePts[i], _routePts[i+1], sl, segs))
            {
                float zs = acc + c - HW, ze = acc + c + HW;
                if (_crossZones.Count > 0 && zs <= _crossZones[_crossZones.Count-1].e + _mergeDist)
                {
                    var last = _crossZones[_crossZones.Count-1];
                    _crossZones[_crossZones.Count-1] = (last.s, Mathf.Max(last.e, ze));
                }
                else { _crossZones.Add((zs, ze)); }
            }
            acc += sl;
        }
    }

    // ─── 座標変換 ─────────────────────────────────────────────────
    private Vector2 ToMap(LLP p)
    {
        if (_maxLat <= _minLat || _maxLng <= _minLng) return _mapRect.center;
        
        double centerLat = (_minLat + _maxLat) * 0.5;
        double centerLng = (_minLng + _maxLng) * 0.5;
        double cosLat = Math.Cos(centerLat * Math.PI / 180.0);
        
        double dxMeters = (p.lng - centerLng) * 111320.0 * cosLat;
        double dyMeters = (p.lat - centerLat) * 111320.0;
        
        double wMeters = (_maxLng - _minLng) * 111320.0 * cosLat;
        double hMeters = (_maxLat - _minLat) * 111320.0;
        
        float baseScale = Mathf.Min((float)(_mapRect.width / wMeters), (float)(_mapRect.height / hMeters)) * 0.9f;
        float scale = baseScale * _mapZoom;
        
        float x = _mapRect.center.x + (float)dxMeters * scale + _mapOffset.x;
        float y = _mapRect.center.y - (float)dyMeters * scale + _mapOffset.y;
        
        return new Vector2(x, y);
    }

    private Vector2 ProgToMap(float prog)
    {
        if (!_routeReady || _routePts.Count < 2) return _mapRect.center;
        float target = prog * _totalDist, acc = 0f;
        for (int i = 0; i < _routePts.Count - 1; i++)
        {
            float sl = i < _segDists.Count ? _segDists[i] : 0f;
            if (acc + sl >= target || i == _routePts.Count - 2)
            {
                float t = sl > 0 ? Mathf.Clamp01((target - acc) / sl) : 0;
                return Vector2.Lerp(ToMap(_routePts[i]), ToMap(_routePts[i+1]), t);
            }
            acc += sl;
        }
        return ToMap(_routePts[_routePts.Count-1]);
    }

    private void SetUserFromMouse(Vector2 mouse)
    {
        float best = float.MaxValue, bestProg = _userProg, acc = 0f;
        for (int i = 0; i < _routePts.Count - 1; i++)
        {
            float sl = i < _segDists.Count ? _segDists[i] : 0f;
            Vector2 pa = ToMap(_routePts[i]), pb = ToMap(_routePts[i+1]);
            Vector2 cp = ClosestOnSeg(mouse, pa, pb);
            float   d  = Vector2.Distance(mouse, cp);
            if (d < best)
            {
                best = d;
                float t = Vector2.Distance(pa, pb) > 0.01f
                    ? Vector2.Distance(pa, cp) / Vector2.Distance(pa, pb) : 0f;
                bestProg = _totalDist > 0 ? (acc + t * sl) / _totalDist : 0;
            }
            acc += sl;
        }
        _userProg = Mathf.Clamp01(bestProg);
        Repaint();
    }

    // ─── 描画ヘルパー ─────────────────────────────────────────────
    private void Line(Vector2 a, Vector2 b, Color col, int w)
    {
        Vector2 dir = b - a;
        float len = dir.magnitude;
        if (len < 0.5f) { EditorGUI.DrawRect(new Rect(a.x, a.y, w, w), col); return; }
        dir /= len;
        int steps = Mathf.Max(1, (int)len);
        for (int i = 0; i <= steps; i++)
        {
            Vector2 p = a + dir * (len * i / steps);
            EditorGUI.DrawRect(new Rect(p.x - w/2f, p.y - w/2f, w, w), col);
        }
    }

    private void Circle(Vector2 c, float r, Color col)
    {
        int n = 16;
        for (int i = 0; i < n; i++)
        {
            float a1 = i     * 2f * Mathf.PI / n;
            float a2 = (i+1) * 2f * Mathf.PI / n;
            Line(c + new Vector2(Mathf.Cos(a1)*r, Mathf.Sin(a1)*r),
                 c + new Vector2(Mathf.Cos(a2)*r, Mathf.Sin(a2)*r), col, 2);
        }
        EditorGUI.DrawRect(new Rect(c.x - r*0.55f, c.y - r*0.55f, r*1.1f, r*1.1f),
                           new Color(col.r, col.g, col.b, 0.35f));
    }

    private void Triangle(Vector2 c, float r, Color col)
    {
        var top  = c + new Vector2(0,        -r);
        var botL = c + new Vector2(-r*0.8f,   r*0.8f);
        var botR = c + new Vector2( r*0.8f,   r*0.8f);
        Line(top, botL, col, 2); Line(botL, botR, col, 2); Line(botR, top, col, 2);
        for (float t = 0.1f; t < 1f; t += 0.1f)
            Line(Vector2.Lerp(top, botL, t), Vector2.Lerp(top, botR, t),
                 new Color(col.r, col.g, col.b, 0.5f), 1);
    }

    private void ColorLabel(string text, Color col)
    {
        var prev = GUI.color; GUI.color = col;
        GUILayout.Label(text, EditorStyles.miniLabel);
        GUI.color = prev;
    }

    // ─── ユーティリティ ──────────────────────────────────────────
    private static float SegLen(LLP a, LLP b)
    {
        double cos = Math.Cos(a.lat * Math.PI / 180.0);
        double dy  = (b.lat - a.lat) * 111320.0;
        double dx  = (b.lng - a.lng) * 111320.0 * cos;
        return (float)Math.Sqrt(dy*dy + dx*dx);
    }

    private static Vector2 ClosestOnSeg(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a, ap = p - a;
        float t = Mathf.Clamp01(Vector2.Dot(ap, ab) / (ab.sqrMagnitude + 0.0001f));
        return a + t * ab;
    }

    private static List<(double lat, double lng)> DecodePolyline(string enc)
    {
        var res = new List<(double, double)>();
        if (string.IsNullOrEmpty(enc)) return res;
        int idx = 0, la = 0, ln = 0;
        while (idx < enc.Length)
        {
            int b, sh = 0, r = 0;
            do { b = enc[idx++] - 63; r |= (b & 0x1f) << sh; sh += 5; } while (b >= 0x20);
            la += (r & 1) != 0 ? ~(r >> 1) : r >> 1;
            sh = 0; r = 0;
            do { b = enc[idx++] - 63; r |= (b & 0x1f) << sh; sh += 5; } while (b >= 0x20);
            ln += (r & 1) != 0 ? ~(r >> 1) : r >> 1;
            res.Add((la / 1e5, ln / 1e5));
        }
        return res;
    }

    private void Log(string msg)
    {
        _log.Add($"[{DateTime.Now:HH:mm:ss}] {msg}");
        if (_log.Count > 60) _log.RemoveAt(0);
    }
}
