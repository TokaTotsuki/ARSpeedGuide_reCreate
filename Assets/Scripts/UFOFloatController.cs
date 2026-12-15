using UnityEngine;

/// <summary>
/// UFOの浮遊・回転・発光パルスに加え、
/// 歩行中の「光の尾（速度連動）」と信号待ち中の「ホバリング＋Ease In-Out 回転」を制御する。
/// </summary>
[DefaultExecutionOrder(-10)]
public class UFOFloatController : MonoBehaviour
{
    [Header("浮遊設定")]
    [Tooltip("地面からの基準浮遊高さ（メートル）")]
    public float hoverHeight    = 1.0f;
    [Tooltip("上下の振れ幅（メートル）")]
    public float floatAmplitude = 0.15f;
    [Tooltip("浮遊の周期（秒）")]
    public float floatPeriod    = 2.5f;

    [Header("回転設定")]
    [Tooltip("Y軸回転速度（度/秒）。歩行中のデフォルト速度")]
    public float spinSpeed      = 45f;

    [Header("発光エフェクト")]
    [Tooltip("発光させるRendererのマテリアルIndex")]
    public int   emitMatIndex   = 0;
    [Tooltip("発光色の基準（HDR）")]
    public Color emitColor      = new Color(0.3f, 0.8f, 1f);
    [Tooltip("発光強度の変動幅（HDR intensity）")]
    public float emitIntensity  = 1.5f;

    [Header("光の尾設定")]
    [Tooltip("未設定の場合は子オブジェクトから TrailRenderer を探し、無ければ自動生成する")]
    public TrailRenderer trailRenderer;
    [Tooltip("trailRenderer が無い場合に自動生成するか")]
    public bool autoCreateTrail = false;
    [Tooltip("光の尾の持続時間（秒）。1.2秒で歩行時に約1.4mの尾を引く")]
    public float trailTime        = 1.2f;
    [Tooltip("最大速度（m/s）。この値でTrail輝度が100%になる")]
    public float maxSpeedForTrail = 2.0f;
    [Tooltip("Trailの最大輝度（アルファ）")]
    public float trailMaxAlpha    = 0.9f;
    [Tooltip("停止時のTrail幅（m）")]
    public float trailMinWidth    = 0.08f;
    [Tooltip("最大速度時のTrail幅（m）")]
    public float trailMaxWidth    = 0.45f;
    [Tooltip("Trailの色（アルファは速度連動で上書き）")]
    public Color trailColor       = new Color(0.533f, 0.8f, 1f, 1f); // #88CCFF

    [Header("信号待ち設定")]
    [Tooltip("回転最大速度（度/秒）")]
    public float waitSpinMax    = 120f;
    [Tooltip("回転周期（秒）。この間隔で 遅→速→遅 を繰り返す")]
    public float waitSpinPeriod = 3.0f;

    /// <summary>横断停止中（信号待ち）かどうか。ARNavigationManager_snap から設定される。</summary>
    [HideInInspector] public bool isWaiting = false;

    private Renderer _rend;
    private Material _mat; // インスタンスコピー
    private float    _appliedYOffset = 0f;
    private float    _spinAngle      = 0f;
    private float    _appliedSpin    = 0f;
    private bool     _hasApplied     = false;

    private Vector3  _prevPosition;
    private bool     _hasPrevPosition = false;
    private bool     _prevWaiting     = false;
    private float    _waitTimer       = 0f;
    private Vector3  _trailBaseLocalPos = Vector3.zero;
    private bool     _trailReady      = false;
    private Gradient _trailGradient;
    private GradientColorKey[] _trailColorKeys;
    private GradientAlphaKey[] _trailAlphaKeys;

    void Start()
    {
        // 子階層に "UFOLights" や発光用Rendererがあれば優先、なければ最初のRendererを取得
        Renderer[] renderers = GetComponentsInChildren<Renderer>();
        foreach (var r in renderers)
        {
            if (r is TrailRenderer) continue;
            if (r.gameObject.name.Contains("Light") || r.gameObject.name.Contains("Emit") || r.gameObject.name.Contains("Core"))
            {
                _rend = r;
                break;
            }
        }
        if (_rend == null)
        {
            foreach (var r in renderers)
            {
                if (r is TrailRenderer) continue;
                _rend = r;
                break;
            }
        }

        if (_rend != null && emitMatIndex >= 0 && emitMatIndex < _rend.materials.Length)
        {
            _mat = _rend.materials[emitMatIndex]; // 自動でインスタンス化
            _mat.EnableKeyword("_EMISSION");
        }

        SetupTrail();
        ConfigureOcclusion();
    }

