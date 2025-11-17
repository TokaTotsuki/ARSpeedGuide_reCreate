// ARNavigationManager.cs (Step 2: Find Place & Get Route)
using System.Threading.Tasks;
using System.Collections;
using System.Collections.Generic; // Listを使用するために追加
using UnityEngine;
using UnityEngine.UI;
using Newtonsoft.Json;
using Google.XR.ARCoreExtensions; // ARCore Extensionsを追加
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using TMPro; // TextMeshProの名前空間を追加

public class ARNavigationManager : MonoBehaviour
{
    [Header("AR Components")]
    public AREarthManager EarthManager;
    public ARAnchorManager AnchorManager; // アンカーを管理するために追加
    [Header("Route Visualization")]
    public GameObject AnchorPrefab; // 経路上のポイントを示すためのプレハブ

    [Header("UI Elements")]
    public TMP_InputField DestinationInputField; // TMP_InputFieldに変更
    public Button NavigateButton;
    public TMP_Text StatusText; // TMP_Textに変更

    // 検索結果を保持する変数
    private NewPlace _foundPlace;
    private ARGeospatialAnchor _currentLocationAnchor; // 現在地を示すアンカーを保持する変数
    private List<ARGeospatialAnchor> _routeAnchors = new List<ARGeospatialAnchor>(); // 生成したアンカーを保持するリスト

    private void Start()
    {
        // ボタンにクリックイベントを登録
        NavigateButton.onClick.AddListener(OnNavigateButtonClick);
    }

    /// <summary>
    /// ナビゲーション開始ボタンがクリックされたときの処理
    /// </summary>
    private void OnNavigateButtonClick()
    {
        string destination = DestinationInputField.text;
        if (string.IsNullOrEmpty(destination))
        {
            SetStatusText("目的地を入力してください。");
            return;
        }

        // 非同期でナビゲーション処理を開始
        StartCoroutine(StartNavigationFlow(destination));
    }

    /// <summary>
    /// 場所検索からルート取得までの一連の流れを処理します。
    /// </summary>
    private IEnumerator StartNavigationFlow(string searchText)
    {
        // Step 1: 場所を検索
        var findPlaceTask = FindPlace(searchText);
        yield return new WaitUntil(() => findPlaceTask.IsCompleted);
        _foundPlace = findPlaceTask.Result;

        if (_foundPlace == null)
        {
            // エラーメッセージはFindPlace内で設定される
            yield break;
        }

        // Step 2: ルートを取得
        yield return StartCoroutine(GetRouteAndLog(_foundPlace));
    }

