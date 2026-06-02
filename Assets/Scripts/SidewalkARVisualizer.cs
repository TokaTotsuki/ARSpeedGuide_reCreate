using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.XR.ARFoundation;
using Google.XR.ARCoreExtensions;
using Newtonsoft.Json;

namespace SidewalkVisualization
{
    /// <summary>
    /// デバッグ専用コンポーネント。
    /// StreamingAssets に置いた sidewalk JSON を読み込み、各緯度経度を
    /// ResolveAnchorOnTerrainAsync でワールド座標に変換して LineRenderer で描画します。
    /// type: "sidewalk"(緑)、"road_left"(青)、"road_right"(赤)
    /// </summary>
    public class SidewalkARVisualizer : MonoBehaviour
    {
        [Header("AR Components")]
        public ARAnchorManager AnchorManager;
        [Tooltip("設定しない場合は自動取得します")]
        public AREarthManager EarthManager;

        [Header("Visualization Settings")]
        [Tooltip("StreamingAssets 以下の JSON ファイル名")]
        public string JsonFileName = "sidewalk_data.json";
        [Tooltip("地形アンカー解決時の高さオフセット（メートル）")]
        public float HeightOffset = 0.2f;
        [Tooltip("ラインの太さ")]
        public float LineWidth = 0.3f;
        [Tooltip("LineRenderer に使用するマテリアル（未設定時は自動生成）")]
        public Material LineMaterial;
        [Tooltip("オフにすると可視化を無効化（デバッグ完了後に使用）")]
        public bool EnableVisualization = true;

        // JSON スキーマ定義 (SidewalkData.cs の共有スキーマと一致させる)
        [System.Serializable]
        private class LatLngPoint
        {
            public double latitude;
            public double longitude;
        }

        [System.Serializable]
        private class SidewalkLine
        {
            public string type;
            public List<LatLngPoint> points;
        }

        [System.Serializable]
        private class SidewalkDataContainer
        {
            public List<SidewalkLine> sidewalks;
        }

        private class LineData
        {
            public LineRenderer Renderer;
            public List<LatLngPoint> LatLngs;
        }

        private List<LineData> _lineDataList = new List<LineData>();
        private ARGeospatialAnchor _baseAnchor;
        private double _baseLat;
        private double _baseLng;
        private const double MetersPerDegreeLat = 111320.0;

        private void Start()
        {
            if (!EnableVisualization) return;
            if (AnchorManager == null)
            {
                Debug.LogError("[SidewalkARVisualizer] AnchorManager が設定されていません。");
                return;
            }
            StartCoroutine(LoadAndVisualize());
        }

        private IEnumerator LoadAndVisualize()
        {
            if (EarthManager == null)
            {
                EarthManager = FindObjectOfType<AREarthManager>();
            }

            if (EarthManager != null)
            {
                Debug.Log("[SidewalkARVisualizer] VPSのトラッキング完了を待機中...");
                while (EarthManager.EarthTrackingState != UnityEngine.XR.ARSubsystems.TrackingState.Tracking)
                {
                    yield return new WaitForSeconds(1.0f);
                }
                Debug.Log("[SidewalkARVisualizer] VPSのトラッキングを確認。読み込みを開始します。");
            }
            else
            {
                Debug.LogWarning("[SidewalkARVisualizer] AREarthManagerが見つかりません。トラッキング待機をスキップします。");
            }

            string path = Path.Combine(Application.streamingAssetsPath, JsonFileName);
            string json = "";

            using (var request = UnityWebRequest.Get(path))
            {
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"[SidewalkARVisualizer] JSON が見つかりません: {path}\n{request.error}");
                    yield break;
                }
                json = request.downloadHandler.text;
            }
            SidewalkDataContainer data = null;
            try
            {
                data = JsonConvert.DeserializeObject<SidewalkDataContainer>(json);
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[SidewalkARVisualizer] JSON 解析エラー: {ex.Message}");
                yield break;
            }

            if (data?.sidewalks == null || data.sidewalks.Count == 0)
            {
                Debug.LogWarning("[SidewalkARVisualizer] 描画するデータがありません。");
                yield break;
            }

            // 代表として現在地に1つだけ地形アンカーを配置する（ResourceExhausted回避のため）
            var pose = EarthManager.CameraGeospatialPose;
            var promise = AnchorManager.ResolveAnchorOnTerrainAsync(pose.Latitude, pose.Longitude, 0, Quaternion.identity);
            yield return promise;

            if (promise.Result.TerrainAnchorState == TerrainAnchorState.Success && promise.Result.Anchor != null)
            {
                _baseAnchor = promise.Result.Anchor;
                _baseLat = pose.Latitude;
                _baseLng = pose.Longitude;
                Debug.Log("[SidewalkARVisualizer] ベースアンカーの作成に成功しました。");
            }
            else
            {
                Debug.LogError("[SidewalkARVisualizer] ベースアンカーの作成に失敗しました。描画をスキップします。");
                yield break;
            }

