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
        public float LineWidth = 0.05f;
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

        // コルーチン間で解決結果を渡すためのコンテナ
        private class ResolveResult
        {
            public bool Success;
            public ARGeospatialAnchor Anchor;
        }

        private class LineData
        {
            public LineRenderer Renderer;
            public List<ARGeospatialAnchor> Anchors;
        }

        private List<LineData> _lineDataList = new List<LineData>();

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

            foreach (var line in data.sidewalks)
            {
                var anchors = new List<ARGeospatialAnchor>();
                foreach (var latLng in line.points)
                {
                    // 解決結果を受け取るコンテナを渡してコルーチンを実行
                    var result = new ResolveResult();
                    yield return StartCoroutine(ResolveLatLngToWorld(latLng.latitude, latLng.longitude, result));

                    if (result.Success && result.Anchor != null)
                    {
                        anchors.Add(result.Anchor);
                    }
                    else
                    {
                        Debug.LogWarning($"[SidewalkARVisualizer] 座標解決失敗: ({latLng.latitude:F6}, {latLng.longitude:F6})");
                    }
                }

                if (anchors.Count >= 2)
                {
                    CreateLineObject(anchors, line.type);
                }
            }

            Debug.Log($"[SidewalkARVisualizer] 描画完了: {_lineDataList.Count} ライン");
        }

        private void Update()
        {
            // 毎フレーム、アンカーの最新のワールド座標に合わせてLineRendererを更新する
            foreach (var lineData in _lineDataList)
            {
                if (lineData.Renderer != null && lineData.Anchors != null)
                {
                    for (int i = 0; i < lineData.Anchors.Count; i++)
                    {
                        if (lineData.Anchors[i] != null)
                        {
                            lineData.Renderer.SetPosition(i, lineData.Anchors[i].transform.position);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 緯度経度を地形アンカー経由でワールド座標に変換する。
        /// 結果は result オブジェクトに書き込む（yield return では値型を返せないため）。
        /// </summary>
        private IEnumerator ResolveLatLngToWorld(double latitude, double longitude, ResolveResult result)
        {
            var promise = AnchorManager.ResolveAnchorOnTerrainAsync(latitude, longitude, HeightOffset, Quaternion.identity);
            yield return promise;
            var res = promise.Result;

            if (res.TerrainAnchorState == TerrainAnchorState.Success && res.Anchor != null)
            {
                result.Success = true;
                result.Anchor = res.Anchor;
                // 注意: ARGeospatialAnchorは継続的に座標を補正するため破棄してはいけない
            }
            else
            {
                result.Success = false;
            }
        }

        private void CreateLineObject(List<ARGeospatialAnchor> anchors, string type)
        {
            var lineObj = new GameObject($"SidewalkDebug_{type}_{_lineDataList.Count}");
            lineObj.transform.SetParent(this.transform, false);

            var lr = lineObj.AddComponent<LineRenderer>();
            lr.positionCount = anchors.Count;
            // 初期位置を設定
            for (int i = 0; i < anchors.Count; i++)
            {
                lr.SetPosition(i, anchors[i].transform.position);
            }
            lr.widthMultiplier = LineWidth;
            lr.useWorldSpace = true;

            // マテリアルを設定（未設定時は自動生成）
            var mat = LineMaterial != null
                ? new Material(LineMaterial)
                : new Material(Shader.Find("Unlit/Color"));
            lr.material = mat;

            // タイプごとに色分け
            switch (type)
            {
                case "sidewalk":   mat.color = Color.green; break;
                case "road_left":  mat.color = Color.blue;  break;
                case "road_right": mat.color = Color.red;   break;
                default:           mat.color = Color.white; break;
            }

            if (mat.HasProperty("_MainTex") && mat.mainTexture != null)
            {
                lr.textureMode = LineTextureMode.Tile;
                mat.mainTextureScale = new Vector2(1f, 1f);
            }

            _lineDataList.Add(new LineData { Renderer = lr, Anchors = anchors });
        }
    }
}
