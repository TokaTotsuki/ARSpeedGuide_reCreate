using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using ARSpeedGuide.UI;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// XREAL One Pro + XREAL Eye (6DoF) + Beam Pro (5G GPS/コンパス) 向けの
/// 屋外ARペースメーカー・ナビゲーション統合マネージャ。
/// ARCore Geospatial API に依存せず、XREALGeoTracker を用いて
/// 経路探索・PLATEAU歩道スナップ・ガイドUFO（光の尾・信号待ち・到着吸い込み）・
/// ランドマークUFO・近未来系テーマ連動（シアン/オレンジ）を実現する。
/// </summary>
public class XREALNavigationManager : MonoBehaviour
{
    public enum NavigationMode
    {
        Guide  = 0, // 道案内モード（速度指定・シアン）
        OnTime = 1  // 時間厳守モード（到着時刻指定・オレンジ）
    }

    [Header("Core References")]
    public XREALGeoTracker GeoTracker;
    public SidewalkSnapper_fromJSON SidewalkSnapper;

    [Header("Prefabs & Scale")]
    public GameObject GuideUFOPrefab;
    public GameObject LandmarkUFOPrefab;
    public float CharacterScale = 0.5f;
    public float DestinationScale = 1.0f;
    public float LandmarkAltitude = 35.0f;
    public float ArrivalSuctionDuration = 2.5f;

    [Header("Route Dots")]
    public float DotSpacingMeters = 1.5f;
    public float DotSize = 0.25f;
    public float DotGroundOffset = 0.15f;

    [Header("Pacemaker & Crossing")]
    public float MaxDistanceFromUser = 10.0f;
    public float ResumeDistanceFromUser = 6.0f;
    public float CharSmoothTime = 0.12f;
    public float LaneCrossingStopDistance = 1.5f;
    public float CrossingResumeProximity = 3.0f;

    [Header("UI References (World Space HUD)")]
    public TMP_InputField DestinationInputField;
    public Button NavigateButton;
    public Button StartMovementButton;
    public Button RecalibrateButton;
    public Button Preset1Button;
    public Button Preset2Button;
    public Button Preset3Button;
    public string Preset1Destination = "市ヶ谷駅";
    public string Preset2Destination = "飯田橋駅";
    public string Preset3Destination = "天台駅";
    public double Preset3Lat = 35.6316121;
    public double Preset3Lng = 140.1128909;
    public TMP_Dropdown ModeDropdown;
    public TMP_Dropdown SpeedDropdown;
    public TMP_Dropdown ArrivalHourDropdown;
    public TMP_Dropdown ArrivalMinuteDropdown;
    public TMP_Text RouteInfoText;
    public TMP_Text StatusText;
    public RollPickerUI ModePicker;
    public RollPickerUI SpeedPicker;
    public RollPickerUI HourPicker;
    public RollPickerUI MinutePicker;

    // カラーテーマ
    private readonly Color _guideRouteColor     = new Color(0.4f, 0.7f, 1.0f, 0.85f);
    private readonly Color _onTimeRouteColor    = new Color(1.0f, 0.55f, 0.05f, 0.90f);
    private readonly Color _guideCrossingColor  = new Color(1.0f, 0.5f, 0.1f, 0.90f);
    private readonly Color _onTimeCrossingColor = new Color(1.0f, 0.88f, 0.20f, 0.95f);

    // 状態変数
    private NavigationMode _currentMode = NavigationMode.Guide;
    private float _moveSpeed = 1.2f;
    private float _baseSpeed = 1.2f;
    private int _routeDistanceMeters = 0;
    private string _routeDurationText = "";
    private DateTime _plannedArrivalTime;

    private List<LatLng> _routeLatLngs = new List<LatLng>();
    private List<Vector3> _routeWorldPoints = new List<Vector3>();
    private List<(float start, float end)> _crossingZones = new List<(float, float)>();

    private ParticleSystem _routeParticles;
    private ParticleSystemRenderer _routeParticleRenderer;
    private Material _dotMaterial;
    private Color _dotColor;
    private Color _crossingDotColor;

    private GameObject _guideUFO;
    private UFOFloatController _ufoController;
    private GameObject _landmarkUFO;

    private bool _isMoving = false;
    private bool _isPaused = false;
    private bool _crossingStopActive = false;
    private bool _crossingGraceActive = false;
    private float _crossingExitProgress = 0f;
    private bool _isPlayingArrivalSequence = false;
    private float _currentRouteProgress = 0f;
    private Vector3 _characterVelocity = Vector3.zero;
    private float _nextDotRefreshTime = 0f;

