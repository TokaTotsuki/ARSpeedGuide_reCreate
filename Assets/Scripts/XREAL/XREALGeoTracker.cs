using System;
using UnityEngine;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

/// <summary>
/// XREAL Beam Pro (5G) の Android ネイティブ GPS / 磁気コンパスと、
/// XREAL One Pro + XREAL Eye の 6DoF トラッキングを統合するハイブリッド座標変換コンポーネント。
/// Active Input Handling が「Input System Package (New)」のみでも例外を出さずに動作する。
/// LocationManager.requestLocationUpdates により能動的にリアルタイムGPS受信を行う。
/// </summary>
public class XREALGeoTracker : MonoBehaviour
{
    [Header("測位・キャリブレーション設定")]
    [Tooltip("カメラ（目線）から地面までの標準高さ（m）")]
    public float eyeHeightMeters = 1.55f;
    [Tooltip("原点確定に必要なGPS水平精度の上限（m）")]
    public float initialMaxAccuracyMeters = 25.0f;
    [Tooltip("GPS更新のポーリング間隔（秒）")]
    public float gpsPollInterval = 1.0f;
    [Tooltip("長距離歩行時のGPSドリフト緩やか補正係数（0で無効、0.05〜0.15推奨）")]
    [Range(0f, 0.5f)]
    public float driftCorrectionFactor = 0.08f;
    [Tooltip("磁気偏角補正（度）。東京付近は西偏約7.5度のため -7.5")]
    public float magneticDeclinationDeg = -7.5f;

    [Header("Editor デバッグ用フォールバック座標（法政大学 市ヶ谷キャンパス付近）")]
    public double editorFallbackLat = 35.6956;
    public double editorFallbackLng = 139.7414;
    public float editorFallbackHeadingDeg = 0f;

    // 現在の測位状態
    public bool HasLocationPermission { get; private set; }
    public bool HasGpsFix { get; private set; }
    public bool IsOriginCalibrated { get; private set; }
    public double CurrentLatitude { get; private set; }
    public double CurrentLongitude { get; private set; }
    public float CurrentAccuracyMeters { get; private set; } = 999f;
    public float CurrentHeadingDeg { get; private set; } = 0f; // 真北=0, 東=90, 南=180, 西=270
    public bool HasHeading { get; private set; }

    // キャリブレーション済み原点（Unity ワールド座標と緯度経度の対応）
    private double _originLat;
    private double _originLng;
    private Vector3 _originWorldPos;     // 原点確定時のカメラ足元XZ・Y
    private float _northYawUnityDeg = 0f; // Unity ワールドの +Z から時計回りに真北までの角度（度）
    private float _nextPollTime = 0f;

#if UNITY_ANDROID && !UNITY_EDITOR
    private AndroidJavaObject _locationManager;
    private AndroidJavaObject _sensorManager;
    private AndroidJavaObject _rotationSensor;
    private HeadingSensorListener _headingListener;
    private NativeLocationListener _locationListener;
    private bool _androidInitialized = false;
    private bool _permissionRequested = false;

    private class NativeLocationListener : AndroidJavaProxy
    {
        private readonly object _lock = new object();
        private bool _hasPending;
        private double _lat;
        private double _lng;
        private float _acc;

        public NativeLocationListener() : base("android.location.LocationListener") { }

        public void onLocationChanged(AndroidJavaObject location)
        {
            if (location == null) return;
            try
            {
                double lat = location.Call<double>("getLatitude");
                double lng = location.Call<double>("getLongitude");
                float acc  = location.Call<float>("getAccuracy");
                lock (_lock)
                {
                    _lat = lat;
                    _lng = lng;
                    _acc = acc;
                    _hasPending = true;
                }
            }
            catch { }
        }

        // Android 12+ のオーバーロード（List<Location>）対策
        public void onLocationChanged(AndroidJavaObject[] locations)
        {
            if (locations != null && locations.Length > 0)
            {
                onLocationChanged(locations[locations.Length - 1]);
            }
        }

        public void onProviderEnabled(string provider) { }
        public void onProviderDisabled(string provider) { }
        public void onStatusChanged(string provider, int status, AndroidJavaObject extras) { }

