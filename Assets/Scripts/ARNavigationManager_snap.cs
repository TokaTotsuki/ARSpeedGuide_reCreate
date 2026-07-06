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
using Unity.XR.CoreUtils; // XROriginのため
using TMPro; // TextMeshProの名前空間を追加

public class ARNavigationManager_snap : MonoBehaviour
{
    [Header("AR Components")]
    public AREarthManager EarthManager;
    public ARAnchorManager AnchorManager; // アンカーを管理するために追加
    [Header("Route Visualization")]
    public GameObject AnchorPrefab; // 経路上のポイントを示すためのプレハブ
    public GameObject LineObject; // LineRendererを持つGameObject

    [Header("UI Elements")]
    public TMP_InputField DestinationInputField;
    public Button NavigateButton;
    public Button StartMovementButton;
    public TMP_Dropdown SpeedDropdown;
    public TMP_InputField DurationInputField; // 所要時間（読み取り専用・非表示）
    public TMP_Text StatusText;
    public TMP_Text RouteInfoText;
    public TMP_Dropdown ModeDropdown;

    [Header("Arrival Time Input")]
    [Tooltip("到着時刻の時（0-23）を選択するDropdown")]
    public TMP_Dropdown ArrivalHourDropdown;
    [Tooltip("到着時刻の分（0/5/10...55）を選択するDropdown")]
    public TMP_Dropdown ArrivalMinuteDropdown;
    
    [Header("Sidewalk Snapping")]
    [Tooltip("同じGameObjectにアタッチしたSidewalkSnapper_fromJSONをセット")]
    public SidewalkSnapper_fromJSON SidewalkSnapper;



    [Header("Navigation Settings")]
    public float MaxDistanceFromUser = 10.0f; // ユーザーから離れすぎと判断する距離（メートル）
    public float ResumeDistanceFromUser = 6.0f; // 一時停止後に移動を再開する距離（メートル）
    public float MinDistanceFromUser = 3.0f; // ユーザーに追い越されそうと判断する距離（メートル）
    public float SpeedBoostMultiplier = 2.0f; // 追い越され防止時の速度倍率
    public float BaseWalkAnimationSpeed = 1.2f; // アニメーション速度の基準となる移動速度（m/s）

    [Header("Overtake Settings")]
    [Tooltip("ユーザーがキャラよりこの距離以上前に出たら「追い越し」と判定（経路上距離 m）")]
    public float OvertakeDistanceThreshold = 2.0f;
    [Tooltip("追い越され時のブースト倍率（指定時間内に追いつかなければワープする）")]
    public float OvertakeBoostMultiplier = 3.0f;
    [Tooltip("ブーストしてもこの秒数内に追いつかなければワープする（秒）")]
    public float WarpAfterSeconds = 4.0f;
    [Tooltip("ワープ後のキャラクター位置: 現在速度でこの秒数分先（秒）")]
    public float WarpLeadSeconds = 5.0f;

    // 検索結果を保持する変数
    private NewPlace _foundPlace;
    private ARGeospatialAnchor _currentLocationAnchor; // 現在地を示すアンカーを保持する変数
    private GameObject _currentLocationCharacter; // 現在地に配置された初期キャラクターオブジェクト
    private List<ARGeospatialAnchor> _routeAnchors = new List<ARGeospatialAnchor>(); // 生成したアンカーを保持するリスト

    [Header("Route Dot Settings")]
    [Tooltip("ドット間の距離（メートル）")]
    public float DotSpacing = 1.0f;
    [Tooltip("各ドットの直径（メートル）")]
    public float DotSize = 0.25f;
    [Tooltip("ドットの色")]
    public Color DotColor = new Color(0.4f, 0.7f, 1f, 0.85f); // 明るい水色

    private ParticleSystem _routeParticleSystem;
    private ParticleSystemRenderer _routeParticleRenderer;
    private Material _dotMaterial;

    // 移動システム関連
    private List<Vector3> _routePoints = new List<Vector3>(); // ルートのワールド座標ポイント
    private bool _isMoving = false; // 移動中フラグ
    private float _currentRouteProgress = 0f; // ルート進行度 (0.0-1.0)
    private float _moveSpeed = 1.0f; // 移動速度 (m/s)
    private int _routeDistanceMeters = 0; // ルート総距離
    private string _routeDuration = ""; // 推定移動時間
    private GameObject _movingPrefab; // 移動中のプレハブオブジェクト
    private Animator _movingAnimator; // 移動用プレハブのAnimator（任意）
    

    // ナビゲーションモード関連
    private NavigationMode _currentMode = NavigationMode.Guide;
    private bool _isPaused = false;
    private float _baseSpeed = 1.0f;
    private System.DateTime _plannedArrivalTime;
    private int _pausedTimeSeconds = 0;
    private float _pauseStartTime = 0f;
    private LastManualInput _lastManualInput = LastManualInput.None;

    // リルート関連
    private NewPlace _currentDestination;            // リルート時に再利用する目的地
    private List<LatLng> _currentRouteLatLngs;       // 経路外れ判定用（緯度経度で保持）
    private const float RerouteThreshold = 8f;       // リルート発動距離 (m)
    private const float RerouteCooldown  = 30f;      // 連続リルート防止クールダウン (秒)
    private float _lastRerouteTime = -999f;
    private bool  _isRerouting = false;

    // 追い越し検知関連
    private bool  _isOvertaking = false;        // 追い越しブースト中フラグ
    private float _overtakeStartTime = 0f;      // 追い越し開始時刻


    private void Start()
    {
        // ボタンにクリックイベントを登録
        NavigateButton.onClick.AddListener(OnNavigateButtonClick);
        StartMovementButton.onClick.AddListener(OnStartMovementClick);


        // 初期UI状態設定
        StartMovementButton.interactable = false;
        // 速度ドロップダウンの初期化
        InitSpeedDropdown();

        // 到着時刻ドロップダウンの初期化
        InitArrivalTimeDropdowns();
        
        // モード選択UIの初期化
        if (ModeDropdown != null)
        {
            ModeDropdown.ClearOptions();
            ModeDropdown.AddOptions(new System.Collections.Generic.List<string> { "道案内モード", "時間厳守モード" });
            ModeDropdown.value = 0;
            ModeDropdown.onValueChanged.AddListener(OnModeChanged);
        }

        // 経路外れリルートのコルーチンを開始
        StartCoroutine(CheckOffRoute());

        // ParticleSystem によるルートドット表示の初期化
        InitRouteParticleSystem();

        // LineObject がシーンに残っている場合は非表示にする（不使用）
        if (LineObject != null)
        {
            LineObject.SetActive(false);
            Debug.Log("[Start] LineObject を非表示にしました（ParticleSystem に移行済み）");
        }


        // AR Occlusion Managerの診断
        CheckOcclusionManager();
    }
    
    /// <summary>
    /// AR Occlusion Managerの設定を確認
    /// </summary>
    private void CheckOcclusionManager()
    {
        var occlusionManager = FindObjectOfType<AROcclusionManager>();
        if (occlusionManager != null)
        {
            Debug.Log($"[Occlusion] AROcclusionManager found. RequestedEnvironmentDepthMode: {occlusionManager.requestedEnvironmentDepthMode}");
            Debug.Log($"[Occlusion] CurrentEnvironmentDepthMode: {occlusionManager.currentEnvironmentDepthMode}");
            
            // Subsystemが存在する場合、サポート情報を表示
            if (occlusionManager.subsystem != null)
            {
                Debug.Log($"[Occlusion] Subsystem running: {occlusionManager.subsystem.running}");
            }
        }
        else
        {
            Debug.LogWarning("[Occlusion] AROcclusionManager not found in scene. Add it to XR Origin for occlusion support.");
        }
        
        // AR Streetscape Geometry Managerの確認（Occlusion用に必要）
        var streetscapeManager = FindObjectOfType<ARStreetscapeGeometryManager>();
        if (streetscapeManager != null)
        {
            Debug.Log("[Occlusion] ARStreetscapeGeometryManager found - required for building/terrain occlusion.");
        }
        else
        {
            Debug.LogWarning("[Occlusion] ARStreetscapeGeometryManager NOT FOUND! This is required for proper occlusion.");
            Debug.LogWarning("[Occlusion] Please add ARStreetscapeGeometryManager component to XR Origin.");
            Debug.LogWarning("[Occlusion] Reference: https://tech.fusic.co.jp/posts/2024-03-01-unity-arcore-geospatial-api/ section 5.1");
        }
    }

