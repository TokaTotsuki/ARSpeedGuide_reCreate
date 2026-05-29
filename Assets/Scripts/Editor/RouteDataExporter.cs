using UnityEngine;
using UnityEditor;
using System.Threading.Tasks;
using System.Collections.Generic;
using Newtonsoft.Json;

/// <summary>
/// Unity Editor上でGoogle Routes APIを使用してルートデータを取得し、
/// エンコードされたポリラインとデコード結果を表示・保存するツール
/// </summary>
public class RouteDataExporter : EditorWindow
{
    // 入力フィールド
    private double _originLatitude = 35.6812;
    private double _originLongitude = 139.7671;
    private double _destinationLatitude = 35.6895;
    private double _destinationLongitude = 139.6917;
    
    // 結果データ
    private string _encodedPolyline = "";
    private List<LatLng> _decodedPath = null;
    private int _distanceMeters = 0;
    private string _duration = "";
    private bool _isLoading = false;
    private string _errorMessage = "";
    
    // スクロール位置
    private Vector2 _scrollPosition = Vector2.zero;
    
    [MenuItem("Tools/Route Data Exporter")]
    public static void ShowWindow()
    {
        GetWindow<RouteDataExporter>("Route Data Exporter");
    }
    
    private void OnGUI()
    {
        GUILayout.Label("Route Data Exporter for Presentation", EditorStyles.boldLabel);
        GUILayout.Space(10);
        
        // === 入力セクション ===
        GUILayout.Label("起点 (Origin)", EditorStyles.boldLabel);
        _originLatitude = EditorGUILayout.DoubleField("緯度 (Latitude)", _originLatitude);
        _originLongitude = EditorGUILayout.DoubleField("経度 (Longitude)", _originLongitude);
        
        GUILayout.Space(10);
        
        GUILayout.Label("目的地 (Destination)", EditorStyles.boldLabel);
        _destinationLatitude = EditorGUILayout.DoubleField("緯度 (Latitude)", _destinationLatitude);
        _destinationLongitude = EditorGUILayout.DoubleField("経度 (Longitude)", _destinationLongitude);
        
        GUILayout.Space(10);
        
        // プリセットボタン
        GUILayout.Label("プリセット", EditorStyles.boldLabel);
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("東京駅→新宿駅"))
        {
            _originLatitude = 35.6812;
            _originLongitude = 139.7671;
            _destinationLatitude = 35.6895;
            _destinationLongitude = 139.6917;
        }
        if (GUILayout.Button("渋谷駅→原宿駅"))
        {
            _originLatitude = 35.6580;
            _originLongitude = 139.7016;
            _destinationLatitude = 35.6702;
            _destinationLongitude = 139.7026;
        }
        EditorGUILayout.EndHorizontal();
        
        GUILayout.Space(10);
        
        // === 取得ボタン ===
        GUI.enabled = !_isLoading;
        if (GUILayout.Button(_isLoading ? "取得中..." : "ルートを取得", GUILayout.Height(30)))
        {
            FetchRouteData();
        }
        GUI.enabled = true;
        
        GUILayout.Space(10);
        
        // === エラーメッセージ ===
        if (!string.IsNullOrEmpty(_errorMessage))
        {
            EditorGUILayout.HelpBox(_errorMessage, MessageType.Error);
            GUILayout.Space(10);
        }
        