        public bool TryConsume(out double lat, out double lng, out float acc)
        {
            lock (_lock)
            {
                if (!_hasPending)
                {
                    lat = 0; lng = 0; acc = 999f;
                    return false;
                }
                lat = _lat;
                lng = _lng;
                acc = _acc;
                _hasPending = false;
                return true;
            }
        }
    }

    private class HeadingSensorListener : AndroidJavaProxy
    {
        private readonly object _lock = new object();
        private float _headingDeg = 0f;
        private bool _hasHeading = false;

        public HeadingSensorListener() : base("android.hardware.SensorEventListener") { }

        public void onSensorChanged(AndroidJavaObject sensorEvent)
        {
            if (sensorEvent == null) return;
            try
            {
                // Android TYPE_ROTATION_VECTOR / TYPE_GEOMAGNETIC_ROTATION_VECTOR は
                // ENU（X=東, Y=北, Z=上）に対するデバイスのクォータニオン (qx, qy, qz[, qw]) を返す。
                // ※SensorManager.getRotationMatrixFromVector へ C# の float[] を渡しても
                //   JNI の値コピー仕様で書き戻されないため、C# 側で直接回転行列・方位角を算出する。
                float[] values = sensorEvent.Get<float[]>("values");
                if (values == null || values.Length < 3) return;

                float qx = values[0];
                float qy = values[1];
                float qz = values[2];
                float qw;
                if (values.Length >= 4)
                {
                    qw = values[3];
                }
                else
                {
                    float t = 1f - qx * qx - qy * qy - qz * qz;
                    qw = (t > 0f) ? Mathf.Sqrt(t) : 0f;
                }

                // 正規化
                float mag = Mathf.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
                if (mag < 0.0001f) return;
                qx /= mag; qy /= mag; qz /= mag; qw /= mag;

                // デバイス座標 → ENU 座標の回転行列 R のうち、
                // デバイス +Y 軸（Beam Pro 先端・レーザー方向）の東(R1)・北(R4)成分を算出
                float sqX = 2f * qx * qx;
                float sqZ = 2f * qz * qz;
                float qxy = 2f * qx * qy;
                float qzw = 2f * qz * qw;

                float east  = qxy - qzw;          // R[1]
                float north = 1f - sqX - sqZ;     // R[4]

                // 端末がほぼ垂直に立っている場合は背面(-Z)の水平投影を使用
                if (east * east + north * north < 0.05f)
                {
                    float qxz = 2f * qx * qz;
                    float qyw = 2f * qy * qw;
                    float qyz = 2f * qy * qz;
                    float qxw = 2f * qx * qw;
                    east  = -(qxz + qyw);         // -R[2]
                    north = -(qyz - qxw);         // -R[5]
                }

                float azimuthDeg = Mathf.Atan2(east, north) * Mathf.Rad2Deg;
                if (azimuthDeg < 0f) azimuthDeg += 360f;

                lock (_lock)
                {
                    _headingDeg = azimuthDeg;
                    _hasHeading = true;
                }
            }
            catch { }
        }

        public void onAccuracyChanged(AndroidJavaObject sensor, int accuracy) { }

        public bool TryGetHeading(out float deg)
        {
            lock (_lock)
            {
                deg = _headingDeg;
                return _hasHeading;
            }
        }
    }
#endif

    void Start()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        TryInitAndroidSensors();
#else
        // Unity Editor 上では即座にフォールバック座標でテスト可能にする
        HasLocationPermission = true;
        CurrentLatitude = editorFallbackLat;
        CurrentLongitude = editorFallbackLng;
        CurrentAccuracyMeters = 3.0f;
        CurrentHeadingDeg = editorFallbackHeadingDeg;
        HasHeading = true;
        HasGpsFix = true;
        CalibrateOriginNow();
#endif
    }

    void Update()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!_androidInitialized)
        {
            TryInitAndroidSensors();
            return;
        }

        if (_headingListener != null && _headingListener.TryGetHeading(out float magDeg))
        {
            CurrentHeadingDeg = Mathf.Repeat(magDeg + magneticDeclinationDeg, 360f);
            HasHeading = true;
        }

        // 1. 能動的コールバック (requestLocationUpdates) で届いた最新位置を取り込む
        if (_locationListener != null && _locationListener.TryConsume(out double lat, out double lng, out float acc))
        {
            ApplyNewLocation(lat, lng, acc);
        }

        // 2. 念のため定期ポーリング (getLastKnownLocation) も併用
        if (Time.time >= _nextPollTime)
        {
            _nextPollTime = Time.time + Mathf.Max(0.5f, gpsPollInterval);
            PollAndroidLastKnownLocation();
        }