            foreach (var line in data.sidewalks)
            {
                if (line.points.Count >= 2)
                {
                    CreateLineObject(line.points, line.type);
                }
            }

            Debug.Log($"[SidewalkARVisualizer] 描画完了: {_lineDataList.Count} ライン");
        }

        private bool _debugLogged = false;

        private void Update()
        {
            if (_baseAnchor == null || EarthManager == null) return;

            var pose = EarthManager.CameraGeospatialPose;
            double baseLat = _baseLat; // 固定したベース座標を使用
            double baseLng = _baseLng;
            Vector3 baseWorldPos = _baseAnchor.transform.position;

            // EUN→Unityワールド座標系への正しい変換
            // EunRotation = カメラローカル軸 → EUN軸 への回転
            // Camera.rotation = カメラローカル軸 → Unityワールド軸 への回転
            // よって EUN→World = Camera.rotation * Inverse(EunRotation)
            Quaternion eunToWorld = Camera.main.transform.rotation * Quaternion.Inverse(pose.EunRotation);

            double cosLat = System.Math.Cos(baseLat * System.Math.PI / 180.0);
            double metersPerDegreeLng = MetersPerDegreeLat * cosLat;

            // 毎フレーム、ベースアンカーとEUN→World回転を用いてLineRendererの座標を計算・更新する
            foreach (var lineData in _lineDataList)
            {
                if (lineData.Renderer != null && lineData.LatLngs != null)
                {
                    for (int i = 0; i < lineData.LatLngs.Count; i++)
                    {
                        var target = lineData.LatLngs[i];
                        double dLat = target.latitude - baseLat;
                        double dLng = target.longitude - baseLng;

                        float northOffset = (float)(dLat * MetersPerDegreeLat);
                        float eastOffset = (float)(dLng * metersPerDegreeLng);

                        // EUN (East, Up, North) のローカルオフセット
                        Vector3 eunOffset = new Vector3(eastOffset, HeightOffset, northOffset);
                        
                        // EUN→Unityワールド座標系に変換してベースアンカー位置に加算
                        Vector3 worldPos = baseWorldPos + (eunToWorld * eunOffset);
                        lineData.Renderer.SetPosition(i, worldPos);
                    }
                }
            }

            if (!_debugLogged && _lineDataList.Count > 0)
            {
                _debugLogged = true;
                var first = _lineDataList[0];
                if (first.Renderer != null && first.Renderer.positionCount > 0)
                {
                    Vector3 p0 = first.Renderer.GetPosition(0);
                    Vector3 cam = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
                    float dist = Vector3.Distance(p0, cam);
                    Debug.Log($"[SidewalkARVisualizer] 位置計算デバッグ: baseWorldPos={baseWorldPos}, 最初のライン先頭={p0}, カメラ位置={cam}, カメラとの距離={dist:F1}m");
                    Debug.Log($"[SidewalkARVisualizer] ベース緯度経度=({baseLat:F6}, {baseLng:F6}), 最初のポイント緯度経度=({first.LatLngs[0].latitude:F6}, {first.LatLngs[0].longitude:F6})");
                }
            }
        }

        /// <summary>
        /// 指定色で1x1ピクセルの単色テクスチャを生成する
        /// </summary>
        private Texture2D CreateSolidTexture(Color color)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }

        private void CreateLineObject(List<LatLngPoint> points, string type)
        {
            var lineObj = new GameObject($"SidewalkDebug_{type}_{_lineDataList.Count}");
            lineObj.transform.SetParent(this.transform, false);

            var lr = lineObj.AddComponent<LineRenderer>();
            lr.positionCount = points.Count;
            lr.widthMultiplier = LineWidth;
            lr.useWorldSpace = true;

            // タイプごとに色を決定
            Color lineColor;
            switch (type)
            {
                case "sidewalk":   lineColor = Color.green;  break;
                case "road_left":  lineColor = Color.blue;   break;
                case "road_right": lineColor = Color.red;    break;
                default:           lineColor = Color.yellow; break;
            }

            // マテリアルを設定
            if (LineMaterial != null)
            {
                var mat = new Material(LineMaterial);
                mat.color = lineColor;
                lr.material = mat;
            }
            else
            {
                // Unlit/Transparent は _Color プロパティを持たないため、
                // 単色テクスチャを生成して mainTexture に設定する
                var mat = new Material(Shader.Find("Unlit/Transparent"));
                mat.mainTexture = CreateSolidTexture(lineColor);
                lr.material = mat;
            }

            // LineRenderer の色設定（Gradient）も併用して確実に色を出す
            lr.startColor = lineColor;
            lr.endColor = lineColor;

            _lineDataList.Add(new LineData { Renderer = lr, LatLngs = points });
        }
    }
}
