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

            // 距離を定期的にログ出力するコルーチンを開始
            StartCoroutine(DebugDistanceRoutine());
        }

        private bool _debugLogged = false;

        private void Update()
        {
            // Update処理は不要になりました。
            // 全てのLineRendererは _baseAnchor の子オブジェクトであり、
            // ローカル座標（EUN）で配置されているため、ARCoreが _baseAnchor の
            // ワールド座標・回転を自動補正すると、線も自動的に追従します。
        }

        private IEnumerator DebugDistanceRoutine()
        {
            while (true)
            {
                yield return new WaitForSeconds(3.0f);
                if (_baseAnchor != null && _lineDataList.Count > 0 && Camera.main != null)
                {
                    float minDist = float.MaxValue;
                    Vector3 closestPos = Vector3.zero;
                    
                    foreach (var line in _lineDataList)
                    {
                        if (line.Renderer != null && line.Renderer.positionCount > 0)
                        {
                            // useWorldSpace=false なので、GetPosition はローカル座標を返す。
                            // TransformPoint でワールド座標に変換してカメラからの距離を測る
                            Vector3 worldP0 = line.Renderer.transform.TransformPoint(line.Renderer.GetPosition(0));
                            float dist = Vector3.Distance(Camera.main.transform.position, worldP0);
                            if (dist < minDist)
                            {
                                minDist = dist;
                                closestPos = worldP0;
                            }
                        }
                    }
                    
                    Debug.Log($"[SidewalkARVisualizer] 最も近い歩道ラインまでの距離: {minDist:F1} m");
                    if (minDist > 50.0f)
                    {
                        Debug.LogWarning("[SidewalkARVisualizer] ラインが遠すぎます！カメラの描画限界（Far Clip）を超えているか、建物の裏にあるため見えない可能性が高いです。");
                    }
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
            // ベースアンカーを親に設定
            lineObj.transform.SetParent(_baseAnchor.transform, false);
            // ローカル座標と回転をリセット
            lineObj.transform.localPosition = Vector3.zero;
            lineObj.transform.localRotation = Quaternion.identity;

            var lr = lineObj.AddComponent<LineRenderer>();
            lr.positionCount = points.Count;
            lr.widthMultiplier = LineWidth;
            // ローカル座標系（ベースアンカー相対）で描画する
            lr.useWorldSpace = false;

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
                var mat = new Material(Shader.Find("Unlit/Transparent"));
                mat.mainTexture = CreateSolidTexture(lineColor);
                lr.material = mat;
            }

            lr.startColor = lineColor;
            lr.endColor = lineColor;

            double cosLat = System.Math.Cos(_baseLat * System.Math.PI / 180.0);
            double metersPerDegreeLng = MetersPerDegreeLat * cosLat;

            // 各ポイントのベースアンカーからのローカルEUNオフセットを計算
            for (int i = 0; i < points.Count; i++)
            {
                var target = points[i];
                double dLat = target.latitude - _baseLat;
                double dLng = target.longitude - _baseLng;

                float northOffset = (float)(dLat * MetersPerDegreeLat);
                float eastOffset = (float)(dLng * metersPerDegreeLng);

                // ベースアンカーのローカル空間は EUN (X=East, Y=Up, Z=North) にアライメントされている
                Vector3 localEunPos = new Vector3(eastOffset, HeightOffset, northOffset);
                lr.SetPosition(i, localEunPos);
            }

            _lineDataList.Add(new LineData { Renderer = lr, LatLngs = points });
        }
    }
}