    private void Update()
    {
        // ルートアンカーがあれば、毎フレームLineRendererを更新
        UpdateRouteParticles();
        
        // 移動システムの更新
        if (_isMoving && _movingPrefab != null && _routePoints.Count > 1)
        {
            UpdateMovement();
        }
        
        // デバッグ: 現在地アンカーの位置を定期的にログ出力（5秒ごと）
        if (_currentLocationAnchor != null && Time.frameCount % 300 == 0)
        {
            Debug.Log($"[Debug] Current Location Anchor World Position: {_currentLocationAnchor.transform.position}");
            
            // アンカーの親や座標系の確認
            Debug.Log($"[Debug] Anchor Parent: {(_currentLocationAnchor.transform.parent != null ? _currentLocationAnchor.transform.parent.name : "None")}");
            Debug.Log($"[Debug] Anchor TrackingState: {_currentLocationAnchor.trackingState}");
            
            var pose = EarthManager.CameraGeospatialPose;
            Debug.Log($"[Debug] Camera Geospatial Pose - Lat: {pose.Latitude:F6}, Lng: {pose.Longitude:F6}, Tracking: {EarthManager.EarthTrackingState}");
            
            // カメラの位置と回転
            var camera = Camera.main;
            Debug.Log($"[Debug] Camera World Position: {camera.transform.position}, Rotation: {camera.transform.eulerAngles}");
            Debug.Log($"[Debug] Camera Parent: {(camera.transform.parent != null ? camera.transform.parent.name : "None")}");
            
            // カメラからの相対位置を計算
            Vector3 relativePos = _currentLocationAnchor.transform.position - camera.transform.position;
            Vector3 cameraForward = camera.transform.forward;
            float angle = Vector3.Angle(cameraForward, relativePos);
            Debug.Log($"[Debug] Anchor relative to camera: Distance={relativePos.magnitude:F1}m, Angle={angle:F1}°, Direction={(relativePos.x > 0 ? "Right" : "Left")}/{(relativePos.z > 0 ? "Forward" : "Back")}");
            
            // 重要: アンカーが固定されているかの追加確認
            Debug.Log($"[World Fix Check] Anchor world position should remain constant when camera moves");
        }
        
        // デバッグ: 最初のルートアンカーの視認性チェック（10秒ごと）
        if (_routeAnchors != null && _routeAnchors.Count > 0 && Time.frameCount % 600 == 0)
        {
            var firstAnchor = _routeAnchors[0];
            Vector3 relativePos = firstAnchor.transform.position - Camera.main.transform.position;
            Vector3 cameraForward = Camera.main.transform.forward;
            float angle = Vector3.Angle(cameraForward, relativePos);
            bool inView = angle < 60f; // カメラ視野角内かチェック（仮定: 60度）
            Debug.Log($"[Debug] First route anchor: Distance={relativePos.magnitude:F1}m, Angle={angle:F1}°, InView={inView}, Position={firstAnchor.transform.position}");
        }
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

        // Geospatial状態の事前チェック
        if (EarthManager != null)
        {
            Debug.Log($"[PreCheck] EarthState: {EarthManager.EarthState}, TrackingState: {EarthManager.EarthTrackingState}");
            var pose = EarthManager.CameraGeospatialPose;
            Debug.Log($"[PreCheck] Current Pose - Lat: {pose.Latitude:F6}, Lng: {pose.Longitude:F6}, Accuracy: {pose.HorizontalAccuracy}m");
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
        // リルート用に目的地を保存
        _currentDestination = destinationPlace;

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
            
            // 詳細な診断情報を出力
            var arCoreExtensionsComponent = FindObjectOfType<ARCoreExtensions>();
            if (arCoreExtensionsComponent != null && arCoreExtensionsComponent.ARCoreExtensionsConfig != null)
            {
                Debug.LogError($"[Diagnostic] Geospatial Mode: {arCoreExtensionsComponent.ARCoreExtensionsConfig.GeospatialMode}");
                Debug.LogError($"[Diagnostic] Cloud Anchor Mode: {arCoreExtensionsComponent.ARCoreExtensionsConfig.CloudAnchorMode}");
                Debug.LogError($"[Diagnostic] API Key in config exists: {arCoreExtensionsComponent.ARCoreExtensionsConfig != null}");
            }
            else
            {
                Debug.LogError("[Diagnostic] ARCoreExtensionsConfig is null!");
            }
            
            // ネットワーク接続確認
            Debug.LogError($"[Diagnostic] Internet Reachability: {Application.internetReachability}");
            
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
        Debug.Log($"[Geospatial] Current Position - Lat: {currentPose.Latitude}, Lng: {currentPose.Longitude}, Alt: {currentPose.Altitude}");
        Debug.Log($"[Geospatial] Accuracy - Horizontal: {currentPose.HorizontalAccuracy}m, Vertical: {currentPose.VerticalAccuracy}m");
        Debug.Log($"[Geospatial] Orientation Yaw Accuracy: {currentPose.OrientationYawAccuracy} degrees");
        Debug.Log($"[EarthManager] Tracking State: {EarthManager.EarthTrackingState}, Earth State: {EarthManager.EarthState}");
        yield return new WaitForSeconds(1.0f); // ユーザーがメッセージを読めるように少し待機

        const string url = "https://routes.googleapis.com/directions/v2:computeRoutes";
        const string fieldMask = "routes.polyline.encodedPolyline,routes.distanceMeters,routes.duration";

        // リクエストボディの作成
        var requestBody = new
        {
            origin = new { location = new { latLng = new { latitude = currentPose.Latitude, longitude = currentPose.Longitude } } },
            destination = new { location = new { latLng = destinationPlace.location } },
            travelMode = "WALK"
        };
        string jsonRequestBody = JsonConvert.SerializeObject(requestBody);
        
        SetStatusText("ルートを検索中...\n(APIへリクエスト送信)");
        
        // ARSession Originの確認
        var arSessionOrigin = FindObjectOfType<XROrigin>();
        Debug.Log($"[AR Debug] XROrigin found: {arSessionOrigin?.name}, Position: {arSessionOrigin?.transform.position}");
        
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
            var route = routeResponse.routes[0];
            var encodedPolyline = route.polyline.encodedPolyline;
            
            // ルート情報を取得
            _routeDistanceMeters = route.distanceMeters;
            _routeDuration = route.duration;
            
            // 推定速度を計算（APIから移動時間を取得した場合）
            float apiEstimatedSpeed = CalculateSpeedFromDuration(_routeDistanceMeters, _routeDuration);
            _moveSpeed = apiEstimatedSpeed > 0 ? apiEstimatedSpeed : 1.0f; // フォールバック
            
            // UI更新
            UpdateRouteInfo();
            SetSpeedDropdownToNearest(_moveSpeed);

            // 所要時間から到着時刻を計算してドロップダウンを更新
            {
                int durSec = ParseDurationToSeconds(_routeDuration);
                // DurationInputFieldは非表示のまま内部値のみ更新
                if (DurationInputField != null)
                    DurationInputField.text = FormatDurationSeconds(durSec);
                // 到着時刻ドロップダウンを推定到着時刻で設定
                UpdateArrivalTimeDropdowns(durSec);
            }
            
            SetStatusText($"ルートを発見！ 距離: {_routeDistanceMeters}m, 時間: {_routeDuration}");

            // ポリラインをデコードしてARアンカーを設置
            List<LatLng> decodedPath = DecodePolyline(encodedPolyline);
            
            // 現在地を取得してルートの最初に追加
            GeospatialPose currentLocation = EarthManager.CameraGeospatialPose;
            LatLng currentLatLng = new LatLng
            {
                latitude = currentLocation.Latitude,
                longitude = currentLocation.Longitude
            };
            decodedPath.Insert(0, currentLatLng);
            Debug.Log($"[Route] Added current location as first point: Lat={currentLatLng.latitude:F6}, Lng={currentLatLng.longitude:F6}");
            
            // 歩道スナップを適用（常に実行）
            if (SidewalkSnapper != null)
            {
                Debug.Log($"[SidewalkSnap] スナップ前の経路点数: {decodedPath.Count}");
                decodedPath = SidewalkSnapper.SnapLatLngPoints(decodedPath);
                Debug.Log($"[SidewalkSnap] スナップ後の経路点数: {decodedPath.Count}");
            }

            // リルート判定用にスナップ後経路を緯度経度で保存
            _currentRouteLatLngs = new List<LatLng>(decodedPath);

            SetStatusText($"{decodedPath.Count}個のポイントからなるルートをAR空間に描画します。");
            yield return StartCoroutine(DrawRoute(decodedPath));

            Debug.Log($"[Route Success] Encoded Polyline: {encodedPolyline}");
            Debug.Log($"[Route Info] Distance: {_routeDistanceMeters}m, Duration: {_routeDuration}, Speed: {_moveSpeed:F2}m/s");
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

    // ─────────────────────────────────────────────────────────
    // 到着時刻ドロップダウン関連
    // ─────────────────────────────────────────────────────────

    // ─────────────────────────────────────────────────────────
    // 速度ドロップダウン関連
    // ─────────────────────────────────────────────────────────

    /// <summary>
    /// 速度ドロップダウンの選択肢（0.4〜2.4 m/s, 0.2刻み）を生成してリスナーを登録する。
    /// </summary>
    private void InitSpeedDropdown()
    {
        if (SpeedDropdown == null) return;

        SpeedDropdown.ClearOptions();
        var opts = new List<string>();
        for (float s = 0.4f; s <= 2.41f; s += 0.2f)
            opts.Add($"{s:F1} m/s");
        SpeedDropdown.AddOptions(opts);

        // デフォルト 1.0 m/s → index = (1.0 - 0.4) / 0.2 = 3
        SpeedDropdown.value = 3;
        SpeedDropdown.onValueChanged.AddListener(OnSpeedDropdownChanged);

        Debug.Log("[Speed] SpeedDropdown initialized (0.4–2.4 m/s, step 0.2).");
    }

    /// <summary>
    /// 与えられた速度値に最も近いドロップダウン項目を選択する（リスナーは発火しない）。
    /// </summary>
    private void SetSpeedDropdownToNearest(float speed)
    {
        if (SpeedDropdown == null) return;

        // index = round((speed - 0.4) / 0.2), clamp to [0, count-1]
        int index = Mathf.Clamp(Mathf.RoundToInt((speed - 0.4f) / 0.2f), 0, SpeedDropdown.options.Count - 1);

        // リスナーが二重発火しないよう一時解除してから値をセット
        SpeedDropdown.onValueChanged.RemoveListener(OnSpeedDropdownChanged);
        SpeedDropdown.value = index;
        SpeedDropdown.onValueChanged.AddListener(OnSpeedDropdownChanged);
    }

    /// <summary>
    /// 到着時刻ドロップダウン（時・分）の選択肢を生成してリスナーを登録する。
    /// アプリ起動時に一度だけ呼ぶ。
    /// </summary>
    private void InitArrivalTimeDropdowns()
    {
        if (ArrivalHourDropdown == null || ArrivalMinuteDropdown == null) return;

        // 時ドロップダウン: 0〜23
        ArrivalHourDropdown.ClearOptions();
        var hourOpts = new List<string>();
        for (int h = 0; h < 24; h++) hourOpts.Add($"{h:D2}時");
        ArrivalHourDropdown.AddOptions(hourOpts);

        // 分ドロップダウン: 0, 2, 4, ..., 58
        ArrivalMinuteDropdown.ClearOptions();
        var minOpts = new List<string>();
        for (int m = 0; m < 60; m += 2) minOpts.Add($"{m:D2}分");
        ArrivalMinuteDropdown.AddOptions(minOpts);

        // 現在時刻の2分後を初期値にセット
        var init = System.DateTime.Now.AddMinutes(2);
        ArrivalHourDropdown.value   = init.Hour;
        ArrivalMinuteDropdown.value = init.Minute / 2;

        // 変更イベントを登録
        ArrivalHourDropdown.onValueChanged.AddListener(_ => OnArrivalDropdownChanged());
        ArrivalMinuteDropdown.onValueChanged.AddListener(_ => OnArrivalDropdownChanged());

        Debug.Log($"[ArrivalTime] Dropdowns initialized. Default: {init:HH:mm}");
    }

    /// <summary>
    /// ルート取得後に APIの推定所要時間から到着時刻ドロップダウンを更新する。
    /// </summary>
    private void UpdateArrivalTimeDropdowns(int durationSeconds)
    {
        if (ArrivalHourDropdown == null || ArrivalMinuteDropdown == null) return;

        var arrival = System.DateTime.Now.AddSeconds(durationSeconds);
        // 2分単位に丸める
        int roundedMinute = Mathf.RoundToInt(arrival.Minute / 2f) * 2;
        if (roundedMinute >= 60) { roundedMinute = 58; }

        ArrivalHourDropdown.value   = arrival.Hour;
        ArrivalMinuteDropdown.value = roundedMinute / 2;

        Debug.Log($"[ArrivalTime] Dropdowns updated to estimated arrival: {arrival:HH:mm}");
    }

    /// <summary>
    /// ドロップダウンの選択値から System.DateTime を返す。
    /// 選択時刻が現在時刻より前の場合は翌日扱いにする。
    /// </summary>
    private System.DateTime GetArrivalTimeFromDropdowns()
    {
        if (ArrivalHourDropdown == null || ArrivalMinuteDropdown == null)
        {
            // フォールバック: APIの所要時間から計算
            int fallbackSec = ParseDurationToSeconds(_routeDuration);
            return System.DateTime.Now.AddSeconds(fallbackSec > 0 ? fallbackSec : 600);
        }

        int hour   = ArrivalHourDropdown.value;           // 0-23
        int minute = ArrivalMinuteDropdown.value * 2;     // 0,2,...,58

        var today   = System.DateTime.Today.AddHours(hour).AddMinutes(minute);
        // 選択時刻が現在時刻より1分以上前なら翌日とみなす
        return today < System.DateTime.Now.AddMinutes(-1) ? today.AddDays(1) : today;
    }

    /// <summary>
    /// 到着時刻ドロップダウンが変更されたときに速度と _routeDuration を再計算する。
    /// </summary>
    private void OnArrivalDropdownChanged()
    {
        if (_routeDistanceMeters <= 0) return;

        var arrival       = GetArrivalTimeFromDropdowns();
        float remaining   = (float)(arrival - System.DateTime.Now).TotalSeconds;
        if (remaining <= 10f) return; // 過去または極端に近い時刻は無視

        float newSpeed = _routeDistanceMeters / remaining;
        _moveSpeed  = newSpeed;
        _baseSpeed  = newSpeed;
        _routeDuration = $"{(int)remaining}s";

        // 速度ドロップダウンを最も近い値に更新
        SetSpeedDropdownToNearest(newSpeed);
        if (DurationInputField != null)
            DurationInputField.text = FormatDurationSeconds((int)remaining);

        UpdateRouteInfo();
        Debug.Log($"[ArrivalTime] Changed to {arrival:HH:mm} → speed={newSpeed:F2}m/s, duration={remaining:F0}s");
    }

    // ─────────────────────────────────────────────────────────
    // 経路外れリルート関連
    // ─────────────────────────────────────────────────────────

    /// <summary>
    /// 3秒ごとにユーザーの現在地と経路の距離を確認し、閾値を超えたらリルートする。
    /// </summary>
    private IEnumerator CheckOffRoute()
    {
        while (true)
        {
            yield return new WaitForSeconds(3.0f);

            if (!_isMoving || _isRerouting) continue;
            if (_currentRouteLatLngs == null || _currentRouteLatLngs.Count < 2) continue;
            if (EarthManager == null || EarthManager.EarthTrackingState != TrackingState.Tracking) continue;

            var pose = EarthManager.CameraGeospatialPose;
            float minDist = GetMinDistanceToRoute(pose.Latitude, pose.Longitude);

            Debug.Log($"[Reroute] 経路との距離: {minDist:F1}m (閾値: {RerouteThreshold}m)");

            if (minDist > RerouteThreshold
                && Time.time - _lastRerouteTime > RerouteCooldown
                && _currentDestination != null)
            {
                Debug.Log($"[Reroute] 経路から{minDist:F1}m離れました。リルート開始。");
                _lastRerouteTime = Time.time;
                yield return StartCoroutine(Reroute());
            }
        }
    }

    /// <summary>
    /// ユーザーの現在地から経路の全セグメントへの最小距離(メートル)を返す。
    /// </summary>
    private float GetMinDistanceToRoute(double userLat, double userLng)
    {
        if (_currentRouteLatLngs == null || _currentRouteLatLngs.Count < 2)
            return float.MaxValue;

        double cosLat      = System.Math.Cos(userLat * System.Math.PI / 180.0);
        double mpdLng      = 111320.0 * cosLat;
        double px = userLng * mpdLng, py = userLat * 111320.0;

        float minDist = float.MaxValue;
        for (int i = 0; i < _currentRouteLatLngs.Count - 1; i++)
        {
            var a = _currentRouteLatLngs[i];
            var b = _currentRouteLatLngs[i + 1];

            double ax = a.longitude * mpdLng, ay = a.latitude * 111320.0;
            double bx = b.longitude * mpdLng, by = b.latitude * 111320.0;
            double abx = bx - ax, aby = by - ay;
            double len2 = abx * abx + aby * aby;

            double t = len2 < 1e-10 ? 0 :
                System.Math.Max(0, System.Math.Min(1, ((px - ax) * abx + (py - ay) * aby) / len2));

            double cx = ax + t * abx, cy = ay + t * aby;
            double dx = px - cx,      dy = py - cy;
            float  d  = (float)System.Math.Sqrt(dx * dx + dy * dy);

            if (d < minDist) minDist = d;
        }
        return minDist;
    }

    /// <summary>
    /// 移動を安全に停止し、現在の目的地へ新たなルートを取得して再描画する。
    /// リルート後の描画安定性のため、Geospatial精度確認・リソース解放待機を行う。
    /// </summary>
    private IEnumerator Reroute()
    {
        _isRerouting = true;
        _isMoving    = false;  // UpdateMovement() を止める

        SetStatusText("経路から外れました。新しいルートを計算中...");
        Debug.Log("[Reroute] リルート開始。");

        // ── C: 移動プレハブと現在地キャラクターを明示的に破棄 ──
        if (_movingPrefab != null)
        {
            Destroy(_movingPrefab);
            _movingPrefab = null;
        }
        if (_currentLocationCharacter != null)
        {
            Destroy(_currentLocationCharacter);
            _currentLocationCharacter = null;
        }
        _currentLocationAnchor = null;

        // ── B: 既存アンカーを破棄し、ネイティブリソース解放のため待機 ──
        if (_routeAnchors != null && _routeAnchors.Count > 0)
        {
            foreach (var anchor in _routeAnchors)
            {
                if (anchor != null) Destroy(anchor.gameObject);
            }
            _routeAnchors.Clear();
            _routePoints.Clear();
            if (_routeParticleSystem != null) _routeParticleSystem.Clear();

            Debug.Log("[Reroute] 旧アンカー破棄完了。ネイティブリソース解放を待機...");
            yield return new WaitForSeconds(1.0f); // 1秒待機でリソース解放を促す
        }

        // ── A: Geospatial精度が十分になるまで待機 ──
        if (EarthManager != null && EarthManager.EarthTrackingState == TrackingState.Tracking)
        {
            const float rerouteAccuracyGoal    = 20.0f;
            const float rerouteAccuracyTimeout = 10.0f;
            float accTimer = 0f;
            var pose = EarthManager.CameraGeospatialPose;

            while ((pose.HorizontalAccuracy > rerouteAccuracyGoal || pose.HorizontalAccuracy == 0)
                   && accTimer < rerouteAccuracyTimeout)
            {
                accTimer += Time.deltaTime;
                if (Mathf.FloorToInt(accTimer) != Mathf.FloorToInt(accTimer - Time.deltaTime))
                {
                    SetStatusText($"精度を確認中... {pose.HorizontalAccuracy:F1}m (目標: {rerouteAccuracyGoal}m)");
                    Debug.Log($"[Reroute] 精度待機中: {pose.HorizontalAccuracy:F1}m ({accTimer:F0}s/{rerouteAccuracyTimeout}s)");
                }
                yield return null;
                pose = EarthManager.CameraGeospatialPose;
            }

            Debug.Log($"[Reroute] 精度確認完了: {pose.HorizontalAccuracy:F1}m (目標: {rerouteAccuracyGoal}m)");
        }

        // ルート再取得
        StartMovementButton.interactable = false;
        yield return StartCoroutine(GetRouteAndLog(_currentDestination));

        Debug.Log("[Reroute] GetRouteAndLog完了。アンカー配置を確認...");

        // DrawRoute は順次処理なので、GetRouteAndLog から戻った時点で
        // アンカー配置は完了しているはず。念のため確認。
        float waitTimeout = 15f;
        float waited = 0f;
        while (!StartMovementButton.interactable && waited < waitTimeout)
        {
            waited += Time.deltaTime;
            if (Mathf.FloorToInt(waited) != Mathf.FloorToInt(waited - Time.deltaTime))
                Debug.Log($"[Reroute] アンカー待機中... {waited:F0}s / {_routeAnchors.Count}個配置済み");
            yield return null;
        }

        if (!StartMovementButton.interactable)
        {
            Debug.LogError($"[Reroute] タイムアウト: アンカー数={_routeAnchors.Count}");
            SetStatusText("リルート失敗: アンカー配置タイムアウト");
            _isRerouting = false;
            yield break;
        }

        Debug.Log($"[Reroute] アンカー解決完了 ({_routeAnchors.Count}個)。移動を自動再開。");

        _isRerouting = false;
        SetStatusText("新しいルートで移動を再開します。");
        OnStartMovementClick();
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
    /// A案: アンカーを1点ずつ順次解決することで描画順序を保証します。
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
            Destroy(anchor.gameObject);
        _routeAnchors.Clear();
        _routePoints.Clear();

        // LineRendererをリセット
        if (_routeParticleSystem != null)
            _routeParticleSystem.Clear();

        int total = routePath.Count;
        Debug.Log($"[DrawRoute] 順次アンカー解決を開始。合計 {total} 点");

        // ─── A案: 1点ずつ順番に解決 ───────────────────────
        for (int i = 0; i < total; i++)
        {
            bool isCurrentLocation = (i == 0);
            SetStatusText($"アンカーを配置中... ({i + 1}/{total})");
            yield return StartCoroutine(ResolveAndAddAnchorSequential(routePath[i], isCurrentLocation));
        }
        // ────────────────────────────────────────────────────

        int successCount = _routeAnchors.Count;
        if (successCount > 0)
        {
            UpdateLineRendererOnce();
            SetStatusText($"{successCount}個のアンカーをAR空間に配置しました。");
            Debug.Log($"[DrawRoute] 完了: {successCount}/{total} アンカー配置成功");
            StartMovementButton.interactable = true;
            Debug.Log($"[Movement System] Route ready with {_routePoints.Count} points for movement");
        }
        else
        {
            SetStatusText("アンカーの作成に失敗しました。ログを確認してください。");
            Debug.LogError("[DrawRoute] Failed to create any anchors.");
        }
    }

    /// <summary>
    /// 単一のアンカーを非同期で解決して追加します。
    /// </summary>
    private IEnumerator ResolveAndAddAnchor(LatLng point, int totalCount, bool isCurrentLocation, System.Action onComplete)
    {
        // 地形データに基づいてアンカーを解決
        // 高さを地形から0.2m浮かせる（ルートラインの高さ）。Y軸を90度回転（参考実装に合わせる）
        Quaternion rotation = Quaternion.Euler(0f, 90f, 0f);
        var promise = AnchorManager.ResolveAnchorOnTerrainAsync(point.latitude, point.longitude, 0.2, rotation);
        yield return promise;
        var result = promise.Result;

        if (result.TerrainAnchorState == TerrainAnchorState.Success && result.Anchor != null)
        {
            // Geospatial Anchorが正しく地理的位置に固定されていることを確認
            Debug.Log($"[Anchor Debug] Anchor created - TrackingState: {result.Anchor.trackingState}, Position: {result.Anchor.transform.position}");
            Debug.Log($"[Anchor Debug] Anchor Parent: {(result.Anchor.transform.parent != null ? result.Anchor.transform.parent.name : "None")}");
            
            // アンカーを世界座標系のルートに移動（親子関係を解除）
            Vector3 worldPosition = result.Anchor.transform.position;
            Quaternion worldRotation = result.Anchor.transform.rotation;
            result.Anchor.transform.SetParent(null, true);
            
            Debug.Log($"[Anchor Fix] Anchor moved to world root. New Parent: {(result.Anchor.transform.parent != null ? result.Anchor.transform.parent.name : "None")}");
            Debug.Log($"[Anchor Fix] World Position maintained: {result.Anchor.transform.position}");
            
            // ワールド座標をルートポイントに追加
            _routePoints.Add(result.Anchor.transform.position);
            
            // 現在地（最初のポイント）のみプレハブを表示
            if (isCurrentLocation)
            {
                if (AnchorPrefab != null)
                    {
                        // Anchorの位置と回転をそのまま使用してプレハブを作成
                        GameObject anchorObject = Instantiate(AnchorPrefab);
                        
                        Debug.Log($"[DrawRoute] Creating initial character - AnchorPrefab: {AnchorPrefab.name}, Active: {anchorObject.activeSelf}");
                        
                        // アンカーを親として設定（worldPositionStaysをfalseにして相対位置を保つ）
                        anchorObject.transform.SetParent(result.Anchor.transform, false);                    // ローカル位置とローカル回転をリセット（アンカーと同じ位置・回転にする）
                    anchorObject.transform.localPosition = Vector3.zero;
                    anchorObject.transform.localRotation = Quaternion.identity;
                    anchorObject.transform.localScale = new Vector3(1.5f, 1.5f, 1.5f);
                    
                    // SkinnedMeshRendererのbounds問題を修正（視錐台カリング対策）
                    var skinnedRenderers = anchorObject.GetComponentsInChildren<SkinnedMeshRenderer>();
                    foreach (var skinnedRenderer in skinnedRenderers)
                    {
                        skinnedRenderer.updateWhenOffscreen = true;
                    }
                    
                    _currentLocationAnchor = result.Anchor;
                    _currentLocationCharacter = anchorObject; // 初期キャラクターオブジェクトを保存
                    
                    // 現在地から次のポイントへの方向を向くように回転
                    if (_routeAnchors != null && _routeAnchors.Count > 1)
                    {
                        Vector3 currentPos = result.Anchor.transform.position;
                        Vector3 nextPos = _routeAnchors[1].transform.position;
                        Vector3 direction = nextPos - currentPos;
                        if (direction.sqrMagnitude > 0.001f)
                        {
                            Quaternion targetRotation = Quaternion.LookRotation(direction);
                            result.Anchor.transform.rotation = targetRotation;
                        }
                    }
                    
                    // デバッグ: プレハブの詳細情報をログ出力
                    Debug.Log($"[DrawRoute] Current location anchor created at Lat:{point.latitude:F6}, Lng:{point.longitude:F6}, World Position: {result.Anchor.transform.position}");
                    Debug.Log($"[Debug] Anchor object active: {anchorObject.activeSelf}, Layer: {anchorObject.layer}, Local Scale: {anchorObject.transform.localScale}");
                    
                    // MeshRendererの確認
                    var renderers = anchorObject.GetComponentsInChildren<MeshRenderer>();
                    Debug.Log($"[Debug] MeshRenderers found: {renderers.Length}");
                    foreach (var renderer in renderers)
                    {
                        Debug.Log($"[Debug]   - Renderer enabled: {renderer.enabled}, Material: {renderer.material?.name}, Bounds: {renderer.bounds.size}");
                    }
                    
                    // カメラの設定確認
                    if (Camera.main != null)
                    {
                        Debug.Log($"[Debug] Camera - Near: {Camera.main.nearClipPlane}, Far: {Camera.main.farClipPlane}, CullingMask: {Camera.main.cullingMask}");
                    }
                }
                else
                {
                    Debug.LogError("[DrawRoute] AnchorPrefab is null!");
                }
            }
            else
            {
                // ルート上のアンカーはプレハブを表示しない（LineRendererのみ）
                Debug.Log($"[DrawRoute] Route anchor created at Lat:{point.latitude:F6}, Lng:{point.longitude:F6}, World Position: {result.Anchor.transform.position}");
            }
            
            _routeAnchors.Add(result.Anchor);
        }
        else
        {
            Debug.LogWarning($"[DrawRoute] Failed to resolve anchor for point ({point.latitude}, {point.longitude}). Status: {result.TerrainAnchorState}");
        }

        onComplete?.Invoke();
    }

    /// <summary>
    /// A案: 単一アンカーを順次解決して追加します。DrawRoute（順次版）から呼ばれます。
    /// </summary>
    private IEnumerator ResolveAndAddAnchorSequential(LatLng point, bool isCurrentLocation)
    {
        Quaternion rotation = Quaternion.Euler(0f, 90f, 0f);
        var promise = AnchorManager.ResolveAnchorOnTerrainAsync(point.latitude, point.longitude, 0.2, rotation);
        yield return promise;
        var result = promise.Result;

        if (result.TerrainAnchorState == TerrainAnchorState.Success && result.Anchor != null)
        {
            Debug.Log($"[Anchor] 解決成功 [{_routeAnchors.Count}] TrackingState:{result.Anchor.trackingState}");

            // アンカーを世界座標系のルートに移動（親子関係を解除）
            result.Anchor.transform.SetParent(null, true);

            // ワールド座標をルートポイントに追加
            _routePoints.Add(result.Anchor.transform.position);

            // 現在地（最初のポイント）のみキャラクタープレハブを配置
            if (isCurrentLocation && AnchorPrefab != null)
            {
                GameObject anchorObject = Instantiate(AnchorPrefab);
                anchorObject.transform.SetParent(result.Anchor.transform, false);
                anchorObject.transform.localPosition = Vector3.zero;
                anchorObject.transform.localRotation = Quaternion.identity;
                anchorObject.transform.localScale    = new Vector3(1.5f, 1.5f, 1.5f);

                foreach (var sr in anchorObject.GetComponentsInChildren<SkinnedMeshRenderer>())
                    sr.updateWhenOffscreen = true;

                _currentLocationAnchor    = result.Anchor;
                _currentLocationCharacter = anchorObject;

                Debug.Log($"[DrawRoute] 現在地キャラクター配置完了 Lat:{point.latitude:F6} Lng:{point.longitude:F6}");
            }

            _routeAnchors.Add(result.Anchor);
        }
        else
        {
            Debug.LogWarning($"[DrawRoute] アンカー解決失敗 点{_routeAnchors.Count} ({point.latitude:F6},{point.longitude:F6}) 状態:{result.TerrainAnchorState}");
        }
    }

    /// <summary>
    /// LineRendererの頂点位置をアンカーの位置に合わせて更新します（毎フレーム）。
    /// B案: trackingState が Tracking のアンカーのみ位置を更新する。
    /// Lost/Limited のアンカーは前回位置をそのまま保持する。
    /// </summary>
    // ========================================
    // ParticleSystem ルートドット描画
    // ========================================

    /// <summary>
    /// ParticleSystem をスクリプトから生成・初期化する。
    /// LineObject の有無に関わらず、独立した GameObject を作る。
    /// </summary>
    private void InitRouteParticleSystem()
    {
        var go = new GameObject("RouteDotParticles");
        go.transform.SetParent(transform, false);

        _routeParticleSystem   = go.AddComponent<ParticleSystem>();

        // ★ AddComponent直後にRendererを無効化してデフォルト描画を防ぐ
        //   GameObjectは有効のままにしてParticleSystemの内部初期化を正常に行わせる
        _routeParticleRenderer = go.GetComponent<ParticleSystemRenderer>();
        _routeParticleRenderer.enabled = false;

        // --- メインモジュール ---
        var main = _routeParticleSystem.main;
        main.loop            = false;
        main.playOnAwake     = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime   = Mathf.Infinity; // パーティクルは手動管理
        main.startSpeed      = 0f;
        main.startSize       = DotSize;
        main.startColor      = DotColor;
        main.maxParticles    = 2000;

        // --- エミッション: 手動でしか発生させない ---
        var emission = _routeParticleSystem.emission;
        emission.enabled = false;

        // --- Renderer: Billboard（常にカメラを向く） ---
        // URP プロジェクトでは "Particles/Standard Unlit" が存在しないため
        // URP 用シェーダーを優先的に使用し、見つからなければフォールバックする
        Shader dotShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (dotShader == null) dotShader = Shader.Find("Particles/Standard Unlit");
        if (dotShader == null) dotShader = Shader.Find("Unlit/Color");
        if (dotShader == null)
        {
            Debug.LogError("[RouteDots] パーティクル用シェーダーが見つかりません！");
            return;
        }

        _dotMaterial = new Material(dotShader);
        _dotMaterial.color = DotColor;
        // URP Particles/Unlit は Surface Type = Transparent が必要
        if (dotShader.name.Contains("Universal"))
        {
            _dotMaterial.SetFloat("_Surface", 1); // Transparent
            _dotMaterial.SetFloat("_Blend", 0);   // Alpha
            _dotMaterial.renderQueue = 3000;
        }

        _routeParticleRenderer.material     = _dotMaterial;
        _routeParticleRenderer.renderMode   = ParticleSystemRenderMode.Billboard;
        _routeParticleRenderer.alignment    = ParticleSystemRenderSpace.View;

        // 起動時にパーティクルが表示されないよう確実に停止・クリア
        _routeParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        _routeParticleSystem.Clear(true);
        Debug.Log($"[RouteDots] ParticleSystem initialized. Shader: {dotShader.name}");
    }

    /// <summary>
    /// 毎フレーム呼び出し: Tracking 状態のアンカーの座標を使って
    /// 経路を補間し、等間隔にパーティクルを配置し直す。
    /// </summary>
    private void UpdateRouteParticles()
    {
        if (_routeParticleSystem == null || _routeAnchors == null || _routeAnchors.Count < 2) return;

        // 1) Tracking 状態のアンカーから最新ワールド座標を取得
        var pts = new List<Vector3>();
        // 前回位置キャッシュ（Tracking 外れ時に使用）
        for (int i = 0; i < _routeAnchors.Count; i++)
        {
            if (_routeAnchors[i].trackingState == TrackingState.Tracking)
            {
                pts.Add(_routeAnchors[i].transform.position);
            }
            else if (i < _routePoints.Count)
            {
                pts.Add(_routePoints[i]); // 前回値を保持
            }
        }
        if (pts.Count < 2) return;

        // 2) 等間隔の位置リストを生成
        var dotPositions = new List<Vector3>();
        float spacing = Mathf.Max(DotSpacing, 0.1f);
        float carry = 0f; // 前セグメントからの余り距離

        for (int i = 0; i < pts.Count - 1; i++)
        {
            Vector3 a = pts[i];
            Vector3 b = pts[i + 1];
            float segLen = Vector3.Distance(a, b);
            if (segLen < 0.001f) continue;

            Vector3 dir = (b - a) / segLen;
            float pos = carry; // このセグメント上の開始位置

            while (pos <= segLen)
            {
                dotPositions.Add(a + dir * pos);
                pos += spacing;
            }
            carry = pos - segLen; // 次セグメントへの繰り越し
        }
        // 終点を必ず含める
        if (dotPositions.Count == 0 || Vector3.Distance(dotPositions[dotPositions.Count - 1], pts[pts.Count - 1]) > spacing * 0.5f)
            dotPositions.Add(pts[pts.Count - 1]);

        // 3) ParticleSystem にセット
        _routeParticleSystem.Clear();

        // ルートが確定したタイミングで初めて Renderer を有効化
        if (!_routeParticleRenderer.enabled)
            _routeParticleRenderer.enabled = true;

        var emitParams = new ParticleSystem.EmitParams();
        emitParams.startSize     = DotSize;
        emitParams.startColor    = DotColor;
        emitParams.startLifetime = 999999f;
        emitParams.velocity      = Vector3.zero;

        foreach (var p in dotPositions)
        {
            emitParams.position = p;
            _routeParticleSystem.Emit(emitParams, 1);
        }
    }

    /// <summary>
    /// DrawRoute 完了時に一度だけ呼ばれる。ParticleSystem 版。
    /// </summary>
    private void UpdateLineRendererOnce()
    {
        if (_routeAnchors != null && _routeAnchors.Count > 0)
        {
            UpdateRouteParticles();
            Debug.Log($"[RouteDots] Updated with {_routeAnchors.Count} anchors.");
        }
        else
        {
            Debug.LogError("[RouteDots] No route anchors to draw!");
        }
    }


    // ========================================
    // 移動システム関連メソッド
    // ========================================
    
    /// <summary>
    /// API時間から速度を計算
    /// </summary>
    private float CalculateSpeedFromDuration(int distanceMeters, string duration)
    {
        if (string.IsNullOrEmpty(duration) || distanceMeters <= 0) return 0f;
        
        // 簡単な例: "300s" のような形式を想定
        if (duration.EndsWith("s"))
        {
            string seconds = duration.Substring(0, duration.Length - 1);
            if (float.TryParse(seconds, out float durationSeconds) && durationSeconds > 0)
            {
                return distanceMeters / durationSeconds; // m/s
            }
        }
        return 0f;
    }
    
    /// <summary>
    /// duration文字列から秒数を抽出
    /// </summary>
    private int ParseDurationToSeconds(string duration)
    {
        if (string.IsNullOrEmpty(duration)) return 0;
        
        // "300s" のような形式をパース
        if (duration.EndsWith("s"))
        {
            string seconds = duration.Substring(0, duration.Length - 1);
            if (int.TryParse(seconds, out int durationSeconds))
            {
                return durationSeconds;
            }
        }
        return 0;
    }
    
    /// <summary>
    /// ユーザー（カメラ）とキャラクターの水平距離を取得
    /// </summary>
    /// <summary>
    /// ユーザー位置（カメラ）を経路ライン上に投影し、
    /// 経路上の近接点と近接点の progress 値を返す。
    /// 戻り値: (projectedPoint, progressOnRoute)
    /// </summary>
    private (Vector3 point, float progress) GetProjectedProgressOnRoute(List<Vector3> routePoints)
    {
        if (routePoints == null || routePoints.Count < 2)
            return (Vector3.zero, 0f);

        Vector3 userPos = Camera.main.transform.position;
        userPos.y = 0f; // 高さを無視

        // 総距離を計算
        float totalDist = 0f;
        for (int i = 0; i < routePoints.Count - 1; i++)
            totalDist += Vector3.Distance(routePoints[i], routePoints[i + 1]);
        if (totalDist < 0.001f) return (routePoints[0], 0f);

        float bestDist       = float.MaxValue;
        float bestAccumDist  = 0f;
        Vector3 bestPoint    = routePoints[0];

        float accumulated = 0f;
        for (int i = 0; i < routePoints.Count - 1; i++)
        {
            Vector3 a = routePoints[i];     a.y = 0f;
            Vector3 b = routePoints[i + 1]; b.y = 0f;
            float segLen = Vector3.Distance(a, b);
            if (segLen < 0.001f) { accumulated += segLen; continue; }

            // スカラー投影で最近点を求める
            float t = Mathf.Clamp01(Vector3.Dot(userPos - a, b - a) / (segLen * segLen));
            Vector3 proj = a + t * (b - a);
            float dist   = Vector3.Distance(userPos, proj);

            if (dist < bestDist)
            {
                bestDist      = dist;
                bestPoint     = proj;
                bestAccumDist = accumulated + t * segLen;
            }
            accumulated += segLen;
        }

        float bestProgress = bestAccumDist / totalDist;
        return (bestPoint, bestProgress);
    }

    /// <summary>
    /// ユーザーとキャラクターの「経路上距離」を返す。
    /// スマホ位置をそのまま使わず、経路上の投影点で計算する。
    /// </summary>
    private float GetDistanceFromUser()
    {
        if (_movingPrefab == null || Camera.main == null) return 0f;

        // ルートポイントを取得
        var pts = new List<Vector3>();
        foreach (var a in _routeAnchors) pts.Add(a.transform.position);
        if (pts.Count < 2) return 0f;

        // ユーザーの経路上投影点とキャラクター位置の距離（どちらもY無視）
        var (projPoint, _) = GetProjectedProgressOnRoute(pts);
        projPoint.y = 0f;
        Vector3 charPos = _movingPrefab.transform.position; charPos.y = 0f;
        return Vector3.Distance(projPoint, charPos);
    }

    /// <summary>
    /// 現在の移動速度に応じてアニメーション再生速度を更新
    /// </summary>
    private void UpdateAnimationSpeed()
    {
        if (_movingAnimator != null && _movingAnimator.runtimeAnimatorController != null)
        {
            // 基準速度に対する現在速度の比率でアニメーション速度を調整
            float animationSpeedMultiplier = _moveSpeed / BaseWalkAnimationSpeed;
            _movingAnimator.speed = animationSpeedMultiplier;
            
            // デバッグ情報（10秒ごと）
            if (Time.frameCount % 600 == 0)
            {
                Debug.Log($"[Animation] Speed adjusted: {animationSpeedMultiplier:F2}x (moveSpeed: {_moveSpeed:F1}m/s, base: {BaseWalkAnimationSpeed:F1}m/s)");
            }
        }
    }
    
    /// <summary>
    /// モード変更時のハンドラー
    /// </summary>
    private void OnModeChanged(int modeIndex)
    {
        _currentMode = (NavigationMode)modeIndex;
        Debug.Log($"[Navigation] Mode changed to: {_currentMode}");
        
        // OnTimeモードに切り替え時、予定到着時刻を設定
        if (_currentMode == NavigationMode.OnTime && _isMoving)
        {
            int remainingSeconds = ParseDurationToSeconds(_routeDuration) - _pausedTimeSeconds;
            _plannedArrivalTime = System.DateTime.Now.AddSeconds(remainingSeconds);
            Debug.Log($"[Navigation] Planned arrival time set to: {_plannedArrivalTime:HH:mm}");
        }
    }
    
    /// <summary>
    /// 速度入力フィールド変更時のハンドラー（リアルタイム変更）
    /// </summary>
    private void OnSpeedDropdownChanged(int index)
    {
        // index 0 = 0.4m/s, step 0.2 → speed = 0.4 + index * 0.2
        float inputSpeed = 0.4f + index * 0.2f;
        _moveSpeed = inputSpeed;
        _baseSpeed = inputSpeed;
        _lastManualInput = LastManualInput.Speed;

        Debug.Log($"[Navigation] Speed dropdown changed: {_moveSpeed:F1}m/s");

        // 速度から所要時間を再計算してDurationInputFieldを更新
        if (DurationInputField != null && _routeDistanceMeters > 0)
        {
            int calculatedSeconds = Mathf.RoundToInt(_routeDistanceMeters / inputSpeed);
            DurationInputField.text = FormatDurationSeconds(calculatedSeconds);
            _routeDuration = $"{calculatedSeconds}s";
        }

        UpdateRouteInfo();
    }
    
    /// <summary>
    /// 所要時間入力フィールド変更時のハンドラー（リアルタイム変更）
    /// </summary>
    private void OnDurationChanged(string durationText)
    {
        // "分:秒"形式をパース（例："5:30" → 330秒）
        int seconds = ParseDurationFromInput(durationText);
        if (seconds > 0 && _routeDistanceMeters > 0)
        {
            // 所要時間から速度を再計算
            float calculatedSpeed = (float)_routeDistanceMeters / seconds;
            _moveSpeed = calculatedSpeed;
            _baseSpeed = calculatedSpeed;
            _routeDuration = $"{seconds}s";
            _lastManualInput = LastManualInput.Duration; // 時間が最後に変更された
            
            Debug.Log($"[Navigation] Duration changed: {seconds}s, calculated speed: {calculatedSpeed:F1}m/s (isMoving: {_isMoving})");
            
            // 速度ドロップダウンを更新
            SetSpeedDropdownToNearest(calculatedSpeed);
            
            // ルート情報を更新
            UpdateRouteInfo();
        }
    }
    
    /// <summary>
    /// 秒数を"分:秒"形式にフォーマット
    /// </summary>
    private string FormatDurationSeconds(int totalSeconds)
    {
        int minutes = totalSeconds / 60;
        int seconds = totalSeconds % 60;
        return $"{minutes}:{seconds:D2}";
    }
    
    /// <summary>
    /// "分:秒"形式の文字列を秒数にパース
    /// </summary>
    private int ParseDurationFromInput(string durationText)
    {
        try
        {
            string[] parts = durationText.Split(':');
            if (parts.Length == 2)
            {
                if (int.TryParse(parts[0], out int minutes) && int.TryParse(parts[1], out int seconds))
                {
                    return minutes * 60 + seconds;
                }
            }
            // "秒"のみの入力も受け付ける
            else if (int.TryParse(durationText, out int totalSeconds))
            {
                return totalSeconds;
            }
        }
        catch
        {
            // パース失敗時は0を返す
        }
        return 0;
    }
    
    /// <summary>
    /// OnTimeモード用：到着時刻を維持するための速度を再計算
    /// </summary>
    private void RecalculateSpeedForOnTimeMode()
    {
        if (_routeAnchors == null || _routeAnchors.Count < 2) return;
        
        // 残り距離を計算
        List<Vector3> currentRoutePoints = new List<Vector3>();
        for (int i = 0; i < _routeAnchors.Count; i++)
        {
            currentRoutePoints.Add(_routeAnchors[i].transform.position);
        }
        
        float totalDistance = 0f;
        for (int i = 0; i < currentRoutePoints.Count - 1; i++)
        {
            totalDistance += Vector3.Distance(currentRoutePoints[i], currentRoutePoints[i + 1]);
        }
        
        float remainingDistance = totalDistance * (1.0f - _currentRouteProgress);
        
        // 予定到着時刻までの残り時間
        float remainingSeconds = (float)(_plannedArrivalTime - System.DateTime.Now).TotalSeconds;
        
        if (remainingSeconds > 0)
        {
            // 必要な速度 = 残り距離 / 残り時間
            float requiredSpeed = remainingDistance / remainingSeconds;
            _moveSpeed = Mathf.Max(requiredSpeed, _baseSpeed); // 最低でも基本速度は維持
            
            Debug.Log($"[Navigation] Speed recalculated - Remaining: {remainingDistance:F0}m in {remainingSeconds:F0}s, Required: {requiredSpeed:F1}m/s, Applied: {_moveSpeed:F1}m/s (base: {_baseSpeed:F1}m/s)");
        }
    }
    
    /// <summary>
    /// ルート情報UIの更新
    /// </summary>
    private void UpdateRouteInfo()
    {
        if (RouteInfoText != null)
        {
            float distanceKm = _routeDistanceMeters / 1000f;
            
            // モード別の到着予定時刻を計算
            int durationSeconds = ParseDurationToSeconds(_routeDuration);
            System.DateTime estimatedArrival;
            
            if (_currentMode == NavigationMode.OnTime && _isMoving)
            {
                // OnTimeモード：予定到着時刻を維持
                estimatedArrival = _plannedArrivalTime;
            }
            else
            {
                // Guideモード：一時停止時間を考慮して到着時刻を遅らせる
                estimatedArrival = System.DateTime.Now.AddSeconds(durationSeconds + _pausedTimeSeconds);
            }
            
            string arrivalTime = estimatedArrival.ToString("HH:mm");
            
            // 移動時間を分単位で表示（見やすく）
            int totalSeconds = durationSeconds + _pausedTimeSeconds;
            int minutes = totalSeconds / 60;
            int seconds = totalSeconds % 60;
            string durationDisplay = minutes > 0 ? $"{minutes}分{seconds}秒" : $"{seconds}秒";
            
            // モード表示
            string modeText = _currentMode == NavigationMode.Guide ? "道案内" : "時間厳守";
            
            RouteInfoText.text = $"モード: {modeText}\n" +
                                 $"距離: {distanceKm:F2}km\n" +
                                 $"時間: {durationDisplay}\n" +
                                 $"到着予定: {arrivalTime}\n" +
                                 $"速度: {_moveSpeed:F1}m/s";
        }
    }
    
    /// <summary>
    /// 移動開始ボタンクリック
    /// </summary>
    private void OnStartMovementClick()
    {
        if (_routeAnchors == null || _routeAnchors.Count < 2)
        {
            SetStatusText("移動用のルートが準備されていません。");
            return;
        }
        
        // ドロップダウンから速度を取得
        if (SpeedDropdown != null)
        {
            float inputSpeed = 0.4f + SpeedDropdown.value * 0.2f;
            _moveSpeed = inputSpeed;
            _baseSpeed = inputSpeed;
        }
        
        _isMoving = true;
        _currentRouteProgress = 0f;
        _isPaused = false; // 一時停止フラグをリセット
        _pausedTimeSeconds = 0; // 累積停止時間をリセット
        
        // 予定到着時刻をドロップダウンから設定（OnTimeモード・速度の両方に使用）
        _plannedArrivalTime = GetArrivalTimeFromDropdowns();
        float remainingSec = (float)(_plannedArrivalTime - System.DateTime.Now).TotalSeconds;
        if (remainingSec > 10f && _routeDistanceMeters > 0)
        {
            // 到着時刻から逆算した速度に更新し、ドロップダウンに反映
            float arrivalSpeed = _routeDistanceMeters / remainingSec;
            _moveSpeed = arrivalSpeed;
            _baseSpeed = arrivalSpeed;
            SetSpeedDropdownToNearest(arrivalSpeed);
        }

        // 移動用プレハブを最初のアンカー位置に作成
        if (_routeAnchors.Count > 0 && AnchorPrefab != null)
        {
            if (_movingPrefab != null) Destroy(_movingPrefab);
            
            // 最初のアンカー（現在地）の位置に配置
            Vector3 startPosition = _routeAnchors[0].transform.position;
            _movingPrefab = Instantiate(AnchorPrefab, startPosition, Quaternion.identity);
            _movingPrefab.name = "MovingPrefab";
            _movingPrefab.transform.localScale = new Vector3(1.5f, 1.5f, 1.5f);
            
            // SkinnedMeshRendererのbounds問題を修正（視錐台カリング対策）
            var skinnedRenderers = _movingPrefab.GetComponentsInChildren<SkinnedMeshRenderer>();
            foreach (var skinnedRenderer in skinnedRenderers)
            {
                skinnedRenderer.updateWhenOffscreen = true;
            }
            
            Debug.Log($"[Movement] MovingPrefab created - Active: {_movingPrefab.activeSelf}, Position: {_movingPrefab.transform.position}, Scale: {_movingPrefab.transform.localScale}");
            
            // MeshRendererの確認
            var renderers = _movingPrefab.GetComponentsInChildren<MeshRenderer>();
            Debug.Log($"[Movement] MeshRenderers found: {renderers.Length}");
            foreach (var renderer in renderers)
            {
                Debug.Log($"[Movement]   - Renderer: {renderer.gameObject.name}, Enabled: {renderer.enabled}, Active: {renderer.gameObject.activeSelf}");
            }

            // Animator取得（子階層も検索）
            _movingAnimator = _movingPrefab.GetComponentInChildren<Animator>();
            if (_movingAnimator != null)
            {
                if (_movingAnimator.runtimeAnimatorController == null)
                {
                    Debug.LogWarning("[Movement] Animator found but Controller is missing");
                }
                else
                {
                    // パラメータ IsWalking が存在する前提でON
                    _movingAnimator.SetBool("IsWalking", true);
                    
                    // 初期アニメーション速度を設定
                    UpdateAnimationSpeed();
                    
                    Debug.Log("[Movement] Animator controller active, IsWalking=true");
                }
            }
            else
            {
                Debug.LogWarning("[Movement] Animator not found on moving prefab");
            }
            
            // 元の現在地キャラクターを非表示（分身を防ぐ）
            if (_currentLocationCharacter != null)
            {
                _currentLocationCharacter.SetActive(false);
                Debug.Log("[Movement] Initial character hidden to prevent duplication");
            }
            
            Debug.Log($"[Movement] Moving prefab created at start position: {startPosition}");
        }
        
        StartMovementButton.interactable = false;
        SetStatusText($"移動開始！速度: {_moveSpeed:F1}m/s");
        
        Debug.Log($"[Movement] Started movement with speed {_moveSpeed:F1}m/s, Route has {_routeAnchors.Count} anchors");
    }
    
    
    /// <summary>
    /// 移動システムの毎フレーム更新
    /// </summary>
    private void UpdateMovement()
    {
        if (_routeAnchors == null || _routeAnchors.Count < 2) return;
        
        // ユーザーとキャラクターの距離を監視
        float distanceFromUser = GetDistanceFromUser();
        
        // 一時停止中の場合：ResumeDistanceまで近づかないと再開しない（ヒステリシス）
        if (_isPaused)
        {
            if (distanceFromUser <= ResumeDistanceFromUser)
            {
                // 一時停止時間を累積
                float pauseDuration = Time.time - _pauseStartTime;
                _pausedTimeSeconds += Mathf.RoundToInt(pauseDuration);
                
                _isPaused = false;
                if (_movingAnimator != null && _movingAnimator.runtimeAnimatorController != null)
                {
                    _movingAnimator.SetBool("IsWalking", true);
                }
                Debug.Log($"[Navigation] Character resumed - User distance: {distanceFromUser:F1}m (threshold: {ResumeDistanceFromUser:F1}m)");
                
                // OnTimeモードの場合、到着時刻を維持するために速度を再計算
                if (_currentMode == NavigationMode.OnTime)
                {
                    RecalculateSpeedForOnTimeMode();
                }
                
                // アニメーション速度を更新
                UpdateAnimationSpeed();
            }
            else
            {
                // まだ遠いので一時停止継続
                return; // 移動処理をスキップ
            }
        }
        // 通常動作中：離れすぎたら一時停止
        else if (distanceFromUser > MaxDistanceFromUser)
        {
            _isPaused = true;
            _pauseStartTime = Time.time; // 一時停止開始時刻を記録
            if (_movingAnimator != null && _movingAnimator.runtimeAnimatorController != null)
            {
                _movingAnimator.SetBool("IsWalking", false);
            }
            Debug.Log($"[Navigation] Character paused - User too far: {distanceFromUser:F1}m (threshold: {MaxDistanceFromUser:F1}m)");
            return; // 一時停止中は移動処理をスキップ
        }
        // 追い越し検知：ユーザーの経路上近接点 vs キャラクターの progress を比較
        var currentRoutePtsForProjection = new List<Vector3>();
        for (int i = 0; i < _routeAnchors.Count; i++)
            currentRoutePtsForProjection.Add(_routeAnchors[i].transform.position);

        var (_, userProgress) = GetProjectedProgressOnRoute(currentRoutePtsForProjection);
        float charProgress   = _currentRouteProgress;

        // 経路上距離差（プラスならユーザーが前）
        float totalDist3D = 0f;
        for (int i = 0; i < currentRoutePtsForProjection.Count - 1; i++)
            totalDist3D += Vector3.Distance(currentRoutePtsForProjection[i], currentRoutePtsForProjection[i + 1]);
        float progressDiffMeters = (userProgress - charProgress) * totalDist3D;

        if (progressDiffMeters > OvertakeDistanceThreshold)
        {
            // ユーザーがキャラより OvertakeDistanceThreshold 以上前にいる：追い越され状態
            if (!_isOvertaking)
            {
                _isOvertaking   = true;
                _overtakeStartTime = Time.time;
                Debug.Log($"[Overtake] 追い越され検知！ 経路上距離差={progressDiffMeters:F1}m ブースト開始");
            }

            float overtakeElapsed = Time.time - _overtakeStartTime;

            if (overtakeElapsed >= WarpAfterSeconds)
            {
                // 一定時間内に追いつけなかった→ワープ
                float warpProgress = Mathf.Min(1f,
                    userProgress + (_moveSpeed * WarpLeadSeconds) / Mathf.Max(totalDist3D, 0.001f));
                _currentRouteProgress = warpProgress;
                _isOvertaking = false;
                Debug.Log($"[Overtake] ワープ実行！ progress {charProgress:F3} → {warpProgress:F3}");
            }
            else
            {
                // ブースト模式
                _moveSpeed = _baseSpeed * OvertakeBoostMultiplier;
                UpdateAnimationSpeed();
                if (Time.frameCount % 60 == 0)
                    Debug.Log($"[Overtake] ブースト中 {overtakeElapsed:F1}s/{WarpAfterSeconds:F1}s 速度={_moveSpeed:F1}m/s 距離差={progressDiffMeters:F1}m");
            }
        }
        else
        {
            // 追い越され状態を解除
            if (_isOvertaking)
            {
                _isOvertaking = false;
                Debug.Log("[Overtake] 追い越され状態解除");
            }

            // 通常速度処理：OnTimeモードでは到着時刻から逆算、Guideモードでは基本速度を維持
            if (_currentMode == NavigationMode.OnTime)
            {
                RecalculateSpeedForOnTimeMode();
                UpdateRouteInfo();
                if (Time.frameCount % 300 == 0)
                    Debug.Log($"[Navigation] Normal speed (OnTime) - Speed adjusted to {_moveSpeed:F1}m/s to maintain arrival time");
            }
            else
            {
                _moveSpeed = _baseSpeed; // 通常速度に戻す
                UpdateRouteInfo();
            }
            UpdateAnimationSpeed();
        }

        // LineRendererと同じアンカー座標を使用してルート計算
        List<Vector3> currentRoutePoints = new List<Vector3>();
        for (int i = 0; i < _routeAnchors.Count; i++)
        {
            currentRoutePoints.Add(_routeAnchors[i].transform.position);
        }
        
        // 総ルート距離を計算
        float totalDistance = 0f;
        for (int i = 0; i < currentRoutePoints.Count - 1; i++)
        {
            totalDistance += Vector3.Distance(currentRoutePoints[i], currentRoutePoints[i + 1]);
        }
        
        // 移動速度に基づいて進行度を更新
        float distancePerSecond = _moveSpeed;
        float progressPerSecond = distancePerSecond / totalDistance;
        _currentRouteProgress += progressPerSecond * Time.deltaTime;
        
        // 進行度が100%に達したら移動完了
        if (_currentRouteProgress >= 1.0f)
        {
            _currentRouteProgress = 1.0f;
            _movingPrefab.transform.position = currentRoutePoints[currentRoutePoints.Count - 1];
            
            // 移動停止
            _isMoving = false;
            
            // アニメーション停止
            if (_movingAnimator != null)
            {
                _movingAnimator.SetBool("IsWalking", false);
            }
            
            StartMovementButton.interactable = true;
            SetStatusText("目的地に到着しました！");
            Debug.Log("[Movement] Destination reached");
            return;
        }
        
        // 現在の位置を計算（LineRendererと同じ座標系を使用）
        Vector3 previousPosition = _movingPrefab.transform.position;
        Vector3 currentPosition = GetPositionOnRoute(_currentRouteProgress, currentRoutePoints);
        _movingPrefab.transform.position = currentPosition;
        
        // 進行方向を向くように回転
        Vector3 direction = currentPosition - previousPosition;
        if (direction.sqrMagnitude > 0.001f) // 移動距離が十分にある場合のみ回転
        {
            Quaternion targetRotation = Quaternion.LookRotation(direction);
            _movingPrefab.transform.rotation = Quaternion.Slerp(_movingPrefab.transform.rotation, targetRotation, Time.deltaTime * 10f);
        }
        
        // 進行度情報をUI更新（10フレームごと）
        if (Time.frameCount % 10 == 0)
        {
            float progressPercent = _currentRouteProgress * 100f;
            SetStatusText($"移動中... {progressPercent:F0}%");
        }
    }
    
    /// <summary>
    /// ルート上の指定進行度(0-1)での位置を取得
    /// </summary>
    private Vector3 GetPositionOnRoute(float progress, List<Vector3> routePoints)
    {
        if (routePoints.Count < 2) return Vector3.zero;
        
        progress = Mathf.Clamp01(progress);
        
        // 総距離を計算
        float totalDistance = 0f;
        List<float> segmentDistances = new List<float>();
        for (int i = 0; i < routePoints.Count - 1; i++)
        {
            float segmentDistance = Vector3.Distance(routePoints[i], routePoints[i + 1]);
            segmentDistances.Add(segmentDistance);
            totalDistance += segmentDistance;
        }
        
        // 目標距離を計算
        float targetDistance = totalDistance * progress;
        
        // どのセグメント上にいるかを特定
        float accumulatedDistance = 0f;
        for (int i = 0; i < segmentDistances.Count; i++)
        {
            float nextAccumulatedDistance = accumulatedDistance + segmentDistances[i];
            
            if (targetDistance <= nextAccumulatedDistance)
            {
                // このセグメント内での進行度を計算
                float segmentProgress = (targetDistance - accumulatedDistance) / segmentDistances[i];
                return Vector3.Lerp(routePoints[i], routePoints[i + 1], segmentProgress);
            }
            
            accumulatedDistance = nextAccumulatedDistance;
        }
        
        // 最後のポイントを返す
        return routePoints[routePoints.Count - 1];
    }
}
