using UnityEngine;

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
    [Tooltip("Y軸回転速度（度/秒）")]
    public float spinSpeed      = 45f;

    [Header("発光エフェクト")]
    [Tooltip("発光させるRendererのマテリアルIndex")]
    public int   emitMatIndex   = 0;
    [Tooltip("発光色の基準（HDR）")]
    public Color emitColor      = new Color(0.3f, 0.8f, 1f);
    [Tooltip("発光強度の変動幅（HDR intensity）")]
    public float emitIntensity  = 1.5f;

    private Renderer _rend;
    private Material _mat; // インスタンスコピー
    private float    _appliedYOffset = 0f;
    private float    _spinAngle      = 0f;
    private float    _appliedSpin    = 0f;
    private bool     _hasApplied     = false;

    void Start()
    {
        // 子階層に "UFOLights" や発光用Rendererがあれば優先、なければ最初のRendererを取得
        Renderer[] renderers = GetComponentsInChildren<Renderer>();
        foreach (var r in renderers)
        {
            if (r.gameObject.name.Contains("Light") || r.gameObject.name.Contains("Emit") || r.gameObject.name.Contains("Core"))
            {
                _rend = r;
                break;
            }
        }
        if (_rend == null && renderers.Length > 0)
        {
            _rend = renderers[0];
        }

        if (_rend != null && emitMatIndex >= 0 && emitMatIndex < _rend.materials.Length)
        {
            _mat = _rend.materials[emitMatIndex]; // 自動でインスタンス化
            _mat.EnableKeyword("_EMISSION");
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
            _hasApplied = false;
        }
    }

    void LateUpdate()
    {
        float t = Time.time;

        // ── 上下浮遊（基準浮遊高さ + サイン波） ──
        float period = Mathf.Max(0.1f, floatPeriod);
        float yOffset = hoverHeight + Mathf.Sin(t * (2f * Mathf.PI / period)) * floatAmplitude;
        transform.localPosition += Vector3.up * yOffset;
        _appliedYOffset = yOffset;

        // ── Y軸スピン ──
        _spinAngle = (_spinAngle + spinSpeed * Time.deltaTime) % 360f;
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

    void OnDestroy()
    {
        if (_mat != null) Destroy(_mat); // メモリリーク防止
    }
}