    void Start()
    {
        if (GeoTracker == null) GeoTracker = FindObjectOfType<XREALGeoTracker>();
        if (SidewalkSnapper == null) SidewalkSnapper = FindObjectOfType<SidewalkSnapper_fromJSON>();

        _dotColor = _guideRouteColor;
        _crossingDotColor = _guideCrossingColor;

        InitRouteParticleSystem();
        InitUI();
        ApplyThemeColor(false);

        if (StartMovementButton != null) StartMovementButton.interactable = false;
        SetStatusText("GPS測位待機中… 屋外で数秒お待ちください");
    }

    void Update()
    {
        // GPS ステータス表示（ルート未取得時）
        if (_routeLatLngs.Count == 0 && GeoTracker != null)
        {
            if (!GeoTracker.HasLocationPermission)
            {
                SetStatusText("位置情報の権限が未許可です\nBeam Pro の画面（または設定）で位置情報を許可してください");
            }
            else if (GeoTracker.IsOriginCalibrated)
            {
                SetStatusText($"測位完了 (精度 {GeoTracker.CurrentAccuracyMeters:F1}m / 方位 {GeoTracker.CurrentHeadingDeg:F0}°)\n目的地を選んで案内開始を押してください");
            }
            else if (GeoTracker.HasGpsFix)
            {
                SetStatusText($"GPS取得中 (精度 {GeoTracker.CurrentAccuracyMeters:F1}m)…");
            }
        }

        // ルート座標を最新の原点（ドリフト補正・再キャリブレーション）に合わせて更新
        if (_routeLatLngs.Count >= 2 && GeoTracker != null && GeoTracker.IsOriginCalibrated)
        {
            RebuildWorldRoutePoints();

            if (Time.time >= _nextDotRefreshTime)
            {
                _nextDotRefreshTime = Time.time + 0.25f;
                UpdateRouteParticles();
            }

            UpdateLandmarkVisibility();
        }

        if (_isMoving && _guideUFO != null && _routeWorldPoints.Count >= 2)
        {
            UpdateMovement();
            UpdateRouteInfoHUD();
        }
    }

    // ─────────────────────────────────────────────
    // UI 初期化 & ハンドラ
    // ─────────────────────────────────────────────

