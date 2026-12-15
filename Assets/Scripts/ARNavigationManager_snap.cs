#if ARCORE_EXTENSIONS_ENABLED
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
    [Tooltip("目的地（ゴール）に配置する巨大キャットタワー等のプレハブ")]
    public GameObject DestinationPrefab;
    [Tooltip("目的地オブジェクトのスケール倍率（LandmarkUFO は 1.0 で実寸＝UFO幅約6m・光柱高さ35m）")]
    public float DestinationScale = 1.0f;
    [Tooltip("farClipPlaneより遠くにある時に、見かけの大きさを維持したまま手前（farClipPlaneの内側）に投影表示するか")]
    public bool KeepDestinationVisibleBeyondFarClip = true;
    [Tooltip("目的地オブジェクトの最低浮上オフセット（m）。地面（アスファルト）に埋もれるのを防ぐ")]
    public float DestinationElevationOffset = 0.5f;
    [Tooltip("ランドマークUFOを目的地の地面から浮かせる高さ（m）。上空35mに固定")]
    public float LandmarkAltitude = 35.0f;

    [Header("Arrival Sequence")]
    [Tooltip("到着時にガイドUFOがランドマークUFOへ吸い込まれるまでの時間（秒）")]
    public float ArrivalSuctionDuration = 2.5f;

    [Header("Destination Debug & Verification")]
    [Tooltip("テスト用: カメラ前方（DebugTowerDistance m先）にテストタワーを強制表示して外観・光柱を確認する")]
    public bool DebugSpawnTowerInFront = false;
    [Tooltip("テスト用タワーをスポーンするカメラからの前方距離（m）")]
    public float DebugTowerDistance = 25.0f;
    // [Tooltip("画面外ガイドをステータステキストに表示するか（※現在無効化中）")]
    // public bool ShowDestinationGuidance = false;

    [Header("UI Elements")]
    public TMP_InputField DestinationInputField;
    public Button NavigateButton;
    public Button StartMovementButton;
    public Button SaveLogButton; // ログ手動保存ボタン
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
    [Tooltip("キャラクターのスケール倍率（1.0で等身大・約165cm）")]
    public float CharacterScale = 1.0f;
    public float MaxDistanceFromUser = 10.0f; // ユーザーから離れすぎと判断する距離（メートル）
    public float ResumeDistanceFromUser = 6.0f; // 一時停止後に移動を再開する距離（メートル）
    public float BaseWalkAnimationSpeed = 1.2f; // アニメーション速度の基準となる移動速度（m/s）
    [Tooltip("アンカー座標のスムージング係数（大きいほど機敏、小さいほど滑らか）")]
    public float AnchorSmoothFactor = 3.0f;
    [Tooltip("キャラクター移動の SmoothDamp 到達時間（秒）")]
    public float CharSmoothTime = 0.12f;

    [Header("Road Crossing Settings")]
    [Tooltip("車道横断手前でキャラクターが停止する距離（メートル）")]
    public float LaneCrossingStopDistance = 1.5f;
    [Tooltip("横断区間同定用マージン（横断工事間の距離がこれ以内なら同一の横断とみなす）（メートル）")]
    public float CrossingZoneMergeDistance = 5.0f;
    [Tooltip("横断区間のドットの色")]
    public Color CrossingDotColor = new Color(1f, 0.5f, 0.1f, 0.9f); // オレンジ
    [Tooltip("横断中（ユーザーが実際に停止線を越えた後）、ユーザーがキャラクターよりこの距離（メートル）以上後ろにいたら一時停止する")]
    public float CrossingLagPauseDistance = 5.0f;
    [Tooltip("横断中の一時停止から再開する距離（メートル）。ユーザーとの差がこの値以下になったら再開（ヒステリシス）")]
    public float CrossingLagResumeDistance = 3.0f;
    [Tooltip("フライング発進防止：ユーザーがまだ停止線を越えていない（横断開始していない）間にキャラクターが先行できる上限距離（メートル）")]
    public float CrossingEarlyStopDistance = 2.5f;
    [Tooltip("フライング発進による早期停止から再開する距離（メートル）")]
    public float CrossingEarlyResumeDistance = 1.5f;

    private bool _crossingStopActive  = false;  // 横断手前停止中
    private bool _crossingGraceActive = false;  // 横断中（グレース）
    private float _crossingStopProgress  = 0f; // 停止地点の経路上進行度
    private float _crossingExitProgress  = 0f; // 最後の lane_center 交差を超えたらグレース解除
    private bool  _crossingLagPaused     = false; // 横断中にユーザーが遅れて一時停止中
    private float _crossingLagPauseStart = 0f;    // 横断中の一時停止開始時刻

    // 後方互換性のため残す（現行ロジックの一部がまだ参照中）
    private bool  _crosswalkGraceActive        = false;
    private float _crosswalkGraceTargetProgress = 0f;

    // パフォーマンス: GetLiveRoutePoints の毎フレームキャッシュ
    private List<Vector3> _cachedLiveRoutePoints = new List<Vector3>();
    private int _cachedLiveRoutePointsFrame = -1;

    // パフォーマンス: GetDistanceToNearestRoadCrossing の時間間隔キャッシュ
    private float _cachedCrossingDist = float.MaxValue;
    private float _nextCrossingCheckTime = 0f;
    private const float CrossingCheckInterval = 0.25f;

    // パフォーマンス: 横断ゾーンをルート確定時に1回プレ計算してキャッシュ
    private List<(float start, float end)> _precomputedCrossingZones = new List<(float, float)>();
    private bool _crossingZonesDirty = true; // ルート変更時にtrueにする

    [Header("Overtake Settings")]
    [Tooltip("キープしたいキャラとユーザーの目標間隔（経路上距離 m）")]
    public float TargetLeadDistance = 5.0f;
    [Tooltip("キャラとユーザーの間隔がこれを下回ったら加速開始（経路上距離 m）")]
    public float MinLeadDistance = 3.0f;
    [Tooltip("接近（間隔縮小）時の加速ブースト倍率")]
    public float LeadBoostMultiplier = 2.0f;
    [Tooltip("ユーザーがキャラよりこの距離以上前に出たら「追い越し」と判定（経路上距離 m）")]
    public float OvertakeDistanceThreshold = 4.0f;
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
    private ARGeospatialAnchor _destinationAnchor; // 目的地を示すアンカー
    private GameObject _destinationObject; // 目的地に配置されたオブジェクト（ランドマークUFO等）
    private UFOFloatController _ufoController; // ガイドUFOの演出コントローラ（信号待ち演出用）
    private bool _isPlayingArrivalSequence = false;
    private Coroutine _arrivalCoroutine;
    private LatLng _destinationLatLng; // 目的地の緯度・経度・PLATEAU標高（遠方でアンカー未解決時の計算用）
    private bool _hasDestinationLatLng = false;
    // 画面外ガイド・テレメトリ変数（無効化中）
    // private float _lastDestDist = -1f;
    // private float _lastDestYawDiff = 0f;
    // private bool  _lastDestInView = false;
    // private string _destGuideMessage = "";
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
    private List<Vector3> _smoothedAnchorPositions = new List<Vector3>(); // アンカー座標の平滑化バッファ (A案+D案)
    private Vector3 _characterVelocity = Vector3.zero; // SmoothDamp用の速度バッファ (B案)
    private bool _isMoving = false; // 移動中フラグ
    private string _lastStatusMessage = ""; // 最後に設定したステータスメッセージ（精度再描画用）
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
    private bool  _isLeadBoosting = false;      // 前方距離キープブースト中フラグ

    // ─── フィッティング品質監視 ────────────────────────────────────
    private float _bestHorizontalAccuracy = float.MaxValue; // ナビ開始後の最良精度
    private float _navStartTime = -1f;                       // ナビ（移動）開始時刻
    private System.IO.StreamWriter _fitLogWriter;            // 走行ログCSVライター
    private float _nextFitLogTime = 0f;                      // 次のログ書き込み時刻
    private const float FitLogInterval = 2f;                 // ログ書き込み間隔（秒）
    private bool  _logJustSaved = false;                     // 手動ログ保存完了表示フラグ



    // ─── 高さ補正 (Step 2 + PLATEAU相対勾配 + 一定距離リベース) ──────────────
    [Header("Height Correction Settings")]
    [Tooltip("PLATEAUの標高データがある場合は、Terrainアンカーの階段状の高さをPLATEAUの滑らかな相対勾配に置き換える")]
    public bool UsePlateauRelativeHeight = true;
    [Tooltip("カメラのYドリフト累積をリセット（リベース）する歩行距離間隔（メートル）。0以下で無効")]
    public float HeightResetDistance = 50.0f;

    private List<double> _routePlateauAltitudes = new List<double>(); // 各アンカーに対応するPLATEAU標高(m)
    private float _camGroundOffsetY = 0f;
    private float _camGroundOffsetVelocity = 0f;
    private const float GroundOffsetSmoothTime = 0.5f;
    private const float GroundOffsetBlendDistance = 20f; // オフセットのフェードアウト距離

    // 50mごとの高さ基準リセット（リベース）管理用
    private float _rebaseCumulativeOffsetY = 0f;      // 基準高さへの累積リセット補正量（目標値）
    private float _smoothedRebaseOffsetY   = 0f;      // 滑らかに反映する現在の補正量
    private float _rebaseOffsetVelocity    = 0f;      // SmoothDamp用速度
    private const float RebaseSmoothTime   = 1.0f;    // リセット時の遷移時間（秒）
    private Vector2 _lastRebaseCamXZ       = Vector2.zero;
    private bool _hasRebaseOrigin          = false;
    private float _distSinceLastRebase     = 0f;
    private int _rebaseCount               = 0;

    // 基準アンカーの初期Y座標ロック（後方へ離れたアンカーがARCore内部補正で勝手に沈下・上昇するのを防ぐ）
    private bool _hasLockedBaseWorldY      = false;
    private float _lockedBaseWorldY        = 0f;

    // ─── キャラクター照明 ───────────────────────────────────────
    [Header("Character Lighting")]
    [Tooltip("ユーザー（カメラ）の背後から前方を照らすディレクショナルライトを自動生成する")]
    public bool UseCharacterLight = true;
    [Tooltip("ライトの強さ（明るすぎ・白飛びする場合は下げる）")]
    public float CharacterLightIntensity = 1.3f;
    [Tooltip("ライトの色")]
    public Color CharacterLightColor = new Color(1f, 0.97f, 0.92f);
    [Tooltip("ライトを斜め上から当てる角度（度）。0で真正面、大きいほど真上から")]
    [Range(0f, 80f)] public float CharacterLightPitch = 30f;
    [Tooltip("環境光（全体の底上げ）の明るさ。0で無効（シーン設定のまま）")]
    [Range(0f, 1f)] public float CharacterAmbientLevel = 0.45f;

    private Light _characterLight;

    /// <summary>
    /// ユーザーの背後から前方（カメラが向いている方角）へ向けて照らすライトを生成する。
    /// 猫は進行方向へ歩いて背中を向けるため、カメラ側から当てると背中・側面が明るく見える。
    /// </summary>
    private void InitCharacterLight()
    {
        if (!UseCharacterLight) return;

        var go = new GameObject("CharacterLight");
        go.transform.SetParent(transform, false);
        _characterLight = go.AddComponent<Light>();
        _characterLight.type      = LightType.Directional;
        _characterLight.color     = CharacterLightColor;
        _characterLight.intensity = CharacterLightIntensity;
        _characterLight.shadows   = LightShadows.None; // モバイル負荷軽減のため影なし

        if (CharacterAmbientLevel > 0f)
        {
            RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = Color.white * CharacterAmbientLevel;
        }

        UpdateCharacterLightRotation();
        Debug.Log($"[Light] CharacterLight 生成: intensity={CharacterLightIntensity}, pitch={CharacterLightPitch}°, ambient={CharacterAmbientLevel}");
    }

    /// <summary>
    /// ライトの向きをカメラのヨー（水平方向）に追従させる（ピッチ・ロールは無視して一定の角度で斜め上から当てる）。
    /// </summary>
    private void UpdateCharacterLightRotation()
    {
        if (_characterLight == null || Camera.main == null) return;

        Vector3 fwd = Camera.main.transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.0001f) return;

        float yaw = Quaternion.LookRotation(fwd).eulerAngles.y;
        _characterLight.transform.rotation = Quaternion.Euler(CharacterLightPitch, yaw, 0f);
    }

    private void LateUpdate()
    {
        UpdateCharacterLightRotation();
    }

    private void Start()
    {
        // ボタンにクリックイベントを登録
        NavigateButton.onClick.AddListener(OnNavigateButtonClick);
        StartMovementButton.onClick.AddListener(OnStartMovementClick);

        // ログ手動保存ボタン（常時表示、ログ状態はステータステキストで確認）
        if (SaveLogButton != null)
        {
            SaveLogButton.onClick.AddListener(OnSaveLogButtonClick);
        }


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

        // キャラクター・キャットタワーを明るく照らすライトを生成
        InitCharacterLight();
        // LineObject がシーンに残っている場合は非表示にする（不使用）
        if (LineObject != null)
        {
            LineObject.SetActive(false);
            Debug.Log("[Start] LineObject を非表示にしました（ParticleSystem に移行済み）");
        }


        // AR Occlusion Managerの診断
        CheckOcclusionManager();

        // 近未来系HUDスタイラーの初期化（未アタッチならCanvasに自動追加）
        InitFuturisticHUD();
    }

    /// <summary>
    /// 近未来系HUDスタイラーを初期化し、ボタンFX・ロールピッカー・HUDカードを適用する
    /// </summary>
    private void InitFuturisticHUD()
    {
        var styler = FindObjectOfType<ARSpeedGuide.UI.FuturisticHUDStyler>();
        if (styler == null)
        {
            Canvas canvas = FindObjectOfType<Canvas>();
            if (canvas != null)
            {
                styler = canvas.gameObject.AddComponent<ARSpeedGuide.UI.FuturisticHUDStyler>();
                styler.targetCanvas = canvas;
                styler.navManager = this;
                Debug.Log("[UI] FuturisticHUDStyler を Canvas に自動追加・初期化しました");
            }
        }
        if (styler != null)
        {
            styler.RefreshAllPickers();
        }
    }

    private void OnDestroy()
    {
        CloseFitLog(); // アプリ終了時もログを確実にクローズ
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
        // アンカー座標の平滑化とトラッキングチェックを毎フレーム実行 (A案 + D案)
        UpdateSmoothedAnchorPositions();

        // 局所的な地面推定に基づくY座標オフセットの更新 (Step 2)
        UpdateGroundOffset();

        // 目的地オブジェクト（キャットタワー）の遠距離表示補正（farClipPlaneを維持したまま遠方も描画）
        UpdateDestinationVisibility();

        // ルートアンカーがあれば、毎フレームLineRendererを更新
        UpdateRouteParticles();
        
        // 移動システムの更新
        if (_isMoving && _movingPrefab != null && _routePoints.Count > 1)
        {
            UpdateMovement();
        }

        // 水平精度を30フレームごとにステータステキストへ反映
        if (Time.frameCount % 30 == 0)
        {
            RefreshStatusTextWithAccuracy();
            CheckAccuracyDegradation();  // 精度劣化アラート
        }

        // 走行ログのCSV書き込み（移動中のみ）
        if (_isMoving && Time.time >= _nextFitLogTime)
        {
            _nextFitLogTime = Time.time + FitLogInterval;
            WriteFitLogEntry();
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
    /// A案 + D案: アンカー座標のスムージングとトラッキングチェック
    /// 毎フレーム更新し、Tracking中のアンカーのみLerpで平滑化しながら追従、
    /// ロスト時等は前回の安定した平滑化座標をそのまま維持する。
    /// </summary>
    private void UpdateSmoothedAnchorPositions()
    {
        if (_routeAnchors == null) return;

        while (_smoothedAnchorPositions.Count < _routeAnchors.Count)
        {
            int idx = _smoothedAnchorPositions.Count;
            _smoothedAnchorPositions.Add(_routeAnchors[idx].transform.position);
        }
        while (_smoothedAnchorPositions.Count > _routeAnchors.Count)
        {
            _smoothedAnchorPositions.RemoveAt(_smoothedAnchorPositions.Count - 1);
        }

        float factor = Mathf.Max(0.1f, AnchorSmoothFactor);
        for (int i = 0; i < _routeAnchors.Count; i++)
        {
            if (_routeAnchors[i] != null && _routeAnchors[i].trackingState == TrackingState.Tracking)
            {
                _smoothedAnchorPositions[i] = Vector3.Lerp(_smoothedAnchorPositions[i], _routeAnchors[i].transform.position, factor * Time.deltaTime);
            }
        }
    }

    /// <summary>
    /// ルート上の進行度 (0-1) に対応する raw（未補正）のアンカー補間Y座標を取得する
    /// </summary>
    private float GetRawRouteAnchorY(float progress)
    {
        if (_smoothedAnchorPositions == null || _smoothedAnchorPositions.Count == 0) return 0f;
        if (_smoothedAnchorPositions.Count == 1) return _smoothedAnchorPositions[0].y;

        progress = Mathf.Clamp01(progress);
        float totalDist = 0f;
        List<float> segDists = new List<float>(_smoothedAnchorPositions.Count - 1);
        for (int i = 0; i < _smoothedAnchorPositions.Count - 1; i++)
        {
            float d = Vector3.Distance(_smoothedAnchorPositions[i], _smoothedAnchorPositions[i + 1]);
            segDists.Add(d);
            totalDist += d;
        }

        if (totalDist < 0.001f) return _smoothedAnchorPositions[0].y;

        float targetDist = totalDist * progress;
        float accum = 0f;
        for (int i = 0; i < segDists.Count; i++)
        {
            if (accum + segDists[i] >= targetDist)
            {
                float t = segDists[i] > 0.0001f ? (targetDist - accum) / segDists[i] : 0f;
                return Mathf.Lerp(_smoothedAnchorPositions[i].y, _smoothedAnchorPositions[i + 1].y, t);
            }
            accum += segDists[i];
        }
        return _smoothedAnchorPositions[_smoothedAnchorPositions.Count - 1].y;
    }

    /// <summary>
    /// ルート上の進行度 (0-1) に対応する補間済みのPLATEAU標高(m)と、基準点(0番目)からの相対高低差(m)を取得する
    /// </summary>
    private (float plateauAlt, float plateauRelY) GetRoutePlateauHeight(float progress)
    {
        if (_routePlateauAltitudes == null || _routePlateauAltitudes.Count == 0 || _smoothedAnchorPositions == null || _smoothedAnchorPositions.Count == 0)
            return (0f, 0f);

        double baseAlt = 0.0;
        for (int i = 0; i < _routePlateauAltitudes.Count; i++)
        {
            if (_routePlateauAltitudes[i] != 0.0) { baseAlt = _routePlateauAltitudes[i]; break; }
        }
        if (baseAlt == 0.0) return (0f, 0f);

        int count = Mathf.Min(_smoothedAnchorPositions.Count, _routePlateauAltitudes.Count);
        if (count == 1)
        {
            float alt0 = (float)_routePlateauAltitudes[0];
            return (alt0, (float)(_routePlateauAltitudes[0] - baseAlt));
        }

        progress = Mathf.Clamp01(progress);
        float totalDist = 0f;
        List<float> segDists = new List<float>(count - 1);
        for (int i = 0; i < count - 1; i++)
        {
            float d = Vector3.Distance(_smoothedAnchorPositions[i], _smoothedAnchorPositions[i + 1]);
            segDists.Add(d);
            totalDist += d;
        }

        if (totalDist < 0.001f)
        {
            float alt0 = (float)_routePlateauAltitudes[0];
            return (alt0, (float)(_routePlateauAltitudes[0] - baseAlt));
        }

        float targetDist = totalDist * progress;
        float accum = 0f;
        for (int i = 0; i < segDists.Count; i++)
        {
            if (accum + segDists[i] >= targetDist)
            {
                float t = segDists[i] > 0.0001f ? (targetDist - accum) / segDists[i] : 0f;
                double aAlt = _routePlateauAltitudes[i]     != 0.0 ? _routePlateauAltitudes[i]     : baseAlt;
                double bAlt = _routePlateauAltitudes[i + 1] != 0.0 ? _routePlateauAltitudes[i + 1] : baseAlt;
                double interpAlt = aAlt + t * (bAlt - aAlt);
                return ((float)interpAlt, (float)(interpAlt - baseAlt));
            }
            accum += segDists[i];
        }

        double lastAlt = _routePlateauAltitudes[count - 1] != 0.0 ? _routePlateauAltitudes[count - 1] : baseAlt;
        return ((float)lastAlt, (float)(lastAlt - baseAlt));
    }

    /// <summary>
    /// PLATEAU相対勾配の基準アンカー初期Y座標を取得（一度確定したらロックし、遠く離れた後のARCoreによる勝手なY変動を遮断する）
    /// </summary>
    private float GetLockedBaseWorldY(int baseIdx, float fallbackY)
    {
        if (_hasLockedBaseWorldY) return _lockedBaseWorldY;

        if (_routeAnchors != null && baseIdx >= 0 && baseIdx < _routeAnchors.Count && _routeAnchors[baseIdx] != null)
        {
            float y = baseIdx < _smoothedAnchorPositions.Count
                ? _smoothedAnchorPositions[baseIdx].y
                : _routeAnchors[baseIdx].transform.position.y;
            _lockedBaseWorldY   = y;
            _hasLockedBaseWorldY = true;
            return _lockedBaseWorldY;
        }
        return fallbackY;
    }

    /// <summary>
    /// インデックス i のアンカーについて、PLATEAU相対勾配＋50mごとのリベース補正を反映した基準Y座標を返す
    /// （UsePlateauRelativeHeight が true かつ PLATEAU標高が有効な場合: ロック済み始点アンカーY + _smoothedRebaseOffsetY + (alt[i] - alt[0])）
    /// </summary>
    private float GetBaseAnchorY(int i, float fallbackY)
    {
        if (!UsePlateauRelativeHeight || _routePlateauAltitudes == null || i >= _routePlateauAltitudes.Count)
            return fallbackY + _smoothedRebaseOffsetY;

        double altI = _routePlateauAltitudes[i];
        if (altI == 0.0) return fallbackY + _smoothedRebaseOffsetY;

        // 基準となる最初の有効なアンカーを探す
        int baseIdx = -1;
        for (int k = 0; k < _routePlateauAltitudes.Count; k++)
        {
            if (_routePlateauAltitudes[k] != 0.0) { baseIdx = k; break; }
        }
        if (baseIdx < 0) return fallbackY + _smoothedRebaseOffsetY;

        float baseWorldY = GetLockedBaseWorldY(baseIdx, fallbackY);

        float relY = (float)(altI - _routePlateauAltitudes[baseIdx]);
        return baseWorldY + _smoothedRebaseOffsetY + relY;
    }

    private void UpdateGroundOffset()
    {
        if (_routeAnchors == null || _routeAnchors.Count < 2 || Camera.main == null) return;

        Vector3 camPos = Camera.main.transform.position;
        Vector2 camXZ  = new Vector2(camPos.x, camPos.z);

        // ── 一定距離（HeightResetDistance = 50m）ごとの高さ基準リセット（リベース）判定 ──
        if (!_hasRebaseOrigin)
        {
            _lastRebaseCamXZ   = camXZ;
            _hasRebaseOrigin   = true;
            _distSinceLastRebase = 0f;
        }
        else if (HeightResetDistance > 0f)
        {
            float stepDist = Vector2.Distance(camXZ, _lastRebaseCamXZ);
            // 1フレームの異常ジャンプ（ワープ等）を除き歩行距離を積算
            if (stepDist > 0.001f && stepDist < 10.0f)
            {
                _distSinceLastRebase += stepDist;
                _lastRebaseCamXZ = camXZ;
            }
            else if (stepDist >= 10.0f)
            {
                _lastRebaseCamXZ = camXZ;
            }

            if (_distSinceLastRebase >= HeightResetDistance)
            {
                // 現在たまっている _camGroundOffsetY（カメラ足元高さと基準アンカー＋PLATEAU高さのズレ）を
                // 基準高さ側（_rebaseCumulativeOffsetY）に吸収させ、ground_offset_y を 0 にリセットする
                _rebaseCumulativeOffsetY += _camGroundOffsetY;
                _distSinceLastRebase = 0f;
                _rebaseCount++;
                Debug.Log($"[HeightRebase] #{_rebaseCount}: {HeightResetDistance:F0}m歩行到達 → 累積ドリフト {_camGroundOffsetY:+0.00;-0.00;0.00}m を基準高さへ吸収リセット (TotalRebase={_rebaseCumulativeOffsetY:+0.00;-0.00;0.00}m)");
            }
        }

        // リベース補正量を滑らかに更新（リセットの瞬間にドットやキャラが跳ねないようにする）
        _smoothedRebaseOffsetY = Mathf.SmoothDamp(_smoothedRebaseOffsetY, _rebaseCumulativeOffsetY, ref _rebaseOffsetVelocity, RebaseSmoothTime);

        float camY = camPos.y;
        float estimatedGroundY = camY - EyeHeightMeters;

        // ユーザーの現在地（カメラ位置）をルートに投影して、ユーザー足元の基準Yを取得
        var (projPoint, userProgress) = GetProjectedProgressOnRoute(_smoothedAnchorPositions);
        float userGroundBaseY;
        var (plateauAlt, plateauRelY) = GetRoutePlateauHeight(userProgress);
        if (UsePlateauRelativeHeight && plateauAlt != 0f && _smoothedAnchorPositions.Count > 0)
        {
            float baseWorldY = GetLockedBaseWorldY(0, _smoothedAnchorPositions[0].y);
            userGroundBaseY = baseWorldY + _smoothedRebaseOffsetY + plateauRelY;
        }
        else
        {
            userGroundBaseY = GetRawRouteAnchorY(userProgress) + _smoothedRebaseOffsetY;
        }

        float targetOffsetY = estimatedGroundY - userGroundBaseY;

        // 手ブレなどを考慮してオフセットを滑らかに更新
        _camGroundOffsetY = Mathf.SmoothDamp(_camGroundOffsetY, targetOffsetY, ref _camGroundOffsetVelocity, GroundOffsetSmoothTime);
    }

    /// <summary>
    /// スムージング適用済み、かつPLATEAU相対勾配＋Step 2（推定地面）のY座標補正を施したポイントリストを取得する
    /// </summary>
    private List<Vector3> GetLiveRoutePoints()
    {
        if (_routeAnchors == null) return new List<Vector3>();
        var pts = new List<Vector3>(_routeAnchors.Count);
        
        Vector3 camPos = Camera.main != null ? Camera.main.transform.position : Vector3.zero;

        for (int i = 0; i < _routeAnchors.Count; i++)
        {
            Vector3 pt = Vector3.zero;
            if (i < _smoothedAnchorPositions.Count)
            {
                pt = _smoothedAnchorPositions[i];
            }
            else if (_routeAnchors[i] != null && _routeAnchors[i].trackingState == TrackingState.Tracking)
            {
                pt = _routeAnchors[i].transform.position;
            }
            else if (i < _routePoints.Count)
            {
                pt = _routePoints[i];
            }

            // ④ PLATEAUの相対勾配がある場合は、Terrainアンカーの階段状Yを滑らかなPLATEAU相対高さに置き換える
            pt.y = GetBaseAnchorY(i, pt.y);

            // Step 2: 距離に応じた推定地面オフセットの適用
            // カメラからの距離を求め、遠方になるにつれオフセットを0にフェードアウトさせる
            float distToCam = Vector3.Distance(new Vector3(pt.x, 0, pt.z), new Vector3(camPos.x, 0, camPos.z));
            float blendWeight = Mathf.Clamp01(1f - (distToCam / GroundOffsetBlendDistance));
            pt.y += _camGroundOffsetY * blendWeight;

            pts.Add(pt);
        }
        return pts;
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
            destination = new { location = new { latLng = new { latitude = destinationPlace.location.latitude, longitude = destinationPlace.location.longitude } } },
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

            // 横断ゾーンと横断フラグをリセット（新ルート確定時）
            _crossingZonesDirty  = true;
            _crossingStopActive  = false;
            if (_ufoController != null) _ufoController.isWaiting = false;
            _crossingGraceActive = false;
            _crossingLagPaused   = false;
            _cachedCrossingDist  = float.MaxValue;
            _nextCrossingCheckTime = 0f;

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
        _lastStatusMessage = message;
        Debug.Log(message);
        if (StatusText != null)
        {
            StatusText.text = BuildStatusWithAccuracy(message);
        }
    }

    /// <summary>
    /// ステータステキストに現在の水平精度を常時サフィックス表示する文字列を生成する。
    /// </summary>
    private string BuildStatusWithAccuracy(string message)
    {
        if (EarthManager == null) return message;
        return $"{message}\n{GetFittingQualityLine()}";
    }

    /// <summary>
    /// 現在の高さ関連データを取得するヘルパーメソッド
    /// </summary>
    private (float camY, float nearestAnchorY, float diffY, float rangeY) GetHeightDiagnostics()
    {
        float camY = Camera.main != null ? Camera.main.transform.position.y : 0f;
        float nearestAnchorY = 0f;
        float rangeY = 0f;
        
        int total = _smoothedAnchorPositions?.Count ?? 0;
        if (total > 0)
        {
            // 進行度から現在位置直下の補間アンカー高さを取得
            nearestAnchorY = GetRawRouteAnchorY(_currentRouteProgress);
            
            // 前方5アンカーの高さの変動幅を計算
            int currentIdx = Mathf.Clamp(Mathf.FloorToInt(_currentRouteProgress * total), 0, total - 1);
            float minY = _smoothedAnchorPositions[currentIdx].y;
            float maxY = _smoothedAnchorPositions[currentIdx].y;
            int checkCount = Mathf.Min(5, total - currentIdx);
            for (int i = 0; i < checkCount; i++)
            {
                float y = _smoothedAnchorPositions[currentIdx + i].y;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
            rangeY = maxY - minY;
        }

        return (camY, nearestAnchorY, camY - nearestAnchorY, rangeY);
    }

    /// <summary>
    /// 移動中のキャラクターの実寸（ワールド空間）を Renderer.bounds から取得する。
    /// スケール（localScale）や親の影響を含んだ「実際に画面に出ている大きさ」。
    /// 取得できない場合は false を返す。
    /// </summary>
    private bool TryGetCharacterWorldBounds(out float height, out float footY, out float headY)
    {
        height = footY = headY = 0f;
        GameObject target = _movingPrefab != null ? _movingPrefab : _currentLocationCharacter;
        if (target == null) return false;

        // 子オブジェクトのRendererを使い回す（ログは2秒間隔なので毎回取得でも負荷は小さいが、
        // 対象が変わったときだけ再取得してGCを避ける）
        if (_charBoundsTarget != target)
        {
            _charBoundsTarget    = target;
            _charBoundsRenderers = target.GetComponentsInChildren<Renderer>();
        }
        if (_charBoundsRenderers == null || _charBoundsRenderers.Length == 0) return false;

        bool has = false;
        Bounds b = default;
        foreach (var r in _charBoundsRenderers)
        {
            if (r == null || !r.enabled) continue;
            if (!has) { b = r.bounds; has = true; }
            else      { b.Encapsulate(r.bounds); }
        }
        if (!has) return false;

        footY  = b.min.y;
        headY  = b.max.y;
        height = b.size.y;
        return true;
    }

    private GameObject _charBoundsTarget;       // 実寸計測の対象キャラクター
    private Renderer[] _charBoundsRenderers;    // 対象のRendererキャッシュ

    /// <summary>
    /// VPSフィッティング品質の1行サマリー文字列を生成する。
    /// 🟢 良好 / 🟡 普通 / 🔴 不良 をバッジとして先頭に表示し、
    /// 水平精度・方位精度・アンカーロスト率を並べる。
    /// </summary>
    private string GetFittingQualityLine()
    {
        if (EarthManager == null) return "📡 EarthManager なし";

        if (EarthManager.EarthTrackingState != TrackingState.Tracking)
            return $"🔴 VPS: ロスト ({EarthManager.EarthTrackingState})";

        var pose     = EarthManager.CameraGeospatialPose;
        float hAcc   = (float)pose.HorizontalAccuracy;
        float yAcc   = (float)pose.OrientationYawAccuracy;

        // アンカーロスト率を計算
        int total    = _routeAnchors?.Count ?? 0;
        int lost     = 0;
        if (_routeAnchors != null)
            foreach (var a in _routeAnchors)
                if (a == null || a.trackingState != TrackingState.Tracking) lost++;
        float lostRate = total > 0 ? (float)lost / total : 0f;

        // 品質バッジの決定
        string badge;
        if      (hAcc <= 5f  && yAcc <= 5f  && lostRate < 0.10f) badge = "🟢";
        else if (hAcc <= 10f && yAcc <= 15f && lostRate < 0.30f) badge = "🟡";
        else                                                       badge = "🔴";

        string lostStr = total > 0 ? $" ロスト:{lost}/{total}" : "";
        string vpsStr = $"{badge} VPS: 水平{hAcc:F1}m 方位{yAcc:F0}°{lostStr}";

        var hDiag = GetHeightDiagnostics();
        string heightStr = $"\n📐 高さ: カメラ{hDiag.camY:F1}m アンカー{hDiag.nearestAnchorY:F1}m 差{hDiag.diffY:F1}m";

        string logStr = "";
        if (_fitLogWriter != null)
        {
            logStr = "\n📝 ログ記録中";
        }
        else if (_logJustSaved)
        {
            logStr = "\n💾 ログ保存完了";
        }
        else if (_isMoving)
        {
            logStr = "\n⏸ ログ停止中";
        }

        /* 画面外ガイド文字列の連結（無効化中）
        string destStr = "";
        if (ShowDestinationGuidance && !string.IsNullOrEmpty(_destGuideMessage))
        {
            destStr = $"\n{_destGuideMessage}";
        }
        return vpsStr + heightStr + destStr + logStr;
        */
        return vpsStr + heightStr + logStr;
    }

    /// <summary>
    /// Update()から呼ばれ、精度値のみをリフレッシュしてStatusTextを再描画する。
    /// </summary>
    private void RefreshStatusTextWithAccuracy()
    {
        if (StatusText == null || EarthManager == null) return;
        StatusText.text = BuildStatusWithAccuracy(_lastStatusMessage);
    }

    private float _lastHeightDiff = float.MaxValue;

    /// <summary>
    /// 走行中に精度がナビ開始時より大幅に劣化していたらWarningログを出す。
    /// </summary>
    private void CheckAccuracyDegradation()
    {
        if (!_isMoving || EarthManager == null) return;
        if (EarthManager.EarthTrackingState != TrackingState.Tracking) return;

        float hAcc = (float)EarthManager.CameraGeospatialPose.HorizontalAccuracy;

        // 最良精度を更新
        if (hAcc < _bestHorizontalAccuracy)
            _bestHorizontalAccuracy = hAcc;

        // 最良値から5m以上悪化していたらWarning
        if (_bestHorizontalAccuracy < float.MaxValue && hAcc > _bestHorizontalAccuracy + 5f)
        {
            Debug.LogWarning(
                $"[Fitting] ⚠️ VPS精度が劣化しています: 最良 {_bestHorizontalAccuracy:F1}m → 現在 {hAcc:F1}m " +
                $"(+{hAcc - _bestHorizontalAccuracy:F1}m)  進行度: {_currentRouteProgress * 100f:F0}%"
            );
        }

        // 精度が20m超になったら強めに警告
        if (hAcc > 20f)
        {
            Debug.LogWarning(
                $"[Fitting] 🔴 VPS水平精度が20mを超えました ({hAcc:F1}m)。AR表示にズレが生じる可能性があります。"
            );
        }

        // 高さ変動の警告
        var hDiag = GetHeightDiagnostics();
        if (_lastHeightDiff != float.MaxValue)
        {
            float diffChange = Mathf.Abs(hDiag.diffY - _lastHeightDiff);
            if (diffChange > 0.5f)
            {
                Debug.LogWarning($"[Fitting] ⚠️ 高低差が急激に変動しました: 以前 {_lastHeightDiff:F1}m → 現在 {hDiag.diffY:F1}m (変動 {diffChange:F1}m)");
            }
        }
        _lastHeightDiff = hDiag.diffY;
    }

    /// <summary>
    /// 移動開始時にCSVログファイルをオープンする。
    /// 内部ストレージ(persistentDataPath)に書き込み、CloseFitLog時にMediaStoreでDownloadsへコピーする。
    /// </summary>
    private string _fitLogTempPath; // 一時ファイルパス（内部ストレージ）

    private const float EyeHeightMeters = 1.5f;

    private void OpenFitLog()
    {
        _logJustSaved = false;
        try
        {
            // 常にアプリ内部ストレージに書き込む（権限不要）
            string dir  = UnityEngine.Application.persistentDataPath;
            string name = $"fit_log_{System.DateTime.Now:yyyyMMdd_HHmmss}.csv";
            _fitLogTempPath = System.IO.Path.Combine(dir, name);
            _fitLogWriter = new System.IO.StreamWriter(_fitLogTempPath, false, System.Text.Encoding.UTF8);
            // ログヘッダー（dest_dist_m, dest_yaw_diff, dest_in_view は無効化）
            _fitLogWriter.WriteLine("timestamp,time_s,progress_pct,hAcc_m,yAcc_deg,anchors_total,anchors_lost,lost_rate,cam_y,nearest_anchor_y,height_diff,anchor_y_range,char_height,char_foot_y,char_head_y,est_ground_y,ground_anchor_diff,char_pos_y,raw_anchor_y,ground_offset_y,char_blend_weight,plateau_alt,plateau_rel_y,rebase_count,rebase_offset_y,dist_since_rebase");
            Debug.Log($"[Fitting] 走行ログ開始: {_fitLogTempPath}");
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[Fitting] ログファイルを開けませんでした: {e.Message}");
            _fitLogWriter = null;
        }
    }

    /// <summary>
    /// 移動終了時にCSVをクローズし、Android 10+ ではMediaStore.Downloadsにコピーして
    /// 端末のDownloadsフォルダ（ファイルマネージャーで確認可能）に保存する。
    /// </summary>
    private void CloseFitLog()
    {
        if (_fitLogWriter == null) return;
        try { _fitLogWriter.Close(); } catch { }
        _fitLogWriter = null;
        Debug.Log("[Fitting] 走行ログ終了");

        // パスをローカルに退避してからnullクリア（CopyLogToDownloads内で参照するため）
        string pathToSave = _fitLogTempPath;
        _fitLogTempPath = null;

#if UNITY_ANDROID && !UNITY_EDITOR
        if (!string.IsNullOrEmpty(pathToSave) && System.IO.File.Exists(pathToSave))
        {
            CopyLogToDownloads(pathToSave);
        }
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    /// <summary>
    /// Android 10+(API 29+)のMediaStore.Downloads APIを使い、
    /// 内部ストレージのCSVをDownloadsフォルダにコピーする。
    /// </summary>
    private void CopyLogToDownloads(string srcPath)
    {
        try
        {
            string fileName = System.IO.Path.GetFileName(srcPath);
            byte[] csvBytes = System.IO.File.ReadAllBytes(srcPath);

            var context  = GetAndroidContext();
            var resolver = context.Call<AndroidJavaObject>("getContentResolver");

            // ContentValues を作成
            var values = new AndroidJavaObject("android.content.ContentValues");
            values.Call("put", "title",        fileName);
            values.Call("put", "display_name", fileName);
            values.Call("put", "mime_type",    "text/csv");
            values.Call("put", "is_pending",   1);

            // MediaStore.Downloads.EXTERNAL_CONTENT_URI を取得
            var mediaStoreDownloads = new AndroidJavaClass("android.provider.MediaStore$Downloads");
            var downloadsUri = mediaStoreDownloads.GetStatic<AndroidJavaObject>("EXTERNAL_CONTENT_URI");

            var itemUri = resolver.Call<AndroidJavaObject>("insert", downloadsUri, values);
            if (itemUri == null)
            {
                Debug.LogWarning("[Fitting] MediaStore: insert失敗。URIがnullです。");
                return;
            }

            // OutputStream に書き込み
            var stream = resolver.Call<AndroidJavaObject>("openOutputStream", itemUri);
            if (stream == null)
            {
                Debug.LogWarning("[Fitting] MediaStore: openOutputStream失敗。");
                return;
            }
            stream.Call("write", csvBytes);
            stream.Call("close");

            // is_pending を解除して確定
            var finalValues = new AndroidJavaObject("android.content.ContentValues");
            finalValues.Call("put", "is_pending", 0);
            resolver.Call<int>("update", itemUri, finalValues, null, null);

            Debug.Log($"[Fitting] CSVをDownloadsに保存しました: {fileName}");
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[Fitting] MediaStoreへのコピーに失敗しました: {e.Message}");
            Debug.LogWarning($"[Fitting] ADB経由で取得: adb pull \"{srcPath}\"");
        }
    }


    private static AndroidJavaObject GetAndroidContext()
    {
        using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
        return player.GetStatic<AndroidJavaObject>("currentActivity");
    }
#endif


    /// <summary>
    /// 現在のVPS精度・進行度をCSVに1行書き込む。
    /// </summary>
    private void WriteFitLogEntry()
    {
        if (_fitLogWriter == null || EarthManager == null) return;
        if (EarthManager.EarthTrackingState != TrackingState.Tracking) return;

        float elapsed  = _navStartTime >= 0f ? Time.time - _navStartTime : 0f;
        float progPct  = _currentRouteProgress * 100f;
        var   pose     = EarthManager.CameraGeospatialPose;
        float hAcc     = (float)pose.HorizontalAccuracy;
        float yAcc     = (float)pose.OrientationYawAccuracy;

        int total = _routeAnchors?.Count ?? 0;
        int lost  = 0;
        if (_routeAnchors != null)
            foreach (var a in _routeAnchors)
                if (a == null || a.trackingState != TrackingState.Tracking) lost++;
        float lostRate = total > 0 ? (float)lost / total : 0f;

        var hDiag = GetHeightDiagnostics();

        float charHeight = 0f, charFootY = 0f, charHeadY = 0f;
        TryGetCharacterWorldBounds(out charHeight, out charFootY, out charHeadY);

        float estimatedGroundY = hDiag.camY - EyeHeightMeters;
        float groundAnchorDiff = estimatedGroundY - hDiag.nearestAnchorY;

        float charPosY = _movingPrefab != null ? _movingPrefab.transform.position.y : (_currentLocationCharacter != null ? _currentLocationCharacter.transform.position.y : 0f);
        float rawAnchorY = hDiag.nearestAnchorY;
        float groundOffsetY = _camGroundOffsetY;

        float charBlendWeight = 0f;
        if (Camera.main != null && _movingPrefab != null)
        {
            Vector3 camP = Camera.main.transform.position;
            Vector3 chrP = _movingPrefab.transform.position;
            float distToCam = Vector3.Distance(new Vector3(chrP.x, 0, chrP.z), new Vector3(camP.x, 0, camP.z));
            charBlendWeight = Mathf.Clamp01(1f - (distToCam / GroundOffsetBlendDistance));
        }

        var (plateauAlt, plateauRelY) = GetRoutePlateauHeight(_currentRouteProgress);

        string nowStr = System.DateTime.Now.ToString("HH:mm:ss.fff");

        try
        {
            _fitLogWriter.WriteLine(
                $"{nowStr},{elapsed:F1},{progPct:F1},{hAcc:F2},{yAcc:F1},{total},{lost},{lostRate:F3},{hDiag.camY:F2},{hDiag.nearestAnchorY:F2},{hDiag.diffY:F2},{hDiag.rangeY:F2},{charHeight:F3},{charFootY:F3},{charHeadY:F3},{estimatedGroundY:F3},{groundAnchorDiff:F3},{charPosY:F3},{rawAnchorY:F3},{groundOffsetY:F3},{charBlendWeight:F3},{plateauAlt:F3},{plateauRelY:F3},{_rebaseCount},{_smoothedRebaseOffsetY:F3},{_distSinceLastRebase:F1}"
                // + $",{_lastDestDist:F1},{_lastDestYawDiff:F1},{(_lastDestInView ? 1 : 0)}"
            );
            _fitLogWriter.Flush();
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[Fitting] ログ書き込みエラー: {e.Message}");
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
        if (_destinationObject != null)
        {
            Destroy(_destinationObject);
            _destinationObject = null;
        }
        _destinationAnchor = null;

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
        if (_destinationObject != null)
        {
            Destroy(_destinationObject);
            _destinationObject = null;
        }
        _destinationAnchor = null;
        _hasDestinationLatLng = false;
        foreach (var anchor in _routeAnchors)
            Destroy(anchor.gameObject);
        _routeAnchors.Clear();
        _routePoints.Clear();
        _smoothedAnchorPositions.Clear();
        _routePlateauAltitudes.Clear();
        _characterVelocity = Vector3.zero;
        _camGroundOffsetY = 0f;
        _camGroundOffsetVelocity = 0f;
        _rebaseCumulativeOffsetY = 0f;
        _smoothedRebaseOffsetY   = 0f;
        _rebaseOffsetVelocity    = 0f;
        _hasRebaseOrigin         = false;
        _distSinceLastRebase     = 0f;
        _rebaseCount             = 0;
        _hasLockedBaseWorldY     = false;
        _lockedBaseWorldY       = 0f;

        // LineRendererをリセット
        if (_routeParticleSystem != null)
            _routeParticleSystem.Clear();
        _crosswalkGraceActive = false;
        _crosswalkGraceTargetProgress = 0f;

        int total = routePath.Count;
        Debug.Log($"[DrawRoute] 順次アンカー解決を開始。合計 {total} 点");

        // ★目的地が400m等遠くても最初からキャットタワーが見えるよう、アンカー解決前に目的地オブジェクトを生成しておく
        if (total > 0 && DestinationPrefab != null)
        {
            _destinationLatLng = routePath[total - 1];
            _hasDestinationLatLng = true;
            _destinationObject = Instantiate(DestinationPrefab);
            _destinationObject.name = "DestinationCatTower";
            _destinationObject.transform.SetParent(null, true);
            _destinationObject.transform.rotation   = Quaternion.identity;
            _destinationObject.transform.localScale = Vector3.one * Mathf.Max(0.1f, DestinationScale);
            UpdateDestinationVisibility();
            Debug.Log($"[DrawRoute] 目的地キャットタワーを先行生成 Lat:{_destinationLatLng.latitude:F6} Lng:{_destinationLatLng.longitude:F6} Alt:{_destinationLatLng.altitude:F2}m");
        }

        // ─── A案: 1点ずつ順番に解決 ───────────────────────
        for (int i = 0; i < total; i++)
        {
            bool isCurrentLocation = (i == 0);
            bool isDestination     = (i == total - 1);
            SetStatusText($"アンカーを配置中... ({i + 1}/{total})");
            yield return StartCoroutine(ResolveAndAddAnchorSequential(routePath[i], isCurrentLocation, isDestination));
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
                    anchorObject.transform.localScale = Vector3.one * Mathf.Max(0.1f, CharacterScale);
                    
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
            _smoothedAnchorPositions.Add(result.Anchor.transform.position);
            _routePlateauAltitudes.Add(point.altitude);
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
    private IEnumerator ResolveAndAddAnchorSequential(LatLng point, bool isCurrentLocation, bool isDestination = false)
    {
        Quaternion rotation = Quaternion.Euler(0f, 90f, 0f);
        var promise = AnchorManager.ResolveAnchorOnTerrainAsync(point.latitude, point.longitude, 0.2, rotation);
        yield return promise;
        var result = promise.Result;

        if (result.TerrainAnchorState == TerrainAnchorState.Success && result.Anchor != null)
        {
            Debug.Log($"[Anchor] 解決成功 [{_routeAnchors.Count}] TrackingState:{result.Anchor.trackingState} PlateauAlt:{point.altitude:F2}m");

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
                anchorObject.transform.localScale    = Vector3.one * Mathf.Max(0.1f, CharacterScale);

                foreach (var sr in anchorObject.GetComponentsInChildren<SkinnedMeshRenderer>())
                    sr.updateWhenOffscreen = true;

                _currentLocationAnchor    = result.Anchor;
                _currentLocationCharacter = anchorObject;

                Debug.Log($"[DrawRoute] 現在地キャラクター配置完了 Lat:{point.latitude:F6} Lng:{point.longitude:F6}");
            }

            // 目的地（最後のポイント）のアンカーが解決できた場合は保持
            if (isDestination)
            {
                _destinationAnchor = result.Anchor;
                if (_destinationObject == null && DestinationPrefab != null)
                {
                    _destinationObject = Instantiate(DestinationPrefab);
                    _destinationObject.name = "DestinationCatTower";
                    _destinationObject.transform.SetParent(null, true);
                    _destinationObject.transform.rotation   = Quaternion.identity;
                    _destinationObject.transform.localScale = Vector3.one * Mathf.Max(0.1f, DestinationScale);
                }
                Debug.Log($"[DrawRoute] 目的地アンカー紐付け完了 Lat:{point.latitude:F6} Lng:{point.longitude:F6} Scale:{DestinationScale}");
            }

            _routeAnchors.Add(result.Anchor);
            _smoothedAnchorPositions.Add(result.Anchor.transform.position);
            _routePlateauAltitudes.Add(point.altitude);
        }
        else
        {
            Debug.LogWarning($"[DrawRoute] アンカー解決失敗 点{_routeAnchors.Count} ({point.latitude:F6},{point.longitude:F6}) 状態:{result.TerrainAnchorState}");
        }
    }

    /// <summary>
    /// カメラの farClipPlane を維持したまま、farClipPlane より遠くにある目的地オブジェクト（キャットタワー）を
    /// 視線上の手前に縮尺補正して投影配置する。
    /// 400mなど遠方で最終アンカーが未解決（または未トラッキング）の場合も、
    /// 現在地のカメラGeospatialPoseと目的地の緯度・経度・PLATEAU標高から正確な3D位置を算出して表示する。
    /// </summary>
    private void UpdateDestinationVisibility()
    {
        Camera cam = Camera.main;

        // ─── デバッグ前面スポーンモード ────────────────────────────
        // Inspectorで DebugSpawnTowerInFront をONにすると、カメラの真正面（DebugTowerDistance m先）に
        // テスト用キャットタワーを強制配置し、外観・光柱・ライティングの確認ができる
        if (DebugSpawnTowerInFront && cam != null)
        {
            if (_destinationObject == null && DestinationPrefab != null)
            {
                _destinationObject = Instantiate(DestinationPrefab);
                _destinationObject.name = "DestinationCatTower_Debug";
            }
            if (_destinationObject != null)
            {
                Vector3 fwdH = cam.transform.forward;
                fwdH.y = 0f;
                if (fwdH.sqrMagnitude < 0.001f) fwdH = Vector3.forward;
                fwdH.Normalize();

                Vector3 debugPos = cam.transform.position + fwdH * DebugTowerDistance;
                debugPos.y = cam.transform.position.y - EyeHeightMeters + DestinationElevationOffset;

                _destinationObject.transform.position   = debugPos;
                _destinationObject.transform.localScale = Vector3.one * Mathf.Max(0.1f, DestinationScale);
                // _lastDestDist    = DebugTowerDistance;
                // _lastDestYawDiff = 0f;
                // _lastDestInView  = true;
                // _destGuideMessage = $"🎯 [デバッグ] タワー前方表示中 ({DebugTowerDistance:F0}m)";
                return;
            }
        }

        if (_destinationObject == null) return;

        Vector3 truePos = Vector3.zero;
        bool hasValidPos = false;

        // 1) 目的地アンカーが解決済みかつ Tracking 中ならその座標を使用
        if (_destinationAnchor != null && _destinationAnchor.trackingState == TrackingState.Tracking)
        {
            truePos = _destinationAnchor.transform.position;
            if (_smoothedAnchorPositions != null && _smoothedAnchorPositions.Count > 0)
            {
                int lastIdx = _smoothedAnchorPositions.Count - 1;
                truePos = _smoothedAnchorPositions[lastIdx];
                truePos.y = GetBaseAnchorY(lastIdx, truePos.y);
            }
            hasValidPos = true;
        }
        // 2) 遠方（例: 400m先）でアンカーが未解決または未トラッキングの場合は、カメラまたは先頭アンカーから緯度経度・PLATEAU標高差で計算
        else if (_hasDestinationLatLng && EarthManager != null && EarthManager.EarthTrackingState == TrackingState.Tracking && cam != null)
        {
            var camPose = EarthManager.CameraGeospatialPose;
            double cosLat = System.Math.Cos(camPose.Latitude * System.Math.PI / 180.0);
            float dEast  = (float)((_destinationLatLng.longitude - camPose.Longitude) * 111320.0 * cosLat);
            float dNorth = (float)((_destinationLatLng.latitude  - camPose.Latitude)  * 111320.0);

            // EUN座標系からUnityワールド座標への水平変換（カメラのYaw回転とHeadingから北方向ベクトルを算出）
            Quaternion eunToWorld = cam.transform.rotation * Quaternion.Inverse(camPose.EunRotation);
            Vector3 horizontalOffset = eunToWorld * new Vector3(dEast, 0f, dNorth);
            horizontalOffset.y = 0f;

            // 高さの算出：先頭アンカーとPLATEAU標高があればPLATEAU相対標高を使用、なければカメラ足元高さを基準にする
            float destY = cam.transform.position.y - EyeHeightMeters;
            if (UsePlateauRelativeHeight && _destinationLatLng.altitude != 0.0
                && _routePlateauAltitudes != null && _routePlateauAltitudes.Count > 0 && _routePlateauAltitudes[0] != 0.0
                && _smoothedAnchorPositions != null && _smoothedAnchorPositions.Count > 0)
            {
                float relY = (float)(_destinationLatLng.altitude - _routePlateauAltitudes[0]);
                float baseWorldY = GetLockedBaseWorldY(0, _smoothedAnchorPositions[0].y);
                destY = baseWorldY + _smoothedRebaseOffsetY + relY;
            }

            truePos = new Vector3(cam.transform.position.x + horizontalOffset.x, destY, cam.transform.position.z + horizontalOffset.z);
            hasValidPos = true;
        }

        if (!hasValidPos) return;

        // 地面オフセットと浮上オフセット（アスファルト下への潜り込み防止）
        // ※ランドマークUFO本体の上空35m配置は Prefab 内部（UFO_Float の localPosition.y）で行うため、
        //   ルート原点は目的地の地面位置に維持し、遠方投影時の方向ズレ・手前ズレを防ぐ
        truePos.y += DestinationElevationOffset;

        // カメラからの水平距離に応じた局所地面オフセットをブレンド
        if (cam != null)
        {
            Vector2 camXZ  = new Vector2(cam.transform.position.x, cam.transform.position.z);
            Vector2 destXZ = new Vector2(truePos.x, truePos.z);
            float distXZ   = Vector2.Distance(camXZ, destXZ);
            float weight   = Mathf.Clamp01(1.0f - (distXZ / GroundOffsetBlendDistance));
            truePos.y += _camGroundOffsetY * weight;
        }

        float baseScale = Mathf.Max(0.1f, DestinationScale);

        if (cam == null || !KeepDestinationVisibleBeyondFarClip)
        {
            _destinationObject.transform.position   = truePos;
            _destinationObject.transform.localScale = Vector3.one * baseScale;
            // UpdateDestinationGuidanceTelemetry(cam, truePos, truePos);
            return;
        }

        Vector3 camPos = cam.transform.position;
        Vector3 toDest = truePos - camPos;
        float dist     = toDest.magnitude;

        // ★farClipPlane(50m)より遠い場合のみ、視線上の farClipPlane * 0.75 (37.5m先) に縮尺補正して投影
        //   37.5m以内は実座標そのまま配置することで「手前に寄って見える」違和感を防ぐ
        float maxRenderDist = Mathf.Max(12.0f, cam.farClipPlane * 0.75f);

        Vector3 renderPos;
        Vector3 renderScale;

        if (dist > maxRenderDist)
        {
            float posRatio   = maxRenderDist / dist;
            float effectiveDistForScale = Mathf.Min(dist, 150.0f);
            float scaleRatio = maxRenderDist / effectiveDistForScale;

            renderPos = camPos + toDest * posRatio;
            // 投影先の高さが手前の足元地面より沈み込んでオクルージョン遮蔽されるのを防ぐ
            float minGroundY = camPos.y - EyeHeightMeters + DestinationElevationOffset * 0.5f;
            if (renderPos.y < minGroundY) renderPos.y = minGroundY;

            renderScale = Vector3.one * (baseScale * scaleRatio);
        }
        else
        {
            renderPos   = truePos;
            renderScale = Vector3.one * baseScale;
        }

        _destinationObject.transform.position   = renderPos;
        _destinationObject.transform.localScale = renderScale;

        // 画面外ガイドとテレメトリの更新（※無効化中）
        // UpdateDestinationGuidanceTelemetry(cam, truePos, renderPos);
    }

    /* ─── 画面外ガイド・テレメトリ計算（※現在無効化中） ───
    private void UpdateDestinationGuidanceTelemetry(Camera cam, Vector3 truePos, Vector3 renderPos)
    {
        if (cam == null) return;
        Vector3 camPos = cam.transform.position;
        Vector3 toDest = truePos - camPos;
        _lastDestDist  = toDest.magnitude;

        Vector3 camFwdH  = new Vector3(cam.transform.forward.x, 0f, cam.transform.forward.z);
        Vector3 toDestH  = new Vector3(toDest.x, 0f, toDest.z);
        if (camFwdH.sqrMagnitude > 0.001f && toDestH.sqrMagnitude > 0.001f)
            _lastDestYawDiff = Vector3.SignedAngle(camFwdH, toDestH, Vector3.up);
        else
            _lastDestYawDiff = 0f;

        Vector3 vp = cam.WorldToViewportPoint(renderPos);
        _lastDestInView = (vp.z > 0f && vp.x >= 0.05f && vp.x <= 0.95f && vp.y >= 0.05f && vp.y <= 0.95f);

        float absAngle = Mathf.Abs(_lastDestYawDiff);
        if (_lastDestInView)
            _destGuideMessage = $"🎯 目的地: {_lastDestDist:F0}m (視界内)";
        else if (absAngle > 135f)
            _destGuideMessage = $"🎯 目的地: {_lastDestDist:F0}m 🔄 振り返ってください ({_lastDestYawDiff:F0}°)";
        else if (_lastDestYawDiff > 0f)
            _destGuideMessage = $"🎯 目的地: {_lastDestDist:F0}m ➔ 右へ {absAngle:F0}°";
        else
            _destGuideMessage = $"🎯 目的地: {_lastDestDist:F0}m ⬅ 左へ {absAngle:F0}°";
    }
    */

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
        // アクティブなレンダーパイプライン（Built-in RP / URP）に応じて適切なシェーダーを選択する
        // （Built-in RP で URP シェーダーを使うとピンク（マゼンタ）化するため厳密に分岐）
        bool isSRP = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null;
        Shader dotShader = isSRP
            ? (Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default"))
            : (Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color"));
        if (dotShader == null)
        {
            Debug.LogError("[RouteDots] パーティクル用シェーダーが見つかりません！");
            return;
        }

        _dotMaterial = new Material(dotShader);
        // 頂点カラー（emitParams.startColor）で通常区間・横断区間を色分けするためベースは白にする
        // （Unlit/Color のみ頂点カラー非対応なので DotColor を設定）
        _dotMaterial.color = (dotShader.name == "Unlit/Color") ? DotColor : Color.white;
        // URP Particles/Unlit は Surface Type = Transparent が必要
        if (isSRP && dotShader.name.Contains("Universal"))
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
    /// 横断区間のドットは CrossingDotColor で着色する。
    /// </summary>
    private void UpdateRouteParticles()
    {
        if (_routeParticleSystem == null || _routeAnchors == null || _routeAnchors.Count < 2) return;

        // 1) スムージング＆トラッキングチェック済みのライブ経路上ポイントを取得
        var pts = GetLiveRoutePoints();
        if (pts.Count < 2) return;

        // 2) 横断ゾーンのプレ計算（ルート確定時1回のみ、毎フレーム実行しない）
        if (_crossingZonesDirty)
        {
            _precomputedCrossingZones.Clear();
            if (SidewalkSnapper != null && _currentRouteLatLngs != null && _currentRouteLatLngs.Count >= 2)
            {
                bool useLane = SidewalkSnapper.HasLaneCenterData;
                float accumD = 0f;
                int segsCount = Mathf.Min(pts.Count, _currentRouteLatLngs.Count) - 1;
                for (int i = 0; i < segsCount; i++)
                {
                    float segLen = (i < pts.Count - 1) ? Vector3.Distance(pts[i], pts[i + 1]) : 0f;

                    List<double> crossings;
                    if (useLane)
                    {
                        crossings = SidewalkSnapper.GetAllLaneCenterCrossingsOnSegment(
                            _currentRouteLatLngs[i].latitude, _currentRouteLatLngs[i].longitude,
                            _currentRouteLatLngs[i + 1].latitude, _currentRouteLatLngs[i + 1].longitude);
                    }
                    else
                    {
                        double first = SidewalkSnapper.GetDistanceToRouteIntersectionCrossing(
                            _currentRouteLatLngs[i].latitude, _currentRouteLatLngs[i].longitude,
                            _currentRouteLatLngs[i + 1].latitude, _currentRouteLatLngs[i + 1].longitude);
                        double second = SidewalkSnapper.GetDistanceToSecondIntersectionCrossing(
                            _currentRouteLatLngs[i].latitude, _currentRouteLatLngs[i].longitude,
                            _currentRouteLatLngs[i + 1].latitude, _currentRouteLatLngs[i + 1].longitude);
                        crossings = new List<double>();
                        if (first  != double.MaxValue) crossings.Add(first);
                        if (second != double.MaxValue) crossings.Add(second);
                        crossings.Sort();
                    }

                    // crossings を CrossingZoneMergeDistance でグループ化して区間を作る
                    // ★修正: 最小ゾーン幅 3m を両側に追加（幅ゼロ点問題を解消）
                    const float MinZoneHalfWidth = 3.0f;
                    for (int ci = 0; ci < crossings.Count; )
                    {
                        float zoneStart = accumD + (float)crossings[ci];
                        float zoneEnd   = zoneStart;
                        int cj = ci + 1;
                        while (cj < crossings.Count && (accumD + (float)crossings[cj]) <= zoneEnd + CrossingZoneMergeDistance)
                        {
                            zoneEnd = accumD + (float)crossings[cj];
                            cj++;
                        }
                        // 最小幅を確保（交差が1点のみでもゾーンが見えるようにする）
                        zoneStart -= MinZoneHalfWidth;
                        zoneEnd   += MinZoneHalfWidth;

                        // 前の区間とマージできる場合はマージ
                        if (_precomputedCrossingZones.Count > 0 && zoneStart <= _precomputedCrossingZones[_precomputedCrossingZones.Count - 1].end + CrossingZoneMergeDistance)
                        {
                            var last = _precomputedCrossingZones[_precomputedCrossingZones.Count - 1];
                            _precomputedCrossingZones[_precomputedCrossingZones.Count - 1] = (last.start, Mathf.Max(last.end, zoneEnd));
                        }
                        else
                        {
                            _precomputedCrossingZones.Add((zoneStart, zoneEnd));
                        }
                        ci = cj;
                    }
                    accumD += segLen;
                }
            }
            _crossingZonesDirty = false;
            Debug.Log($"[Crossing] 横断ゾーン再計算完了: {_precomputedCrossingZones.Count} ゾーン");
        }

        // 3) 等間隔の位置リストを生成（経路距離も記録する）
        var dotPositions  = new List<Vector3>();
        var dotDistances  = new List<float>();  // 各ドットの経路上累積距離
        float spacing = Mathf.Max(DotSpacing, 0.1f);
        float carry   = 0f;
        float accum   = 0f;

        for (int i = 0; i < pts.Count - 1; i++)
        {
            Vector3 a = pts[i];
            Vector3 b = pts[i + 1];
            float segLen = Vector3.Distance(a, b);
            if (segLen < 0.001f) continue;

            Vector3 dir = (b - a) / segLen;
            float pos = carry;

            while (pos <= segLen)
            {
                dotPositions.Add(a + dir * pos);
                dotDistances.Add(accum + pos);
                pos += spacing;
            }
            carry = pos - segLen;
            accum += segLen;
        }
        // 終点を必ず含める
        if (dotPositions.Count == 0 || Vector3.Distance(dotPositions[dotPositions.Count - 1], pts[pts.Count - 1]) > spacing * 0.5f)
        {
            dotPositions.Add(pts[pts.Count - 1]);
            dotDistances.Add(accum);
        }

        // 4) ParticleSystem にセット
        _routeParticleSystem.Clear();

        // ルートが確定したタイミングで初めて Renderer を有効化
        if (!_routeParticleRenderer.enabled)
            _routeParticleRenderer.enabled = true;

        var emitParams = new ParticleSystem.EmitParams();
        emitParams.startSize     = DotSize;
        emitParams.startLifetime = 999999f;
        emitParams.velocity      = Vector3.zero;

        for (int di = 0; di < dotPositions.Count; di++)
        {
            float dist = dotDistances[di];
            bool inCrossing = false;
            foreach (var zone in _precomputedCrossingZones) // キャッシュ済みゾーンを使用
            {
                if (dist >= zone.start && dist <= zone.end) { inCrossing = true; break; }
            }
            emitParams.startColor = inCrossing ? CrossingDotColor : DotColor;
            emitParams.position   = dotPositions[di];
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
        var pts = GetLiveRoutePoints();
        if (pts.Count < 2) return 0f;

        // ユーザーの経路上投影点とキャラクター位置の距離（どちらもY無視）
        var (projPoint, _) = GetProjectedProgressOnRoute(pts);
        projPoint.y = 0f;
        Vector3 charPos = _movingPrefab.transform.position; charPos.y = 0f;
        return Vector3.Distance(projPoint, charPos);
    }

    /// <summary>
    /// キャラクター前方の最寄り道路横断ポイントまでの経路上距離を返す。
    /// lane_center データがあればそれを優先し、なければ crosswalk_edge にフォールバック。
    /// 横断停止中またはグレース中は float.MaxValue を返す。
    /// </summary>
    private float GetDistanceToNearestRoadCrossing()
    {
        if (SidewalkSnapper == null || _currentRouteLatLngs == null || _currentRouteLatLngs.Count < 2
            || _routeAnchors == null || _routeAnchors.Count < 2)
        {
            return float.MaxValue;
        }

        // 横断停止中またはグレース中は検索しない
        if (_crossingStopActive || _crossingGraceActive)
            return float.MaxValue;

        // ★パフォーマンス改善: 0.25秒ごとにのみ再計算（毎フレーム実行しない）
        if (Time.time < _nextCrossingCheckTime)
            return _cachedCrossingDist;
        _nextCrossingCheckTime = Time.time + CrossingCheckInterval;

        // キャラクターの現在の経路上距離（メートル）を計算
        float totalDist = 0f;
        var livePts = GetLiveRoutePoints();
        var segDists = new List<float>(livePts.Count);
        for (int i = 0; i < livePts.Count - 1; i++)
        {
            float d = Vector3.Distance(livePts[i], livePts[i + 1]);
            segDists.Add(d);
            totalDist += d;
        }
        float charDist = totalDist * _currentRouteProgress;

        bool useLaneCenter = SidewalkSnapper.HasLaneCenterData;

        // 経路上の前方セグメントをチェック
        float accumDist = 0f;
        int checkCount = Mathf.Min(livePts.Count, _currentRouteLatLngs.Count);
        for (int i = 0; i < checkCount - 1; i++)
        {
            float segLen = (i < segDists.Count) ? segDists[i] : 0f;
            if (accumDist + segLen >= charDist - 1.0f)
            {
                double crossingDist;
                if (useLaneCenter)
                {
                    crossingDist = SidewalkSnapper.GetDistanceToRouteLaneCenterCrossing(
                        _currentRouteLatLngs[i].latitude, _currentRouteLatLngs[i].longitude,
                        _currentRouteLatLngs[i + 1].latitude, _currentRouteLatLngs[i + 1].longitude
                    );
                }
                else
                {
                    // フォールバック: crosswalk_edge
                    crossingDist = SidewalkSnapper.GetDistanceToRouteIntersectionCrossing(
                        _currentRouteLatLngs[i].latitude, _currentRouteLatLngs[i].longitude,
                        _currentRouteLatLngs[i + 1].latitude, _currentRouteLatLngs[i + 1].longitude
                    );
                }

                if (crossingDist != double.MaxValue)
                {
                    float totalDistToCrossing = accumDist + (float)crossingDist;
                    if (totalDistToCrossing >= charDist - 1.0f)
                    {
                        _cachedCrossingDist = Mathf.Max(0f, totalDistToCrossing - charDist);
                        return _cachedCrossingDist;
                    }
                }
            }
            accumDist += segLen;
        }

        _cachedCrossingDist = float.MaxValue;
        return float.MaxValue;
    }

    /// <summary>
    /// キャラクター前方の横断区間の出口進行度（最後の lane_center / crosswalk_edge 交差の progress）を計算する。
    /// グレース解除判定に使用する。
    /// </summary>
    private float CalcCrossingExitProgress(float totalLen, float charDist)
    {
        if (totalLen < 0.001f) return _currentRouteProgress + 0.05f;

        bool useLaneCenter = SidewalkSnapper != null && SidewalkSnapper.HasLaneCenterData;
        var livePts = GetLiveRoutePoints();
        int checkCount = Mathf.Min(livePts.Count, _currentRouteLatLngs != null ? _currentRouteLatLngs.Count : 0);

        float latestAbsDist = charDist; // 見つかった最も遠い交差距離
        float accumDist = 0f;

        for (int i = 0; i < checkCount - 1; i++)
        {
            float segLen = (i < livePts.Count - 1) ? Vector3.Distance(livePts[i], livePts[i + 1]) : 0f;

            // キャラ付近以降のセグメントを対象に探す
            if (accumDist + segLen >= charDist - 1.0f)
            {
                List<double> crossings;
                if (useLaneCenter)
                {
                    crossings = SidewalkSnapper.GetAllLaneCenterCrossingsOnSegment(
                        _currentRouteLatLngs[i].latitude, _currentRouteLatLngs[i].longitude,
                        _currentRouteLatLngs[i + 1].latitude, _currentRouteLatLngs[i + 1].longitude
                    );
                }
                else
                {
                    // フォールバック: crosswalk_edge で奥側を探す
                    double secondDist = SidewalkSnapper.GetDistanceToSecondIntersectionCrossing(
                        _currentRouteLatLngs[i].latitude, _currentRouteLatLngs[i].longitude,
                        _currentRouteLatLngs[i + 1].latitude, _currentRouteLatLngs[i + 1].longitude
                    );
                    crossings = secondDist != double.MaxValue ? new List<double> { secondDist } : new List<double>();
                }

                foreach (var c in crossings)
                {
                    float absDist = accumDist + (float)c;
                    // CrossingZoneMergeDistance 以内の連続した横断とみなして最大値を更新
                    if (absDist >= charDist - 1.0f && absDist <= latestAbsDist + CrossingZoneMergeDistance + 20.0f)
                    {
                        if (absDist > latestAbsDist) latestAbsDist = absDist;
                    }
                }

                // 現在のキャラ位置から CrossingZoneMergeDistance + 20m を超えたら打ち切る
                if (accumDist > charDist + CrossingZoneMergeDistance + 25.0f) break;
            }
            accumDist += segLen;
        }

        return Mathf.Clamp01(latestAbsDist / totalLen);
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
    
    private readonly Color _guideRouteColor = new Color(0.4f, 0.7f, 1f, 0.85f); // 道案内モード（シアン）
    private readonly Color _onTimeRouteColor = new Color(1.0f, 0.55f, 0.05f, 0.90f); // 時間厳守モード（オレンジ）
    private readonly Color _guideCrossingColor = new Color(1f, 0.5f, 0.1f, 0.9f); // 横断区間（オレンジ）
    private readonly Color _onTimeCrossingColor = new Color(1f, 0.88f, 0.20f, 0.95f); // 時間厳守時横断区間（ゴールドイエロー）

    /// <summary>
    /// モード変更時のハンドラー
    /// </summary>
    private void OnModeChanged(int modeIndex)
    {
        _currentMode = (NavigationMode)modeIndex;
        Debug.Log($"[Navigation] Mode changed to: {_currentMode}");

        bool isOrange = (_currentMode == NavigationMode.OnTime);
        SetRouteThemeColor(isOrange);

        // UI（FuturisticHUDStyler）へモード変更を通知
        var styler = FindObjectOfType<ARSpeedGuide.UI.FuturisticHUDStyler>();
        if (styler != null)
        {
            styler.OnModeChanged(modeIndex);
        }
        
        // OnTimeモードに切り替え時、予定到着時刻を設定
        if (_currentMode == NavigationMode.OnTime && _isMoving)
        {
            int remainingSeconds = ParseDurationToSeconds(_routeDuration) - _pausedTimeSeconds;
            _plannedArrivalTime = System.DateTime.Now.AddSeconds(remainingSeconds);
            Debug.Log($"[Navigation] Planned arrival time set to: {_plannedArrivalTime:HH:mm}");
        }
    }

    /// <summary>
    /// モードに応じて経路ライン（パーティクル）の色をシアン／オレンジに切り替える
    /// </summary>
    public void SetRouteThemeColor(bool isOrange)
    {
        DotColor = isOrange ? _onTimeRouteColor : _guideRouteColor;
        CrossingDotColor = isOrange ? _onTimeCrossingColor : _guideCrossingColor;

        if (_dotMaterial != null)
        {
            _dotMaterial.color = (_dotMaterial.shader != null && _dotMaterial.shader.name == "Unlit/Color")
                ? DotColor
                : Color.white;
        }

        if (_routeParticleSystem != null)
        {
            var main = _routeParticleSystem.main;
            main.startColor = DotColor;
            UpdateRouteParticles();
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
    /// <summary>
    /// 到着演出：ガイドUFOがランドマークUFOへ向かって飛び込み、吸い込まれて消える。
    /// ランドマークは毎フレーム位置が補正されるため、ターゲット座標は毎フレーム取得し直す。
    /// </summary>
    private IEnumerator PlayArrivalSequence()
    {
        _isPlayingArrivalSequence = true;
        _isMoving = false; // 通常移動を停止
        _characterVelocity = Vector3.zero;
        if (_ufoController != null) _ufoController.isWaiting = false;
        if (_movingAnimator != null && _movingAnimator.runtimeAnimatorController != null)
            _movingAnimator.SetBool("IsWalking", false);

        if (_movingPrefab != null)
        {
            Vector3 startPos = _movingPrefab.transform.position;
            Vector3 fallbackTarget = startPos + Vector3.up * LandmarkAltitude;
            float duration = Mathf.Max(0.1f, ArrivalSuctionDuration);
            float elapsed = 0f;

            SetStatusText("目的地に到着します…");

            while (elapsed < duration)
            {
                if (_movingPrefab == null) break; // リルート等で破棄された場合
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float eased = t * t; // Ease In：ゆっくり加速して最後は急激に吸い込まれる

                // ランドマークUFOの中心座標（UFO_Float 子オブジェクトがあればその位置、無ければ上空35m）
                Vector3 targetPos = fallbackTarget;
                if (_destinationObject != null)
                {
                    Transform ufoNode = _destinationObject.transform.Find("UFO_Float");
                    targetPos = ufoNode != null
                        ? ufoNode.position
                        : _destinationObject.transform.position + Vector3.up * (LandmarkAltitude * _destinationObject.transform.localScale.y);
                }

                _movingPrefab.transform.position = Vector3.Lerp(startPos, targetPos, eased);

                float scale = Mathf.Lerp(Mathf.Max(0.1f, CharacterScale), 0f, eased);
                _movingPrefab.transform.localScale = Vector3.one * scale;

                yield return null;
            }

            if (_movingPrefab != null)
            {
                Destroy(_movingPrefab);
                _movingPrefab = null;
            }
        }

        _ufoController = null;
        CloseFitLog(); // フィッティングログ終了
        StartMovementButton.interactable = true;
        SetStatusText("目的地に到着しました！");
        _isPlayingArrivalSequence = false;
        _arrivalCoroutine = null;
    }

    private void OnStartMovementClick()
    {
        if (_isPlayingArrivalSequence) return; // 到着演出中は再開不可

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
        _isPaused = false; // 一時停止フラグをリセット
        _crossingLagPaused = false; // 横断中の一時停止フラグをリセット
        _pausedTimeSeconds = 0; // 累積停止時間をリセット

        // ★移動開始ボタンを押した瞬間（0m地点）に初回リベースを実行し、
        // ルート生成から移動開始までの間に生じた初期ズレ（ground_offset_y）を0秒目から即座に解消する
        if (Camera.main != null && _smoothedAnchorPositions != null && _smoothedAnchorPositions.Count > 0)
        {
            Vector3 camP = Camera.main.transform.position;
            float estGroundY = camP.y - EyeHeightMeters;
            var (_, startUserProg) = GetProjectedProgressOnRoute(_smoothedAnchorPositions);
            var (pAlt, pRelY) = GetRoutePlateauHeight(startUserProg);
            float baseGroundY = (UsePlateauRelativeHeight && pAlt != 0f)
                ? GetLockedBaseWorldY(0, _smoothedAnchorPositions[0].y) + pRelY
                : GetRawRouteAnchorY(startUserProg);

            _rebaseCumulativeOffsetY = estGroundY - baseGroundY;
            _smoothedRebaseOffsetY   = _rebaseCumulativeOffsetY;
            _rebaseOffsetVelocity    = 0f;
            _camGroundOffsetY        = 0f;
            _camGroundOffsetVelocity = 0f;
            _lastRebaseCamXZ         = new Vector2(camP.x, camP.z);
            _hasRebaseOrigin         = true;
            _distSinceLastRebase     = 0f;
            _rebaseCount             = 0;
            Debug.Log($"[HeightRebase] 移動開始時の初回基準合わせ完了: 初期補正量 {_rebaseCumulativeOffsetY:+0.00;-0.00;0.00}m (ground_offset_y=0.00mからスタート)");
        }

        // フィッティング品質監視の初期化
        _bestHorizontalAccuracy = float.MaxValue;
        _navStartTime           = Time.time;
        _nextFitLogTime         = Time.time;
        OpenFitLog();
        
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

        // 移動用プレハブを配置
        // アンカー解決中にユーザーが移動しても正しい位置から始められるよう、
        // 現在のカメラ位置をルート上に投影して最寄り点を開始位置とする
        if (_routeAnchors.Count > 0 && AnchorPrefab != null)
        {
            if (_movingPrefab != null) Destroy(_movingPrefab);

            // ルート上の現在地最寄り点を求める
            var liveRouteAtStart = GetLiveRoutePoints();
            Vector3 startPosition;
            if (liveRouteAtStart.Count >= 2)
            {
                var (projectedPoint, projectedProgress) = GetProjectedProgressOnRoute(liveRouteAtStart);
                // 投影点がルートの先端に近すぎる場合は先頭から開始
                _currentRouteProgress = Mathf.Clamp(projectedProgress, 0f, 0.95f);
                startPosition = projectedPoint;
                Debug.Log($"[Movement] Start position snapped to route: progress={_currentRouteProgress:F3}, pos={startPosition}");
            }
            else
            {
                _currentRouteProgress = 0f;
                startPosition = _smoothedAnchorPositions.Count > 0 ? _smoothedAnchorPositions[0] : _routeAnchors[0].transform.position;
                Debug.Log($"[Movement] Start position fallback to anchor[0]: {startPosition}");
            }
            _movingPrefab = Instantiate(AnchorPrefab, startPosition, Quaternion.identity);
            _movingPrefab.name = "MovingPrefab";
            _movingPrefab.transform.localScale = Vector3.one * Mathf.Max(0.1f, CharacterScale);
            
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

            // UFO演出コントローラ取得（信号待ち演出用）
            _ufoController = _movingPrefab.GetComponentInChildren<UFOFloatController>();
            if (_ufoController != null) _ufoController.isWaiting = false;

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
                Debug.Log("[Movement] Animator not used on moving prefab (using script animation such as UFOFloatController)");
            }
            
            // 元の現在地キャラクターを非表示（分身を防ぐ）
            if (_currentLocationCharacter != null)
            {
                _currentLocationCharacter.SetActive(false);
                Debug.Log("[Movement] Initial character hidden to prevent duplication");
            }
            
            Debug.Log($"[Movement] Moving prefab created at start position: {startPosition}");
        }
        
        _characterVelocity = Vector3.zero; // 移動開始時に速度バッファリセット
        StartMovementButton.interactable = false;
        SetStatusText($"移動開始！速度: {_moveSpeed:F1}m/s");
        
        Debug.Log($"[Movement] Started movement with speed {_moveSpeed:F1}m/s, Route has {_routeAnchors.Count} anchors");
    }

    /// <summary>
    /// ログ手動保存ボタンクリック：現在のログを保存して閉じ、保存完了を表示する
    /// </summary>
    private void OnSaveLogButtonClick()
    {
        if (_fitLogWriter != null)
        {
            CloseFitLog();
            _logJustSaved = true;
            Debug.Log("[Fitting] ログを保存・クローズしました");
            SetStatusText("ログを保存・終了しました");
        }
        else
        {
            SetStatusText("記録中のログはありません");
        }
        RefreshStatusTextWithAccuracy();
    }

    /// <summary>
    /// キャラクターがユーザーよりルート上で何メートル前にいるかを返す。
    /// プラス: キャラが前（ユーザーが遅れている）、マイナス: ユーザーが前。
    /// </summary>
    private float GetCharacterLeadMeters()
    {
        var pts = GetLiveRoutePoints();
        if (pts.Count < 2) return 0f;

        var (_, userProg) = GetProjectedProgressOnRoute(pts);
        float totalLen = 0f;
        for (int i = 0; i < pts.Count - 1; i++)
            totalLen += Vector3.Distance(pts[i], pts[i + 1]);

        return (_currentRouteProgress - userProg) * totalLen;
    }

    /// <summary>
    /// 横断中の一時停止を終了する。停止していた時間は到着予定時刻の計算用に累積する。
    /// </summary>
    private void EndCrossingLagPause()
    {
        if (!_crossingLagPaused) return;
        _pausedTimeSeconds += Mathf.RoundToInt(Time.time - _crossingLagPauseStart);
        _crossingLagPaused = false;
        _characterVelocity = Vector3.zero;
    }

    /// <summary>
    /// 移動システムの毎フレーム更新
    /// </summary>
    private void UpdateMovement()
    {
        if (_routeAnchors == null || _routeAnchors.Count < 2) return;
        
        // ユーザーとキャラクターの距離を監視
        float distanceFromUser = GetDistanceFromUser();

        // ========================================
        // 【新方式】道路横断停止ロジック
        // ========================================

        // [A] 横断手前停止中（_crossingStopActive）
        if (_crossingStopActive)
        {
            // ユーザーの進行度を取得
            var livePtsStop = GetLiveRoutePoints();
            var (_, userProgStop) = GetProjectedProgressOnRoute(livePtsStop);

            // ★修正: GPS誤差許容 (約3m分のtolerance) + 距離フォールバック
            float totalLenStop = 0f;
            for (int i = 0; i < livePtsStop.Count - 1; i++)
                totalLenStop += Vector3.Distance(livePtsStop[i], livePtsStop[i + 1]);
            float progressTolerance = totalLenStop > 0.1f ? 3.0f / totalLenStop : 0.02f;

            // 条件1: プログレスベース（GPS許容誤差込み）
            bool progressReached = userProgStop >= _crossingStopProgress - progressTolerance;
            // 条件2: 物理的に十分近い（GPS精度が低い場合のフォールバック）
            const float CrossingResumeProximity = 3.0f;
            bool physicallyClose  = distanceFromUser <= CrossingResumeProximity;

            if (progressReached || physicallyClose)
            {
                // ユーザーがキャラと同じ進行度に到達 → 横断開始（グレース開始）
                _crossingStopActive  = false;
                if (_ufoController != null) _ufoController.isWaiting = false; // 信号待ち演出終了
                _crossingGraceActive = true;
                _characterVelocity   = Vector3.zero;
                if (_movingAnimator != null && _movingAnimator.runtimeAnimatorController != null)
                    _movingAnimator.SetBool("IsWalking", true);
                Debug.Log($"[Crossing] グレース開始。userProg={userProgStop:F3} stopProg={_crossingStopProgress:F3}(tol={progressTolerance:F3}) dist={distanceFromUser:F1}m");
            }
            else
            {
                // まだユーザーが到達していない → 停止継続
                if (Time.frameCount % 20 == 0)
                    SetStatusText($"🚦 車道横断待機中\n全体進行度: {_currentRouteProgress * 100f:F0}%（ユーザー: {userProgStop * 100f:F0}%）\nユーザー進行度: {userProgStop:F3} / 停止位置: {_crossingStopProgress:F3}(許容: ±{progressTolerance:F3})  距離: {distanceFromUser:F1}m");
                return;
            }
        }

        // [B] グレース中（横断中） → 出口進行度を超えたら解除
        if (_crossingGraceActive)
        {
            if (_currentRouteProgress >= _crossingExitProgress)
            {
                _crossingGraceActive = false;
                EndCrossingLagPause();
                Debug.Log($"[Crossing] グレース解除。キャラ進行度 {_currentRouteProgress:F3} が出口 {_crossingExitProgress:F3} を超えました。");
            }
        }

        // [B2] 横断中にユーザーがキャラクターより一定距離以上後ろなら一時停止（ヒステリシス付き）
        // ユーザーがまだ停止線（_crossingStopProgress）を越えていない間はフライング発進防止の狭い閾値（2.5m / 1.5m）を適用し、
        // 停止線を越えて実際に横断し始めた後はゆったりした閾値（5.0m / 3.0m）を適用する
        if (_crossingGraceActive)
        {
            var livePtsGrace = GetLiveRoutePoints();
            var (_, userProgGrace) = GetProjectedProgressOnRoute(livePtsGrace);
            bool userHasStartedCrossing = userProgGrace > _crossingStopProgress;

            float pauseThreshold  = userHasStartedCrossing ? CrossingLagPauseDistance  : CrossingEarlyStopDistance;
            float resumeThreshold = userHasStartedCrossing ? CrossingLagResumeDistance : CrossingEarlyResumeDistance;

            float lagMeters = GetCharacterLeadMeters(); // プラス: キャラがユーザーより前
            if (!_crossingLagPaused && lagMeters >= pauseThreshold)
            {
                _crossingLagPaused     = true;
                _crossingLagPauseStart = Time.time;
                _characterVelocity     = Vector3.zero;
                if (_movingAnimator != null && _movingAnimator.runtimeAnimatorController != null)
                    _movingAnimator.SetBool("IsWalking", false);
                string modeLabel = userHasStartedCrossing ? "横断中遅れ" : "フライング発進防止(早期停止)";
                Debug.Log($"[Crossing] {modeLabel}のため一時停止 (遅れ {lagMeters:F1}m >= {pauseThreshold:F1}m)");
            }
            else if (_crossingLagPaused && lagMeters <= resumeThreshold)
            {
                EndCrossingLagPause();
                if (_movingAnimator != null && _movingAnimator.runtimeAnimatorController != null)
                    _movingAnimator.SetBool("IsWalking", true);
                Debug.Log($"[Crossing] ユーザーが追いついたため横断を再開 (遅れ {lagMeters:F1}m <= {resumeThreshold:F1}m)");
            }

            if (_crossingLagPaused)
            {
                if (Time.frameCount % 20 == 0)
                    SetStatusText($"✅ 横断中（一時停止）\n全体進行度: {_currentRouteProgress * 100f:F0}%\nユーザーの到着をお待ちください（遅れ: {lagMeters:F1}m / 再開: {resumeThreshold:F1}m）");
                return;
            }
        }

        // グレース中のステータス表示（全体進行度つき）
        if (_crossingGraceActive && Time.frameCount % 20 == 0)
            SetStatusText($"✅ 横断中（グレース期間）\n全体進行度: {_currentRouteProgress * 100f:F0}%");

        // [C] 通常距離チェック（MaxDistanceFromUser / ResumeDistanceFromUser）
        if (_isPaused)
        {
            if (distanceFromUser <= ResumeDistanceFromUser)
            {
                // 一時停止時間を累積
                float pauseDuration = Time.time - _pauseStartTime;
                _pausedTimeSeconds += Mathf.RoundToInt(pauseDuration);

                _isPaused = false;
                _characterVelocity = Vector3.zero;
                if (_movingAnimator != null && _movingAnimator.runtimeAnimatorController != null)
                    _movingAnimator.SetBool("IsWalking", true);
                Debug.Log($"[Navigation] Character resumed - User distance: {distanceFromUser:F1}m (threshold: {ResumeDistanceFromUser:F1}m)");

                // OnTimeモードの場合、到着時刻を維持するために速度を再計算
                if (_currentMode == NavigationMode.OnTime)
                    RecalculateSpeedForOnTimeMode();

                UpdateAnimationSpeed();
            }
            else
            {
                // まだ遠いので一時停止継続
                if (Time.frameCount % 30 == 0)
                {
                    if (_crossingGraceActive)
                        SetStatusText($"✅ 横断中（グレース）\n全体進行度: {_currentRouteProgress * 100f:F0}%\n一時停止中（距離: {distanceFromUser:F1}m）");
                    else
                        SetStatusText($"一時停止中（距離: {distanceFromUser:F1}m）\nキャラクターに近づくと移動を再開します");
                }
                return;
            }
        }
        // 通常動作中：離れすぎたら一時停止（グレース中は停止しない）
        else if (distanceFromUser > MaxDistanceFromUser && !_crossingGraceActive)
        {
            _isPaused = true;
            _characterVelocity = Vector3.zero;
            _pauseStartTime = Time.time;
            if (_movingAnimator != null && _movingAnimator.runtimeAnimatorController != null)
                _movingAnimator.SetBool("IsWalking", false);
            SetStatusText($"一時停止中（距離: {distanceFromUser:F1}m）\nキャラクターに近づくと移動を再開します");
            Debug.Log($"[Navigation] Character paused - User too far: {distanceFromUser:F1}m (threshold: {MaxDistanceFromUser:F1}m)");
            return;
        }

        // [D] 横断手前停止チェック（グレース中でなく、通常動作中のときのみ）
        if (!_crossingGraceActive && !_crossingStopActive)
        {
            float distToCrossing = GetDistanceToNearestRoadCrossing();
            if (distToCrossing <= LaneCrossingStopDistance)
            {
                // 横断ポイントで停止
                _crossingStopActive = true;
                if (_ufoController != null) _ufoController.isWaiting = true; // 信号待ち演出（ホバリング＋Ease In-Out回転）
                _crossingStopProgress = _currentRouteProgress;
                _characterVelocity = Vector3.zero;
                if (_movingAnimator != null && _movingAnimator.runtimeAnimatorController != null)
                    _movingAnimator.SetBool("IsWalking", false);

                // 出口進行度（最後の lane_center 交差）を計算
                var livePtsCross = GetLiveRoutePoints();
                float totalLenCross = 0f;
                for (int ci = 0; ci < livePtsCross.Count - 1; ci++)
                    totalLenCross += Vector3.Distance(livePtsCross[ci], livePtsCross[ci + 1]);
                float charDistCross = totalLenCross * _currentRouteProgress;
                _crossingExitProgress = CalcCrossingExitProgress(totalLenCross, charDistCross);

                // ★修正: 出口進行度が計算できなかった場合の最小保証を追加
                float minExitMeters = 10.0f;
                float minExitProgress = _crossingStopProgress + (totalLenCross > 0.1f ? minExitMeters / totalLenCross : 0.05f);
                if (_crossingExitProgress <= _crossingStopProgress)
                {
                    _crossingExitProgress = Mathf.Min(minExitProgress, 1.0f);
                    Debug.LogWarning($"[Crossing] 出口進行度が計算できませんでした。最小値を適用: {_crossingExitProgress:F3}");
                }

                SetStatusText($"🚦 車道横断手前で待機中\n全体進行度: {_currentRouteProgress * 100f:F0}%\nユーザーの到着をお待ちください");
                Debug.Log($"[Crossing] 横断手前停止。停止進行度: {_crossingStopProgress:F3}、出口進行度: {_crossingExitProgress:F3} (ルート全長: {totalLenCross:F1}m)");
                return;
            }
        }

        // 追い越し検知：ユーザーの経路上近接点 vs キャラクターの progress を比較
        var currentRoutePtsForProjection = GetLiveRoutePoints();

        var (_, userProgress) = GetProjectedProgressOnRoute(currentRoutePtsForProjection);
        float charProgress   = _currentRouteProgress;

        // 経路上距離差（プラスならユーザーが前）
        float totalDist3D = 0f;
        for (int i = 0; i < currentRoutePtsForProjection.Count - 1; i++)
            totalDist3D += Vector3.Distance(currentRoutePtsForProjection[i], currentRoutePtsForProjection[i + 1]);
        float progressDiffMeters = (userProgress - charProgress) * totalDist3D;

        float leadMeters = -progressDiffMeters; // キャラクターがユーザーより前にいる距離(m)

        if (progressDiffMeters > OvertakeDistanceThreshold)
        {
            _isLeadBoosting = false; // 追い越し優先のため距離キープ解除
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

            // --- 前方距離キープ（ユーザー接近時の加速機能） ---
            // ★横断中（_crossingGraceActive）は2倍速ブーストを無効化し、キャラクターが急加速して車道へ飛び出すのを防ぐ
            if (_crossingGraceActive)
            {
                _isLeadBoosting = false;
            }
            else if (!_isLeadBoosting && leadMeters < MinLeadDistance)
            {
                _isLeadBoosting = true;
                Debug.Log($"[LeadKeep] ユーザー接近検知 (間隔 {leadMeters:F1}m < {MinLeadDistance:F1}m) → {LeadBoostMultiplier}倍速加速開始");
            }
            else if (_isLeadBoosting && leadMeters >= TargetLeadDistance)
            {
                _isLeadBoosting = false;
                Debug.Log($"[LeadKeep] 目標間隔到達 (間隔 {leadMeters:F1}m >= {TargetLeadDistance:F1}m) → 通常速度へ復帰");
            }

            if (_isLeadBoosting)
            {
                _moveSpeed = _baseSpeed * LeadBoostMultiplier;
                UpdateRouteInfo();
                UpdateAnimationSpeed();
                if (Time.frameCount % 60 == 0)
                    Debug.Log($"[LeadKeep] 加速キープ中: 速度={_moveSpeed:F1}m/s 間隔={leadMeters:F1}m (目標 {TargetLeadDistance:F1}m)");
            }
            else
            {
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
        }


        // LineRendererと同じアンカー座標を使用してルート計算
        List<Vector3> currentRoutePoints = GetLiveRoutePoints();
        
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
            _characterVelocity = Vector3.zero;
            
            // 到着演出（ガイドUFOがランドマークUFOに吸い込まれる）を開始。
            // PlayArrivalSequence 内で _isMoving=false / ログ終了 / ボタン復帰 / ステータス更新を行う
            Debug.Log("[Movement] Destination reached");
            if (!_isPlayingArrivalSequence)
            {
                _arrivalCoroutine = StartCoroutine(PlayArrivalSequence());
            }
            return;
        }
        
        // 現在の位置を計算（B案: SmoothDamp で滑らかに移動）
        Vector3 previousPosition = _movingPrefab.transform.position;
        Vector3 targetPosition = GetPositionOnRoute(_currentRouteProgress, currentRoutePoints);
        Vector3 currentPosition = Vector3.SmoothDamp(previousPosition, targetPosition, ref _characterVelocity, Mathf.Max(0.01f, CharSmoothTime));
        _movingPrefab.transform.position = currentPosition;
        
        // 進行方向を向くように回転（目標方向を向かせる）
        Vector3 direction = targetPosition - currentPosition;
        if (direction.sqrMagnitude > 0.0001f) // 移動距離・オフセットが十分にある場合のみ回転
        {
            Quaternion targetRotation = Quaternion.LookRotation(direction);
            _movingPrefab.transform.rotation = Quaternion.Slerp(_movingPrefab.transform.rotation, targetRotation, Time.deltaTime * 10f);
        }
        
        // 進行度情報をUI更新（10フレームごと）
        if (Time.frameCount % 10 == 0)
        {
            float progressPercent = _currentRouteProgress * 100f;
            if (_crossingStopActive)
            {
                SetStatusText($"🚦 車道横断待機中\n全体進行度: {progressPercent:F0}%");
            }
            else if (_crossingGraceActive)
            {
                SetStatusText($"✅ 横断中（グレース期間）\n全体進行度: {progressPercent:F0}%");
            }
            else
            {
                SetStatusText($"移動中... {progressPercent:F0}%");
            }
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

#endif