    /// <summary>
    /// TrailRenderer を取得（無ければ必要に応じて自動生成）して初期化。
    /// Built-in RP 環境で誤って URP シェーダーが付いていた場合も自動で互換シェーダーへ差し替える。
    /// </summary>
    private void SetupTrail()
    {
        if (trailRenderer == null)
            trailRenderer = GetComponentInChildren<TrailRenderer>();

        bool isSRP = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null;

        if (trailRenderer == null && autoCreateTrail)
        {
            var go = new GameObject("UFO_Trail");
            go.transform.SetParent(transform, false);
            trailRenderer = go.AddComponent<TrailRenderer>();
        }

        if (trailRenderer == null) return;

        // マテリアル未設定、または Built-in RP に URP シェーダーが割り当たっている場合は差し替える
        bool needsFixMat = trailRenderer.sharedMaterial == null
            || trailRenderer.sharedMaterial.shader == null
            || (!isSRP && trailRenderer.sharedMaterial.shader.name.Contains("Universal"));
        if (needsFixMat)
        {
            Shader sh = isSRP
                ? (Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default"))
                : (Shader.Find("Legacy Shaders/Particles/Additive") ?? Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default"));
            if (sh != null)
            {
                var mat = new Material(sh);
                if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", Color.white);
                if (mat.HasProperty("_Color"))     mat.SetColor("_Color", Color.white);
                trailRenderer.material = mat;
            }
        }

        trailRenderer.time              = trailTime;
        trailRenderer.minVertexDistance = 0.05f;
        trailRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trailRenderer.receiveShadows    = false;
        trailRenderer.startWidth        = trailMinWidth;
        trailRenderer.endWidth          = 0f;

        _trailGradient  = new Gradient();
        _trailColorKeys = new[]
        {
            new GradientColorKey(trailColor, 0f),
            new GradientColorKey(trailColor, 1f)
        };
        _trailAlphaKeys = new[]
        {
            new GradientAlphaKey(0f, 0f),
            new GradientAlphaKey(0f, 1f)
        };
        _trailGradient.SetKeys(_trailColorKeys, _trailAlphaKeys);
        trailRenderer.colorGradient = _trailGradient;
        _trailBaseLocalPos = trailRenderer.transform.localPosition;
        _trailReady        = false;
        trailRenderer.emitting = false; // 初回の浮遊オフセット加算が完了するまで頂点生成を保留
        trailRenderer.Clear();
    }

    /// <summary>
    /// 全マテリアルに対してDepth Occlusion関連プロパティを有効化（対応シェーダーのみ）
    /// </summary>
    private void ConfigureOcclusion()
    {
        var block = new MaterialPropertyBlock();
        foreach (var r in GetComponentsInChildren<Renderer>())
        {
            if (r is TrailRenderer) continue;
            var shared = r.sharedMaterials;
            bool hasProp = false;
            for (int i = 0; i < shared.Length; i++)
            {
                if (shared[i] != null && shared[i].HasProperty("_OcclusionStrength")) { hasProp = true; break; }
            }
            if (!hasProp) continue;

            r.GetPropertyBlock(block);
            block.SetFloat("_OcclusionStrength", 1.0f);
            r.SetPropertyBlock(block);
        }
    }

    void Update()
    {
        // ARNavigationManager_snap.Update() が SmoothDamp / LookRotation を計算する前に、
        // 前フレームで加算した視覚オフセット（浮遊Y・スピン回転）を一旦戻すことで座標競合を防ぐ
        if (_hasApplied)
        {
            transform.localPosition -= Vector3.up * _appliedYOffset;
            transform.Rotate(Vector3.up, -_appliedSpin, Space.Self);

            // TrailRenderer が Update 中に経路ライン高さ（地面側）の座標をサンプリングして
            // 尾が下に伸びてしまうのを防ぐため、子オブジェクト側で逆補正してワールド高さを維持する
            if (trailRenderer != null && trailRenderer.transform != transform)
            {
                float scaleY = Mathf.Max(0.001f, transform.localScale.y);
                trailRenderer.transform.localPosition = _trailBaseLocalPos + Vector3.up * (_appliedYOffset / scaleY);
            }

            _hasApplied = false;
        }
    }

    void LateUpdate()
    {
        float t  = Time.time;
        float dt = Time.deltaTime;

        // ── 光の尾（視覚オフセット加算前の「実移動位置」から速度を算出） ──
        UpdateTrail(dt);

        // ── 上下浮遊（基準浮遊高さ + サイン波） ──
        float period = Mathf.Max(0.1f, floatPeriod);
        float yOffset = hoverHeight + Mathf.Sin(t * (2f * Mathf.PI / period)) * floatAmplitude;
        transform.localPosition += Vector3.up * yOffset;
        _appliedYOffset = yOffset;

        // 逆補正していた Trail のローカル位置を元に戻す（ワールド高さは滑らかに連続）
        if (trailRenderer != null && trailRenderer.transform != transform)
        {
            trailRenderer.transform.localPosition = _trailBaseLocalPos;
            if (!_trailReady)
            {
                trailRenderer.Clear();
                trailRenderer.emitting = true;
                _trailReady = true;
            }
        }

        // ── Y軸スピン ──
        float spin = spinSpeed; // 歩行中はデフォルト速度
        if (isWaiting)
        {
            if (!_prevWaiting) _waitTimer = 0f; // 待機開始時は「ゆっくり」から始める
            _waitTimer += dt;

            // Sineの半波で 0→1→0 を waitSpinPeriod 秒周期で繰り返す（Ease In-Out）
            float p = Mathf.Max(0.1f, waitSpinPeriod);
            float phase = (_waitTimer % p) / p; // 0≤phase<1
            float eased = Mathf.Sin(phase * Mathf.PI);
            spin = eased * waitSpinMax;
        }
        _prevWaiting = isWaiting;

        _spinAngle = (_spinAngle + spin * dt) % 360f;
        transform.Rotate(Vector3.up, _spinAngle, Space.Self);
        _appliedSpin = _spinAngle;
        _hasApplied  = true;

        // ── 発光パルス ──
        if (_mat != null)
        {
            float pulse = (Mathf.Sin(t * 3f) * 0.5f + 0.5f); // 0～1
            Color hdrColor = emitColor * (emitIntensity * Mathf.Lerp(0.3f, 1.0f, pulse));
            _mat.SetColor("_EmissionColor", hdrColor);
        }
    }

    /// <summary>
    /// 移動速度が高いほどTrailの幅と輝度を増す。停止中・信号待ち中は消える。
    /// </summary>
    private void UpdateTrail(float dt)
    {
        Vector3 pos = transform.position;
        float speed = 0f;
        if (_hasPrevPosition && dt > 0.0001f)
            speed = Vector3.Distance(pos, _prevPosition) / dt;
        _prevPosition    = pos;
        _hasPrevPosition = true;

        if (trailRenderer == null) return;

        float ratio = Mathf.Clamp01(speed / Mathf.Max(0.01f, maxSpeedForTrail));

        trailRenderer.startWidth = Mathf.Lerp(trailMinWidth, trailMaxWidth, ratio);
        trailRenderer.endWidth   = 0f;

        float headAlpha = Mathf.Lerp(0f, trailMaxAlpha, ratio);
        if (_trailGradient != null && _trailAlphaKeys != null)
        {
            _trailAlphaKeys[0].alpha = headAlpha;
            _trailAlphaKeys[1].alpha = 0f;
            _trailGradient.SetKeys(_trailColorKeys, _trailAlphaKeys);
            trailRenderer.colorGradient = _trailGradient;
        }
        else
        {
            var col = trailColor;
            col.a = headAlpha;
            trailRenderer.startColor = col;

            var colEnd = trailColor;
            colEnd.a = 0f;
            trailRenderer.endColor = colEnd;
        }
    }

    void OnDestroy()
    {
        if (_mat != null) Destroy(_mat); // メモリリーク防止
    }
}