        // === 結果表示 ===
        if (!string.IsNullOrEmpty(_encodedPolyline))
        {
            GUILayout.Label("=== ルート情報 ===", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("距離", $"{_distanceMeters}m ({_distanceMeters / 1000.0:F2}km)");
            EditorGUILayout.LabelField("所要時間", _duration);
            
            GUILayout.Space(10);
            
            GUILayout.Label("=== エンコードされたポリライン ===", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("クリップボードにコピー", GUILayout.Width(150)))
            {
                GUIUtility.systemCopyBuffer = _encodedPolyline;
                Debug.Log("Encoded polyline copied to clipboard!");
            }
            EditorGUILayout.LabelField($"文字数: {_encodedPolyline.Length}");
            EditorGUILayout.EndHorizontal();
            
            _scrollPosition = EditorGUILayout.BeginScrollView(_scrollPosition, GUILayout.Height(100));
            EditorGUILayout.TextArea(_encodedPolyline, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
            
            GUILayout.Space(10);
            
            GUILayout.Label("=== デコード結果 ===", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("座標点数", $"{_decodedPath.Count} points");
            
            if (GUILayout.Button("ファイルに保存", GUILayout.Height(25)))
            {
                SaveToFile();
            }
            
            GUILayout.Space(10);
            
            // 最初の5ポイントをプレビュー
            GUILayout.Label("座標プレビュー (最初の5ポイント)", EditorStyles.boldLabel);
            for (int i = 0; i < Mathf.Min(5, _decodedPath.Count); i++)
            {
                EditorGUILayout.LabelField($"Point {i}", 
                    $"Lat: {_decodedPath[i].latitude:F8}, Lng: {_decodedPath[i].longitude:F8}");
            }
            
            if (_decodedPath.Count > 5)
            {
                EditorGUILayout.LabelField("...", $"(残り {_decodedPath.Count - 5} ポイント)");
            }
        }
    }
    
    private async void FetchRouteData()
    {
        _isLoading = true;
        _errorMessage = "";
        _encodedPolyline = "";
        _decodedPath = null;
        
        try
        {
            const string url = "https://routes.googleapis.com/directions/v2:computeRoutes";
            const string fieldMask = "routes.polyline.encodedPolyline,routes.distanceMeters,routes.duration";
            
            // リクエストボディの作成
            var requestBody = new
            {
                origin = new { location = new { latLng = new { latitude = _originLatitude, longitude = _originLongitude } } },
                destination = new { location = new { latLng = new { latitude = _destinationLatitude, longitude = _destinationLongitude } } },
                travelMode = "WALK"
            };
            string jsonRequestBody = JsonConvert.SerializeObject(requestBody);
            
            Debug.Log($"[RouteDataExporter] Requesting route from ({_originLatitude}, {_originLongitude}) to ({_destinationLatitude}, {_destinationLongitude})");
            
            string jsonResponse = await GoogleApiHelper.SendPostRequest(url, jsonRequestBody, fieldMask);
            
            if (string.IsNullOrEmpty(jsonResponse))
            {
                _errorMessage = "APIからの応答がありませんでした。\nAPI Keyが正しく設定されているか確認してください。";
                _isLoading = false;
                Repaint();
                return;
            }
            
            NewRouteResponse routeResponse = JsonConvert.DeserializeObject<NewRouteResponse>(jsonResponse);
            
            if (routeResponse?.routes != null && routeResponse.routes.Count > 0)
            {
                var route = routeResponse.routes[0];
                _encodedPolyline = route.polyline.encodedPolyline;
                _distanceMeters = route.distanceMeters;
                _duration = route.duration;
                
                // デコード
                _decodedPath = ARNavigationManager.DecodePolyline(_encodedPolyline);
                
                Debug.Log($"[RouteDataExporter] Success! Distance: {_distanceMeters}m, Duration: {_duration}");
                Debug.Log($"[RouteDataExporter] Encoded polyline length: {_encodedPolyline.Length} characters");
                Debug.Log($"[RouteDataExporter] Decoded to {_decodedPath.Count} coordinate points");
            }
            else
            {
                _errorMessage = "有効なルートが見つかりませんでした。";
            }
        }
        catch (System.Exception ex)
        {
            _errorMessage = $"エラーが発生しました: {ex.Message}";
            Debug.LogError($"[RouteDataExporter] Error: {ex.Message}\n{ex.StackTrace}");
        }
        finally
        {
            _isLoading = false;
            Repaint();
        }
    }
    
    private void SaveToFile()
    {
        if (_decodedPath == null || _decodedPath.Count == 0)
        {
            EditorUtility.DisplayDialog("エラー", "保存するデータがありません。", "OK");
            return;
        }
        
        string defaultFileName = $"RouteData_{System.DateTime.Now:yyyyMMdd_HHmmss}.txt";
        string path = EditorUtility.SaveFilePanel("ルートデータを保存", "", defaultFileName, "txt");
        
        if (string.IsNullOrEmpty(path))
        {
            return; // キャンセルされた
        }
        
        try
        {
            using (System.IO.StreamWriter writer = new System.IO.StreamWriter(path, false, System.Text.Encoding.UTF8))
            {
                writer.WriteLine("=== ルート情報 ===");
                writer.WriteLine($"起点: 緯度 {_originLatitude:F8}, 経度 {_originLongitude:F8}");
                writer.WriteLine($"目的地: 緯度 {_destinationLatitude:F8}, 経度 {_destinationLongitude:F8}");
                writer.WriteLine($"距離: {_distanceMeters}m ({_distanceMeters / 1000.0:F3}km)");
                writer.WriteLine($"所要時間: {_duration}");
                writer.WriteLine($"生成日時: {System.DateTime.Now:yyyy年MM月dd日 HH:mm:ss}");
                writer.WriteLine();
                
                writer.WriteLine("=== エンコードされたポリライン ===");
                writer.WriteLine(_encodedPolyline);
                writer.WriteLine();
                writer.WriteLine($"文字数: {_encodedPolyline.Length}");
                writer.WriteLine();
                
                writer.WriteLine($"=== デコード結果 ({_decodedPath.Count} ポイント) ===");
                writer.WriteLine("Index | 緯度 (Latitude)  | 経度 (Longitude)");
                writer.WriteLine("------|------------------|------------------");
                
                for (int i = 0; i < _decodedPath.Count; i++)
                {
                    writer.WriteLine($"{i,5} | {_decodedPath[i].latitude,16:F8} | {_decodedPath[i].longitude,18:F8}");
                }
            }
            
            EditorUtility.DisplayDialog("保存完了", $"ファイルを保存しました:\n{path}", "OK");
            Debug.Log($"[RouteDataExporter] File saved: {path}");
            
            // ファイルを開く
            System.Diagnostics.Process.Start(path);
        }
        catch (System.Exception ex)
        {
            EditorUtility.DisplayDialog("エラー", $"ファイルの保存に失敗しました:\n{ex.Message}", "OK");
            Debug.LogError($"[RouteDataExporter] Save error: {ex.Message}");
        }
    }
}