    /// <summary>
    /// Places API (New) を使用して場所を検索します。
    /// </summary>
    private async Task<NewPlace> FindPlace(string searchText)
    {
        SetStatusText($"「{searchText}」を検索中...");

        const string url = "https://places.googleapis.com/v1/places:searchText";
        string requestBody = $"{{\"textQuery\": \"{searchText}\"}}";
        const string fieldMask = "places.id,places.displayName,places.location";

        string jsonResponse = await GoogleApiHelper.SendPostRequest(url, requestBody, fieldMask);

        if (string.IsNullOrEmpty(jsonResponse))
        {
            SetStatusText("APIからの応答がありませんでした。");
            return null;
        }

        try
        {
            var searchResponse = JsonConvert.DeserializeObject<NewPlaceSearchResponse>(jsonResponse);
            if (searchResponse.places != null && searchResponse.places.Count > 0)
            {
                var firstPlace = searchResponse.places[0];
                string successMessage = $"場所を発見: {firstPlace.displayName.text}\n" +
                                      $"ID: {firstPlace.id}\n" +
                                      $"緯度: {firstPlace.location.latitude}, 経度: {firstPlace.location.longitude}";
                SetStatusText(successMessage);
                return firstPlace;
            }
            else
            {
                SetStatusText("有効な場所が見つかりませんでした。");
                return null;
            }
        }
        catch (System.Exception ex)
        {
            SetStatusText($"JSONの解析に失敗しました: {ex.Message}");
            Debug.LogError($"[JSON Error] Failed to deserialize place search response: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Routes API を使用してルートを取得し、結果をログに出力します。
    /// </summary>
    private IEnumerator GetRouteAndLog(NewPlace destinationPlace)
    {
        SetStatusText("ルートを検索中...\n(トラッキング状態を確認中)");

        // [Debug] EarthManagerのnullチェック
        if (EarthManager == null)
        {
            SetStatusText("エラー: EarthManagerが設定されていません。");
            Debug.LogError("[Error] EarthManager is not set in the inspector.");
            yield break;
        }

        // ARSessionがトラッキング状態になるまで待機
        while (ARSession.state != ARSessionState.SessionTracking)
        {
            SetStatusText($"ARセッションの準備を待っています... 状態: {ARSession.state}");
            yield return null;
        }

        // Geospatialモードがプロジェクト設定で有効になっているか確認
        var arCoreExtensions = FindObjectOfType<ARCoreExtensions>();
        if (arCoreExtensions == null)
        {
            SetStatusText("エラー: ARCoreExtensionsコンポーネントがシーンに見つかりません。");
            Debug.LogError("[Error] ARCoreExtensions component not found in scene.");
            yield break;
        }

        if (arCoreExtensions.ARCoreExtensionsConfig.GeospatialMode == GeospatialMode.Disabled)
        {
            SetStatusText("エラー: Geospatialモードが無効です。\n[Project Settings] > [XR] > [ARCore Extensions]で有効にしてください。");
            Debug.LogError("[Error] Geospatial mode is disabled in ARCoreExtensionsConfig.");
            yield break;
        }

        // EarthManagerがEnabledになるまで待機 (内部初期化エラーをハンドル)
        float earthManagerCheckTimeout = 10.0f;
        float earthManagerTimer = 0.0f;
        bool isEarthManagerReady = false;

        while (earthManagerTimer < earthManagerCheckTimeout)
        {
            earthManagerTimer += Time.deltaTime;
            if (EarthManager.EarthState == EarthState.Enabled)
            {
                isEarthManagerReady = true;
                break; // 準備完了
            }
            
            // 1秒ごとに状態を更新
            if (Mathf.FloorToInt(earthManagerTimer) != Mathf.FloorToInt(earthManagerTimer - Time.deltaTime))
            {
                SetStatusText($"EarthManagerの準備を待っています... ({Mathf.FloorToInt(earthManagerCheckTimeout - earthManagerTimer)}秒)");
            }

            yield return null;
        }

        if (!isEarthManagerReady)
        {
            SetStatusText($"Geospatialモードの有効化に失敗しました。状態: {EarthManager.EarthState}");
            Debug.LogError($"[Error] EarthManager is not enabled. State: {EarthManager.EarthState}");
            yield break;
        }

        // EarthManagerのトラッキング状態が 'Tracking' になるまで最大10秒待機
        float timeout = 10.0f;
        float timer = 0.0f;
        while (EarthManager.EarthTrackingState != TrackingState.Tracking)
        {
            timer += Time.deltaTime;

            // HACK: ループ内の状態を毎フレームログに出力してデバッグ
            Debug.Log($"[Debug] Checking Tracking State... Timer: {timer:F2}s, State: {EarthManager.EarthTrackingState}");

            if (timer > timeout)
            {
                SetStatusText($"現在地の取得に失敗。\nタイムアウトしました。\n現在のトラッキング状態: {EarthManager.EarthTrackingState}");
                yield break;
            }

            // 1秒ごとに状態を更新
            if (Mathf.FloorToInt(timer) != Mathf.FloorToInt(timer - Time.deltaTime))
            {
                SetStatusText($"トラッキング状態を確認中... ({Mathf.FloorToInt(timeout - timer)}秒)\n状態: {EarthManager.EarthTrackingState}");
            }

            yield return null; // 1フレーム待機
        }


        SetStatusText("ルートを検索中...\n(現在地の精度を向上中)");

        // 現在地の精度が目標値 (20m) に達するまで最大15秒待機
        const float accuracyGoal = 20.0f;
        const float accuracyTimeout = 15.0f;
        float accuracyTimer = 0.0f;
        GeospatialPose currentPose = EarthManager.CameraGeospatialPose;

        while (currentPose.HorizontalAccuracy > accuracyGoal || currentPose.HorizontalAccuracy == 0)
        {
            accuracyTimer += Time.deltaTime;
            if (accuracyTimer > accuracyTimeout)
            {
                SetStatusText($"現在地の精度が不十分です。\nタイムアウトしました (15秒).\n現在の水平精度: {currentPose.HorizontalAccuracy:F1}m");
                Debug.LogWarning($"[Warning] Low horizontal accuracy after timeout: {currentPose.HorizontalAccuracy}");
                yield break;
            }

            // 1秒ごとに状態を更新
            if (Mathf.FloorToInt(accuracyTimer) != Mathf.FloorToInt(accuracyTimer - Time.deltaTime))
            {
                SetStatusText($"現在地の精度を向上中... ({Mathf.FloorToInt(accuracyTimeout - accuracyTimer)}秒)\n現在の水平精度: {currentPose.HorizontalAccuracy:F1}m");
            }

            yield return null; // 1フレーム待機
            currentPose = EarthManager.CameraGeospatialPose; // ポーズを更新
        }

        SetStatusText($"現在地の取得に成功！\n水平精度: {currentPose.HorizontalAccuracy:F1}m");
        yield return new WaitForSeconds(1.0f); // ユーザーがメッセージを読めるように少し待機

        // 現在地にアンカーを設置
        yield return StartCoroutine(PlaceAnchorAtCurrentLocation(currentPose));

        const string url = "https://routes.googleapis.com/directions/v2:computeRoutes";
        const string fieldMask = "routes.polyline.encodedPolyline";

        // リクエストボディの作成
        var requestBody = new
        {
            origin = new { location = new { latLng = new { latitude = currentPose.Latitude, longitude = currentPose.Longitude } } },
            destination = new { location = new { latLng = destinationPlace.location } },
            travelMode = "WALK"
        };
        string jsonRequestBody = JsonConvert.SerializeObject(requestBody);
        
        SetStatusText("ルートを検索中...\n(APIへリクエスト送信)");
        var postRequestTask = GoogleApiHelper.SendPostRequest(url, jsonRequestBody, fieldMask);
        yield return new WaitUntil(() => postRequestTask.IsCompleted);
        string jsonResponse = postRequestTask.Result;

        if (string.IsNullOrEmpty(jsonResponse))
        {
            SetStatusText("ルートAPIからの応答がありませんでした。");
            yield break;
        }

        NewRouteResponse routeResponse = null;
        try
        {
            routeResponse = JsonConvert.DeserializeObject<NewRouteResponse>(jsonResponse);
        }
        catch (System.Exception ex)
        {
            SetStatusText($"ルートJSONの解析に失敗: {ex.Message}");
            Debug.LogError($"[JSON Error] Failed to deserialize route response: {ex.Message}");
            yield break;
        }

        if (routeResponse?.routes != null && routeResponse.routes.Count > 0)
        {
            var encodedPolyline = routeResponse.routes[0].polyline.encodedPolyline;
            SetStatusText($"ルートを発見！ ポリラインの先頭: {encodedPolyline.Substring(0, 30)}...");

            // ポリラインをデコードしてARアンカーを設置
            List<LatLng> decodedPath = DecodePolyline(encodedPolyline);
            SetStatusText($"{decodedPath.Count}個のポイントからなるルートをAR空間に描画します。");
            yield return StartCoroutine(DrawRoute(decodedPath));

            Debug.Log($"[Route Success] Encoded Polyline: {encodedPolyline}");
        }
        else
        {
            SetStatusText("有効なルートが見つかりませんでした。");
        }
    }

    /// <summary>
    /// UIのステータステキストを更新します。
    /// </summary>
    private void SetStatusText(string message)
    {
        Debug.Log(message);
        if (StatusText != null)
        {
            StatusText.text = message;
        }
    }

    /// <summary>
    /// Googleのエンコードされたポリライン文字列を緯度経度のリストにデコードします。
    /// </summary>
    /// <param name="encodedPolyline">エンコードされたポリライン文字列</param>
    /// <returns>デコードされた緯度経度のリスト</returns>
    public static List<LatLng> DecodePolyline(string encodedPolyline)
    {
        if (string.IsNullOrEmpty(encodedPolyline))
            return new List<LatLng>();

        var poly = new List<LatLng>();
        int index = 0, len = encodedPolyline.Length;
        int lat = 0, lng = 0;

        while (index < len)
        {
            int b, shift = 0, result = 0;
            do
            {
                b = encodedPolyline[index++] - 63;
                result |= (b & 0x1f) << shift;
                shift += 5;
            } while (b >= 0x20);
            int dlat = ((result & 1) != 0 ? ~(result >> 1) : (result >> 1));
            lat += dlat;

            shift = 0;
            result = 0;
            do
            {
                b = encodedPolyline[index++] - 63;
                result |= (b & 0x1f) << shift;
                shift += 5;
            } while (b >= 0x20);
            int dlng = ((result & 1) != 0 ? ~(result >> 1) : (result >> 1));
            lng += dlng;

            poly.Add(new LatLng
            {
                latitude = (double)lat / 1e5,
                longitude = (double)lng / 1e5
            });
        }
        return poly;
    }

    /// <summary>
    /// デコードされたルートパスに基づいて、AR空間にアンカーを設置します。
    /// </summary>
    /// <param name="routePath">緯度経度のリスト</param>
    private IEnumerator DrawRoute(List<LatLng> routePath)
    {
        if (AnchorPrefab == null)
        {
            Debug.LogError("AnchorPrefabが設定されていません。");
            yield break;
        }
        // 既存のアンカーをクリア
        foreach (var anchor in _routeAnchors)
        {
            Destroy(anchor.gameObject);
        }
        _routeAnchors.Clear();

        var createdAnchorCount = 0;

        // パス上の各ポイントにアンカーを作成
        foreach (var point in routePath)
        {
            // 地形データに基づいてアンカーを解決
            // 高さを地形から1m浮かせる。回転は常に真上を向くように固定する。
            var promise = AnchorManager.ResolveAnchorOnTerrainAsync(point.latitude, point.longitude, 1.0, Quaternion.identity);
            yield return promise;
            var result = promise.Result;

            if (result.Anchor != null)
            {
                // アンカーの位置にプレハブをインスタンス化
                Instantiate(AnchorPrefab, result.Anchor.transform);
                _routeAnchors.Add(result.Anchor);
                createdAnchorCount++;
            }
            else
            {
                Debug.LogWarning($"[DrawRoute] Failed to resolve anchor for point ({point.latitude}, {point.longitude}). Status: {result.TerrainAnchorState}");
            }
        }

        if (createdAnchorCount > 0) {
            SetStatusText($"{createdAnchorCount}個のアンカーをAR空間に配置しました。");
            Debug.Log($"[DrawRoute] Successfully created {createdAnchorCount} anchors.");
        } else {
            SetStatusText("アンカーの作成に失敗しました。ログを確認してください。");
            Debug.LogError("[DrawRoute] Failed to create any anchors.");
        }
    }

    /// <summary>
    /// 現在地にアンカーを設置します。
    /// </summary>
    /// <param name="pose">設置する場所のGeospatialPose</param>
    private IEnumerator PlaceAnchorAtCurrentLocation(GeospatialPose pose)
    {
        // 既存の現在地アンカーがあれば削除
        if (_currentLocationAnchor != null) // _currentLocationAnchorがnullでないことを確認
        {
            Destroy(_currentLocationAnchor.gameObject);
        }
        _currentLocationAnchor = null; // 参照をクリア

        if (AnchorPrefab == null)
        {
            Debug.LogError("AnchorPrefabが設定されていません。");
            yield break;
        }

        // 地形データに基づいてアンカーを解決
        // 高さを地形から1m浮かせる。回転は常に真上を向くように固定する。
        // カメラの向き(pose.EunRotation)は使用しない。
        var promise = AnchorManager.ResolveAnchorOnTerrainAsync(pose.Latitude, pose.Longitude, 1.0, Quaternion.identity);
        yield return promise;
        var result = promise.Result;

        if (result.Anchor != null)
        {
            _currentLocationAnchor = result.Anchor;
            Instantiate(AnchorPrefab, _currentLocationAnchor.transform);
            Debug.Log($"[Anchor] 現在地にアンカーを配置しました (Lat: {pose.Latitude}, Lng: {pose.Longitude}, Alt: {pose.Altitude})");
        }
        else
        {
            Debug.LogWarning($"[Anchor] 現在地のアンカー解決に失敗しました。 Status: {result.TerrainAnchorState}");
        }
    }
}