    private void InitUI()
    {
        if (ModeDropdown != null)
        {
            ModeDropdown.ClearOptions();
            ModeDropdown.AddOptions(new List<string> { "道案内モード", "時間厳守モード" });
            ModeDropdown.value = 0;
            ModeDropdown.onValueChanged.RemoveAllListeners();
            ModeDropdown.onValueChanged.AddListener(OnModeChanged);
            if (ModePicker != null) ModePicker.InitializeFromDropdown(ModeDropdown);
        }

        if (SpeedDropdown != null)
        {
            SpeedDropdown.ClearOptions();
            var opts = new List<string>();
            for (float s = 0.4f; s <= 2.41f; s += 0.2f) opts.Add($"{s:F1} m/s");
            SpeedDropdown.AddOptions(opts);
            SpeedDropdown.value = 4; // 1.2 m/s
            SpeedDropdown.onValueChanged.RemoveAllListeners();
            SpeedDropdown.onValueChanged.AddListener(OnSpeedChanged);
            if (SpeedPicker != null) SpeedPicker.InitializeFromDropdown(SpeedDropdown);
        }

        if (ArrivalHourDropdown != null && ArrivalMinuteDropdown != null)
        {
            ArrivalHourDropdown.ClearOptions();
            var hours = new List<string>();
            for (int h = 0; h < 24; h++) hours.Add($"{h:D2}");
            ArrivalHourDropdown.AddOptions(hours);

            ArrivalMinuteDropdown.ClearOptions();
            var mins = new List<string>();
            for (int m = 0; m < 60; m += 2) mins.Add($"{m:D2}");
            ArrivalMinuteDropdown.AddOptions(mins);

            DateTime defTime = DateTime.Now.AddMinutes(10);
            ArrivalHourDropdown.value = defTime.Hour;
            ArrivalMinuteDropdown.value = Mathf.Clamp(defTime.Minute / 2, 0, 29);

            ArrivalHourDropdown.onValueChanged.RemoveAllListeners();
            ArrivalHourDropdown.onValueChanged.AddListener(_ => OnArrivalTimeChanged());
            ArrivalMinuteDropdown.onValueChanged.RemoveAllListeners();
            ArrivalMinuteDropdown.onValueChanged.AddListener(_ => OnArrivalTimeChanged());

            if (HourPicker != null) HourPicker.InitializeFromDropdown(ArrivalHourDropdown);
            if (MinutePicker != null) MinutePicker.InitializeFromDropdown(ArrivalMinuteDropdown);
        }

        if (NavigateButton != null)
        {
            NavigateButton.onClick.RemoveAllListeners();
            NavigateButton.onClick.AddListener(() => _ = SearchAndDrawRouteAsync(DestinationInputField != null ? DestinationInputField.text : Preset1Destination));
        }
        if (StartMovementButton != null)
        {
            StartMovementButton.onClick.RemoveAllListeners();
            StartMovementButton.onClick.AddListener(OnStartMovementClick);
        }
        if (RecalibrateButton != null)
        {
            RecalibrateButton.onClick.RemoveAllListeners();
            RecalibrateButton.onClick.AddListener(OnRecalibrateClick);
        }
        if (Preset1Button != null)
        {
            Preset1Button.onClick.RemoveAllListeners();
            Preset1Button.onClick.AddListener(() =>
            {
                if (DestinationInputField != null) DestinationInputField.text = Preset1Destination;
                _ = SearchAndDrawRouteAsync(Preset1Destination);
            });
        }
        if (Preset2Button != null)
        {
            Preset2Button.onClick.RemoveAllListeners();
            Preset2Button.onClick.AddListener(() =>
            {
                if (DestinationInputField != null) DestinationInputField.text = Preset2Destination;
                _ = SearchAndDrawRouteAsync(Preset2Destination);
            });
        }
        if (Preset3Button != null)
        {
            Preset3Button.onClick.RemoveAllListeners();
            Preset3Button.onClick.AddListener(() =>
            {
                if (DestinationInputField != null) DestinationInputField.text = Preset3Destination;
                _ = SearchAndDrawRouteToLatLngAsync(Preset3Destination, Preset3Lat, Preset3Lng);
            });
        }
    }

    private void OnModeChanged(int index)
    {
        _currentMode = (NavigationMode)index;
        bool isOrange = (_currentMode == NavigationMode.OnTime);
        ApplyThemeColor(isOrange);

        if (_currentMode == NavigationMode.OnTime)
        {
            OnArrivalTimeChanged();
        }
    }

    private void ApplyThemeColor(bool isOrange)
    {
        _dotColor = isOrange ? _onTimeRouteColor : _guideRouteColor;
        _crossingDotColor = isOrange ? _onTimeCrossingColor : _guideCrossingColor;

        if (_dotMaterial != null)
        {
            _dotMaterial.color = (_dotMaterial.shader != null && _dotMaterial.shader.name == "Unlit/Color")
                ? _dotColor
                : Color.white;
        }
        if (_routeParticles != null)
        {
            var main = _routeParticles.main;
            main.startColor = _dotColor;
            UpdateRouteParticles();
        }

        if (ModePicker != null)   ModePicker.SetHighlightState(true, isOrange);
        if (SpeedPicker != null)  SpeedPicker.SetHighlightState(!isOrange, false);
        if (HourPicker != null)   HourPicker.SetHighlightState(isOrange, isOrange);
        if (MinutePicker != null) MinutePicker.SetHighlightState(isOrange, isOrange);

        var btns = new[] { NavigateButton, StartMovementButton, RecalibrateButton, Preset1Button, Preset2Button, Preset3Button };
        foreach (var b in btns)
        {
            if (b == null) continue;
            var fx = b.GetComponent<FuturisticButtonFX>();
            if (fx != null) fx.SetThemeColor(isOrange);
        }
    }

    private void OnSpeedChanged(int index)
    {
        _moveSpeed = 0.4f + index * 0.2f;
        _baseSpeed = _moveSpeed;
        UpdateRouteInfoHUD();
    }