#endif
    }

    void OnDestroy()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            if (_locationManager != null && _locationListener != null)
            {
                _locationManager.Call("removeUpdates", _locationListener);
            }
            if (_sensorManager != null && _headingListener != null)
            {
                _sensorManager.Call("unregisterListener", _headingListener);
            }
        }
        catch { }
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private void TryInitAndroidSensors()
    {
        bool hasFine   = Permission.HasUserAuthorizedPermission(Permission.FineLocation);
        bool hasCoarse = Permission.HasUserAuthorizedPermission(Permission.CoarseLocation);
        HasLocationPermission = hasFine || hasCoarse;

        if (!HasLocationPermission)
        {
            if (!_permissionRequested)
            {
                _permissionRequested = true;
                Permission.RequestUserPermissions(new[] { Permission.FineLocation, Permission.CoarseLocation });
            }
            return;
        }

        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var looperClass = new AndroidJavaClass("android.os.Looper"))
            using (var mainLooper = looperClass.CallStatic<AndroidJavaObject>("getMainLooper"))
            {
                _locationManager = activity.Call<AndroidJavaObject>("getSystemService", "location");
                _sensorManager   = activity.Call<AndroidJavaObject>("getSystemService", "sensor");

                // 能動的リアルタイムGPS受信を開始（GPS + Network 両方登録）
                if (_locationManager != null)
                {
                    _locationListener = new NativeLocationListener();
                    string[] activeProviders = { "gps", "network" };
                    foreach (var provider in activeProviders)
                    {
                        try
                        {
                            bool enabled = _locationManager.Call<bool>("isProviderEnabled", provider);
                            if (enabled)
                            {
                                _locationManager.Call("requestLocationUpdates", provider, 1000L, 0.5f, _locationListener, mainLooper);
                                Debug.Log($"[XREALGeo] requestLocationUpdates started for provider: {provider}");
                            }
                        }
                        catch (Exception pex)
                        {
                            Debug.LogWarning($"[XREALGeo] Provider {provider} registration skipped: {pex.Message}");
                        }
                    }
                }

                // TYPE_ROTATION_VECTOR (11) で高精度な真北方位を取得（未対応なら TYPE_GEOMAGNETIC_ROTATION_VECTOR (20)）
                if (_sensorManager != null)
                {
                    _rotationSensor = _sensorManager.Call<AndroidJavaObject>("getDefaultSensor", 11);
                    if (_rotationSensor == null)
                    {
                        _rotationSensor = _sensorManager.Call<AndroidJavaObject>("getDefaultSensor", 20);
                    }
                    if (_rotationSensor != null)
                    {
                        _headingListener = new HeadingSensorListener();
                        // SENSOR_DELAY_UI (2)
                        _sensorManager.Call<bool>("registerListener", _headingListener, _rotationSensor, 2);
                        Debug.Log("[XREALGeo] RotationVector sensor registered.");
                    }
                    else
                    {
                        Debug.LogWarning("[XREALGeo] No RotationVector sensor found on this device.");
                    }
                }
            }
            _androidInitialized = true;
            PollAndroidLastKnownLocation();
            Debug.Log("[XREALGeo] Android LocationManager (active updates) & RotationVector sensor initialized.");
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[XREALGeo] Android sensor init error: {ex.Message}");
        }
    }

    private void PollAndroidLastKnownLocation()
    {
        if (_locationManager == null) return;
        try
        {
            AndroidJavaObject bestLoc = null;
            string[] providers = { "gps", "fused", "network" };
            foreach (var p in providers)
            {
                try
                {
                    var loc = _locationManager.Call<AndroidJavaObject>("getLastKnownLocation", p);
                    if (loc == null) continue;
                    if (bestLoc == null)
                    {
                        bestLoc = loc;
                    }
                    else
                    {
                        long tNew = loc.Call<long>("getTime");
                        long tBest = bestLoc.Call<long>("getTime");
                        float accNew = loc.Call<float>("getAccuracy");
                        float accBest = bestLoc.Call<float>("getAccuracy");
                        if (tNew > tBest + 10000 || (Mathf.Abs(tNew - tBest) <= 10000 && accNew < accBest))
                        {
                            bestLoc = loc;
                        }
                    }
                }
                catch { }
            }

            if (bestLoc != null)
            {
                double lat = bestLoc.Call<double>("getLatitude");
                double lng = bestLoc.Call<double>("getLongitude");
                float acc  = bestLoc.Call<float>("getAccuracy");
                ApplyNewLocation(lat, lng, acc);
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[XREALGeo] PollAndroidLastKnownLocation error: {ex.Message}");
        }
    }
#endif

    private void ApplyNewLocation(double lat, double lng, float acc)
    {
        if (Math.Abs(lat) <= 0.0001 && Math.Abs(lng) <= 0.0001) return;

        CurrentLatitude       = lat;
        CurrentLongitude      = lng;
        CurrentAccuracyMeters = acc;
        HasGpsFix = true;

        if (!IsOriginCalibrated && CurrentAccuracyMeters <= initialMaxAccuracyMeters)
        {
            CalibrateOriginNow();
        }
        else if (IsOriginCalibrated && driftCorrectionFactor > 0f && CurrentAccuracyMeters <= 15f)
        {
            ApplyGentleDriftCorrection();
        }
    }

    /// <summary>
    /// 現在の GPS 座標・コンパス方位・カメラ 6DoF 位置を基準としてワールド原点をキャリブレーションする。
    /// 屋外で北方向がズレたと感じたときに手動再実行も可能。
    /// </summary>
    public void CalibrateOriginNow()
    {
        if (!HasGpsFix) return;

        Camera cam = Camera.main;
        Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
        float camYaw = cam != null ? cam.transform.eulerAngles.y : 0f;

        _originLat = CurrentLatitude;
        _originLng = CurrentLongitude;
        _originWorldPos = new Vector3(camPos.x, camPos.y - eyeHeightMeters, camPos.z);

        // カメラが向いている Unity Yaw が現実の CurrentHeadingDeg に対応するため、
        // 真北 (0°) は Unity ワールドで (camYaw - CurrentHeadingDeg) 方向になる
        _northYawUnityDeg = Mathf.Repeat(camYaw - CurrentHeadingDeg, 360f);
        IsOriginCalibrated = true;

        Debug.Log($"[XREALGeo] Origin calibrated: Lat={_originLat:F6}, Lng={_originLng:F6}, Heading={CurrentHeadingDeg:F1}°, NorthYawUnity={_northYawUnityDeg:F1}°");
    }

    /// <summary>
    /// 長距離歩行時の 6DoF ドリフトを GPS 位置で緩やかに水平補正する
    /// </summary>
    private void ApplyGentleDriftCorrection()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        Vector3 gpsWorld = LatLngToWorld(CurrentLatitude, CurrentLongitude, 0f);
        Vector3 err = new Vector3(cam.transform.position.x - gpsWorld.x, 0f, cam.transform.position.z - gpsWorld.z);
        if (err.magnitude > 2.0f && err.magnitude < 40.0f)
        {
            _originWorldPos += err * driftCorrectionFactor;
        }
    }

    /// <summary>
    /// 緯度・経度（＋原点からの相対標高）を XREAL 6DoF の Unity ワールド座標へ変換する
    /// </summary>
    public Vector3 LatLngToWorld(double lat, double lng, float relativeAltitudeMeters = 0f)
    {
        double cosLat = Math.Cos(_originLat * Math.PI / 180.0);
        float dEast  = (float)((lng - _originLng) * 111320.0 * cosLat);
        float dNorth = (float)((lat - _originLat) * 111320.0);

        // 真北が _northYawUnityDeg の方向を向くように水平回転
        Quaternion northRot = Quaternion.Euler(0f, _northYawUnityDeg, 0f);
        Vector3 worldOffset = northRot * new Vector3(dEast, 0f, dNorth);

        return new Vector3(
            _originWorldPos.x + worldOffset.x,
            _originWorldPos.y + relativeAltitudeMeters,
            _originWorldPos.z + worldOffset.z
        );
    }

    /// <summary>
    /// カメラの現在地面高さを基準に原点Yを合わせる（移動開始時の足元基準合わせ）
    /// </summary>
    public void RebaseGroundYToCamera()
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        _originWorldPos.y = cam.transform.position.y - eyeHeightMeters;
    }
}