    private void OnArrivalTimeChanged()
    {
        if (ArrivalHourDropdown == null || ArrivalMinuteDropdown == null) return;
        int h = ArrivalHourDropdown.value;
        int m = ArrivalMinuteDropdown.value * 2;
        DateTime now = DateTime.Now;
        DateTime target = new DateTime(now.Year, now.Month, now.Day, h, m, 0);
        if (target <= now) target = target.AddDays(1);
        _plannedArrivalTime = target;

        float remSec = (float)(_plannedArrivalTime - now).TotalSeconds;
        if (remSec > 10f && _routeDistanceMeters > 0)
        {
            float reqSpeed = Mathf.Clamp(_routeDistanceMeters / remSec, 0.4f, 2.4f);
            _moveSpeed = reqSpeed;
            _baseSpeed = reqSpeed;
        }
        UpdateRouteInfoHUD();
    }

    public void OnRecalibrateClick()
    {
        if (GeoTracker == null) return;
        if (!GeoTracker.HasGpsFix)
        {
            SetStatusText("GPS測位がまだ取得できていません");
            return;
        }
        GeoTracker.CalibrateOriginNow();
        RebuildWorldRoutePoints();
        UpdateRouteParticles();
        UpdateLandmarkVisibility();
        SetStatusText($"方位・位置を再補正しました (方位 {GeoTracker.CurrentHeadingDeg:F0}°)");
    }

    // ─────────────────────────────────────────────
    // 経路検索 & 歩道スナップ
    // ─────────────────────────────────────────────

    public async Task SearchAndDrawRouteAsync(string destinationQuery)
    {
        if (string.IsNullOrWhiteSpace(destinationQuery))
        {
            SetStatusText("目的地を入力してください");
            return;
        }
        if (GeoTracker == null || !GeoTracker.HasGpsFix)
        {
            SetStatusText("GPS測位が完了してから案内を開始してください");
            return;
        }
        if (!GeoTracker.IsOriginCalibrated)
        {
            GeoTracker.CalibrateOriginNow();
        }

        SetStatusText($"「{destinationQuery}」を検索中…");

        try
        {
            // 1. Places API (New) で目的地を検索
            string placesUrl = "https://places.googleapis.com/v1/places:searchText";
            var placeReq = new
            {
                textQuery = destinationQuery,
                locationBias = new
                {
                    circle = new
                    {
                        center = new { latitude = GeoTracker.CurrentLatitude, longitude = GeoTracker.CurrentLongitude },
                        radius = 3000.0
                    }
                },
                languageCode = "ja"
            };
            string placesJson = await GoogleApiHelper.SendPostRequest(
                placesUrl,
                JsonConvert.SerializeObject(placeReq),
                "places.id,places.displayName,places.location");

            if (string.IsNullOrEmpty(placesJson))
            {
                SetStatusText("目的地検索に失敗しました（APIキー・通信を確認）");
                return;
            }

            var placeRes = JsonConvert.DeserializeObject<NewPlaceSearchResponse>(placesJson);
            if (placeRes == null || placeRes.places == null || placeRes.places.Count == 0)
            {
                SetStatusText($"「{destinationQuery}」が見つかりませんでした");
                return;
            }

            var place = placeRes.places[0];
            await SearchAndDrawRouteToLatLngAsync(place.displayName.text, place.location.latitude, place.location.longitude);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[XREALNav] Route error: {ex}");
            SetStatusText($"ルート検索エラー: {ex.Message}");
        }
    }

    /// <summary>
    /// 目的地名と緯度・経度を指定して直接徒歩ルートを取得・描画する（天台駅など座標指定プリセット用）
    /// </summary>
    public async Task SearchAndDrawRouteToLatLngAsync(string destinationLabel, double destLat, double destLng)
    {
        if (GeoTracker == null || !GeoTracker.HasGpsFix)
        {
            SetStatusText("GPS測位が完了してから案内を開始してください");
            return;
        }
        if (!GeoTracker.IsOriginCalibrated)
        {
            GeoTracker.CalibrateOriginNow();
        }

        SetStatusText($"「{destinationLabel}」への徒歩ルートを計算中…");

        try
        {
            // Routes API で徒歩ルートを取得
            string routesUrl = "https://routes.googleapis.com/directions/v2:computeRoutes";
            var routeReq = new
            {
                origin = new
                {
                    location = new
                    {
                        latLng = new { latitude = GeoTracker.CurrentLatitude, longitude = GeoTracker.CurrentLongitude }
                    }
                },
                destination = new
                {
                    location = new
                    {
                        latLng = new { latitude = destLat, longitude = destLng }
                    }
                },
                travelMode = "WALK",
                languageCode = "ja"
            };

            string routesJson = await GoogleApiHelper.SendPostRequest(
                routesUrl,
                JsonConvert.SerializeObject(routeReq),
                "routes.duration,routes.distanceMeters,routes.polyline.encodedPolyline");

            if (string.IsNullOrEmpty(routesJson))
            {
                SetStatusText("ルート取得に失敗しました");
                return;
            }

            var routeRes = JsonConvert.DeserializeObject<NewRouteResponse>(routesJson);
            if (routeRes == null || routeRes.routes == null || routeRes.routes.Count == 0)
            {
                SetStatusText("徒歩ルートが見つかりませんでした");
                return;
            }

            var route = routeRes.routes[0];
            _routeDistanceMeters = route.distanceMeters;
            _routeDurationText   = route.duration;

            List<LatLng> decoded = DecodePolyline(route.polyline.encodedPolyline);
            if (SidewalkSnapper != null)
            {
                decoded = SidewalkSnapper.SnapLatLngPoints(decoded);
            }

            _routeLatLngs = decoded;
            _crossingStopActive = false;
            _crossingGraceActive = false;

            // ルート構築＆ランドマーク生成
            RebuildWorldRoutePoints();
            ComputeCrossingZones();
            SpawnLandmarkUFO();
            UpdateRouteParticles();
            UpdateLandmarkVisibility();
            UpdateRouteInfoHUD();

            if (StartMovementButton != null) StartMovementButton.interactable = true;
            SetStatusText($"「{destinationLabel}」ルート作成完了 ({_routeDistanceMeters}m)！\n「移動開始」を押してください");
        }
        catch (Exception ex)
        {
            Debug.LogError($"[XREALNav] Route error: {ex}");
            SetStatusText($"ルート検索エラー: {ex.Message}");
        }
    }

    private void RebuildWorldRoutePoints()
    {
        _routeWorldPoints.Clear();
        if (_routeLatLngs == null || _routeLatLngs.Count == 0 || GeoTracker == null) return;

        double baseAlt = _routeLatLngs[0].altitude;
        for (int i = 0; i < _routeLatLngs.Count; i++)
        {
            float relAlt = (baseAlt != 0.0 && _routeLatLngs[i].altitude != 0.0)
                ? (float)(_routeLatLngs[i].altitude - baseAlt)
                : 0f;
            _routeWorldPoints.Add(GeoTracker.LatLngToWorld(_routeLatLngs[i].latitude, _routeLatLngs[i].longitude, relAlt));
        }
    }

    private void ComputeCrossingZones()
    {
        _crossingZones.Clear();
        if (SidewalkSnapper == null || !SidewalkSnapper.HasLaneCenterData || _routeLatLngs.Count < 2) return;

        float totalDist = 0f;
        for (int i = 0; i < _routeLatLngs.Count - 1; i++)
        {
            float segLen = Vector3.Distance(_routeWorldPoints[i], _routeWorldPoints[i + 1]);
            var crossings = SidewalkSnapper.GetAllLaneCenterCrossingsOnSegment(
                _routeLatLngs[i].latitude, _routeLatLngs[i].longitude,
                _routeLatLngs[i + 1].latitude, _routeLatLngs[i + 1].longitude);

            if (crossings != null && crossings.Count > 0)
            {
                foreach (double t in crossings)
                {
                    float d = totalDist + (float)t * segLen;
                    _crossingZones.Add((Mathf.Max(0f, d - 1.5f), d + 2.5f));
                }
            }
            totalDist += segLen;
        }
    }

    // ─────────────────────────────────────────────
    // 経路ドットパーティクル
    // ─────────────────────────────────────────────

    private void InitRouteParticleSystem()
    {
        var go = new GameObject("XREAL_RouteDotParticles");
        go.transform.SetParent(transform, false);

        _routeParticles = go.AddComponent<ParticleSystem>();
        _routeParticleRenderer = go.GetComponent<ParticleSystemRenderer>();
        _routeParticleRenderer.enabled = false;

        var main = _routeParticles.main;
        main.loop            = false;
        main.playOnAwake     = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime   = Mathf.Infinity;
        main.startSpeed      = 0f;
        main.startSize       = DotSize;
        main.startColor      = _dotColor;
        main.maxParticles    = 2000;

        var emission = _routeParticles.emission;
        emission.enabled = false;

        bool isSRP = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null;
        Shader dotShader = isSRP
            ? (Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default"))
            : (Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color"));

        if (dotShader != null)
        {
            _dotMaterial = new Material(dotShader);
            _dotMaterial.color = (dotShader.name == "Unlit/Color") ? _dotColor : Color.white;
            _routeParticleRenderer.material = _dotMaterial;
        }
        _routeParticleRenderer.renderMode = ParticleSystemRenderMode.Billboard;
        _routeParticleRenderer.alignment  = ParticleSystemRenderSpace.View;
    }

    private void UpdateRouteParticles()
    {
        if (_routeParticles == null || _routeWorldPoints.Count < 2) return;

        _routeParticles.Clear();
        _routeParticleRenderer.enabled = true;

        float accDist = 0f;
        float nextDotDist = 0f;
        var emitParams = new ParticleSystem.EmitParams();

        for (int i = 0; i < _routeWorldPoints.Count - 1; i++)
        {
            Vector3 a = _routeWorldPoints[i];
            Vector3 b = _routeWorldPoints[i + 1];
            float segLen = Vector3.Distance(a, b);
            if (segLen < 0.01f) continue;

            while (nextDotDist <= accDist + segLen)
            {
                float t = (nextDotDist - accDist) / segLen;
                Vector3 pos = Vector3.Lerp(a, b, t);
                pos.y += DotGroundOffset;

                bool inCrossing = false;
                foreach (var z in _crossingZones)
                {
                    if (nextDotDist >= z.start && nextDotDist <= z.end) { inCrossing = true; break; }
                }

                emitParams.position   = pos;
                emitParams.startColor = inCrossing ? _crossingDotColor : _dotColor;
                _routeParticles.Emit(emitParams, 1);

                nextDotDist += Mathf.Max(0.3f, DotSpacingMeters);
            }
            accDist += segLen;
        }
    }

    // ─────────────────────────────────────────────
    // ランドマークUFO（地面原点＋遠方投影）
    // ─────────────────────────────────────────────

    private void SpawnLandmarkUFO()
    {
        if (_landmarkUFO != null) Destroy(_landmarkUFO);
        if (LandmarkUFOPrefab == null || _routeWorldPoints.Count == 0) return;

        _landmarkUFO = Instantiate(LandmarkUFOPrefab);
        _landmarkUFO.name = "XREAL_LandmarkUFO";
        _landmarkUFO.transform.localScale = Vector3.one * Mathf.Max(0.1f, DestinationScale);
    }

    private void UpdateLandmarkVisibility()
    {
        if (_landmarkUFO == null || _routeWorldPoints.Count == 0) return;

        Vector3 truePos = _routeWorldPoints[_routeWorldPoints.Count - 1];
        Camera cam = Camera.main;
        float baseScale = Mathf.Max(0.1f, DestinationScale);

        if (cam == null)
        {
            _landmarkUFO.transform.position = truePos;
            _landmarkUFO.transform.localScale = Vector3.one * baseScale;
            return;
        }

        Vector3 camPos = cam.transform.position;
        Vector3 toDest = truePos - camPos;
        float dist = toDest.magnitude;
        float maxRenderDist = Mathf.Max(15f, cam.farClipPlane * 0.75f);

        if (dist > maxRenderDist)
        {
            float posRatio = maxRenderDist / dist;
            float scaleRatio = maxRenderDist / Mathf.Min(dist, 150f);
            _landmarkUFO.transform.position   = camPos + toDest * posRatio;
            _landmarkUFO.transform.localScale = Vector3.one * (baseScale * scaleRatio);
        }
        else
        {
            _landmarkUFO.transform.position   = truePos;
            _landmarkUFO.transform.localScale = Vector3.one * baseScale;
        }
    }

    // ─────────────────────────────────────────────
    // 移動・ペースメーカー制御・信号待ち・到着演出
    // ─────────────────────────────────────────────

    public void OnStartMovementClick()
    {
        if (_isPlayingArrivalSequence) return;
        if (_routeWorldPoints.Count < 2)
        {
            SetStatusText("先にルートを作成してください");
            return;
        }

        if (GeoTracker != null) GeoTracker.RebaseGroundYToCamera();
        RebuildWorldRoutePoints();

        if (_guideUFO != null) Destroy(_guideUFO);
        if (GuideUFOPrefab != null)
        {
            _guideUFO = Instantiate(GuideUFOPrefab, _routeWorldPoints[0], Quaternion.identity);
            _guideUFO.name = "XREAL_GuideUFO";
            _guideUFO.transform.localScale = Vector3.one * Mathf.Max(0.1f, CharacterScale);
            _ufoController = _guideUFO.GetComponentInChildren<UFOFloatController>();
            if (_ufoController != null) _ufoController.isWaiting = false;
        }

        _currentRouteProgress = 0f;
        _characterVelocity = Vector3.zero;
        _isMoving = true;
        _isPaused = false;
        _crossingStopActive = false;
        _crossingGraceActive = false;

        if (_currentMode == NavigationMode.OnTime) OnArrivalTimeChanged();
        if (StartMovementButton != null) StartMovementButton.interactable = false;
        SetStatusText($"ガイド開始！速度 {_moveSpeed:F1} m/s");
    }

    private void UpdateMovement()
    {
        float totalLen = GetTotalRouteLength();
        if (totalLen < 0.5f) return;

        // ユーザーとガイドUFOの水平距離
        Camera cam = Camera.main;
        float distFromUser = 0f;
        if (cam != null)
        {
            Vector2 cXZ = new Vector2(cam.transform.position.x, cam.transform.position.z);
            Vector2 uXZ = new Vector2(_guideUFO.transform.position.x, _guideUFO.transform.position.z);
            distFromUser = Vector2.Distance(cXZ, uXZ);
        }

        // [1] 道路横断手前停止中
        if (_crossingStopActive)
        {
            if (distFromUser <= CrossingResumeProximity)
            {
                _crossingStopActive = false;
                _crossingGraceActive = true;
                if (_ufoController != null) _ufoController.isWaiting = false;
                SetStatusText("横断再開します");
            }
            else
            {
                return;
            }
        }

        // [2] 道路横断グレース抜け判定
        if (_crossingGraceActive && _currentRouteProgress >= _crossingExitProgress)
        {
            _crossingGraceActive = false;
        }

        // [3] 道路横断手前停止チェック
        if (!_crossingGraceActive && !_crossingStopActive && _crossingZones.Count > 0)
        {
            float currentDist = _currentRouteProgress * totalLen;
            foreach (var z in _crossingZones)
            {
                if (currentDist >= z.start - LaneCrossingStopDistance && currentDist <= z.start + 0.5f)
                {
                    _crossingStopActive = true;
                    _crossingExitProgress = Mathf.Clamp01(z.end / totalLen);
                    _characterVelocity = Vector3.zero;
                    if (_ufoController != null) _ufoController.isWaiting = true;
                    SetStatusText("横断手前で待機中… 近づくと再開します");
                    return;
                }
            }
        }

        // [4] 離れすぎ一時停止（ヒステリシス）
        if (_isPaused)
        {
            if (distFromUser <= ResumeDistanceFromUser) _isPaused = false;
            else return;
        }
        else if (distFromUser > MaxDistanceFromUser)
        {
            _isPaused = true;
            SetStatusText("待機中… UFOに近づいてください");
            return;
        }

        // [5] 時間厳守モードのリアルタイム速度補正
        if (_currentMode == NavigationMode.OnTime)
        {
            float remDist = totalLen * (1f - _currentRouteProgress);
            float remSec  = (float)(_plannedArrivalTime - DateTime.Now).TotalSeconds;
            if (remSec > 5f)
            {
                _moveSpeed = Mathf.Clamp(remDist / remSec, 0.4f, 2.4f);
            }
        }

        // [6] ルート進行度更新
        _currentRouteProgress += (_moveSpeed / totalLen) * Time.deltaTime;
        if (_currentRouteProgress >= 1.0f)
        {
            _currentRouteProgress = 1.0f;
            if (!_isPlayingArrivalSequence)
            {
                StartCoroutine(PlayArrivalSequence());
            }
            return;
        }

        Vector3 targetPos = GetPointAtProgress(_currentRouteProgress, totalLen);
        Vector3 nextPos = Vector3.SmoothDamp(_guideUFO.transform.position, targetPos, ref _characterVelocity, Mathf.Max(0.01f, CharSmoothTime));
        Vector3 moveDir = nextPos - _guideUFO.transform.position;
        moveDir.y = 0f;
        if (moveDir.sqrMagnitude > 0.0001f)
        {
            _guideUFO.transform.rotation = Quaternion.Slerp(_guideUFO.transform.rotation, Quaternion.LookRotation(moveDir.normalized, Vector3.up), Time.deltaTime * 8f);
        }
        _guideUFO.transform.position = nextPos;
    }

    private IEnumerator PlayArrivalSequence()
    {
        _isPlayingArrivalSequence = true;
        _isMoving = false;
        _characterVelocity = Vector3.zero;
        if (_ufoController != null) _ufoController.isWaiting = false;

        if (_guideUFO != null)
        {
            Vector3 startPos = _guideUFO.transform.position;
            Vector3 fallbackTarget = startPos + Vector3.up * LandmarkAltitude;
            float duration = Mathf.Max(0.1f, ArrivalSuctionDuration);
            float elapsed = 0f;

            SetStatusText("目的地に到着します…");

            while (elapsed < duration)
            {
                if (_guideUFO == null) break;
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float eased = t * t;

                Vector3 targetPos = fallbackTarget;
                if (_landmarkUFO != null)
                {
                    Transform ufoNode = _landmarkUFO.transform.Find("UFO_Float");
                    targetPos = ufoNode != null
                        ? ufoNode.position
                        : _landmarkUFO.transform.position + Vector3.up * (LandmarkAltitude * _landmarkUFO.transform.localScale.y);
                }

                _guideUFO.transform.position   = Vector3.Lerp(startPos, targetPos, eased);
                _guideUFO.transform.localScale = Vector3.one * Mathf.Lerp(Mathf.Max(0.1f, CharacterScale), 0f, eased);
                yield return null;
            }

            if (_guideUFO != null)
            {
                Destroy(_guideUFO);
                _guideUFO = null;
            }
        }

        _ufoController = null;
        if (StartMovementButton != null) StartMovementButton.interactable = true;
        SetStatusText("目的地に到着しました！");
        _isPlayingArrivalSequence = false;
    }

    // ─────────────────────────────────────────────
    // ユーティリティ
    // ─────────────────────────────────────────────

    private float GetTotalRouteLength()
    {
        float len = 0f;
        for (int i = 0; i < _routeWorldPoints.Count - 1; i++)
            len += Vector3.Distance(_routeWorldPoints[i], _routeWorldPoints[i + 1]);
        return len;
    }

    private Vector3 GetPointAtProgress(float progress, float totalLen)
    {
        float targetDist = Mathf.Clamp01(progress) * totalLen;
        float acc = 0f;
        for (int i = 0; i < _routeWorldPoints.Count - 1; i++)
        {
            float seg = Vector3.Distance(_routeWorldPoints[i], _routeWorldPoints[i + 1]);
            if (acc + seg >= targetDist && seg > 0.0001f)
            {
                float t = (targetDist - acc) / seg;
                return Vector3.Lerp(_routeWorldPoints[i], _routeWorldPoints[i + 1], t);
            }
            acc += seg;
        }
        return _routeWorldPoints[_routeWorldPoints.Count - 1];
    }

    private void UpdateRouteInfoHUD()
    {
        if (RouteInfoText == null) return;
        string modeLabel = (_currentMode == NavigationMode.OnTime) ? "時間厳守" : "道案内";
        float remDist = _routeDistanceMeters * (1f - _currentRouteProgress);
        string gpsInfo = GeoTracker != null ? $"GPS±{GeoTracker.CurrentAccuracyMeters:F0}m" : "";
        RouteInfoText.text = $"[{modeLabel}] 残り {remDist:F0}m / 速度 {_moveSpeed:F1}m/s\n進捗 {_currentRouteProgress * 100f:F0}%  {gpsInfo}";
    }

    private void SetStatusText(string msg)
    {
        if (StatusText != null) StatusText.text = msg;
    }

    public static List<LatLng> DecodePolyline(string encoded)
    {
        var poly = new List<LatLng>();
        if (string.IsNullOrEmpty(encoded)) return poly;

        int index = 0, len = encoded.Length;
        int lat = 0, lng = 0;

        while (index < len)
        {
            int b, shift = 0, result = 0;
            do
            {
                b = encoded[index++] - 63;
                result |= (b & 0x1f) << shift;
                shift += 5;
            } while (b >= 0x20 && index < len);
            int dlat = ((result & 1) != 0 ? ~(result >> 1) : (result >> 1));
            lat += dlat;

            shift = 0; result = 0;
            do
            {
                b = encoded[index++] - 63;
                result |= (b & 0x1f) << shift;
                shift += 5;
            } while (b >= 0x20 && index < len);
            int dlng = ((result & 1) != 0 ? ~(result >> 1) : (result >> 1));
            lng += dlng;

            poly.Add(new LatLng { latitude = lat / 1E5, longitude = lng / 1E5, altitude = 0.0 });
        }
        return poly;
    }
}
