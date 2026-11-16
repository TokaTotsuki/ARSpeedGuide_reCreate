using UnityEngine;

[DefaultExecutionOrder(-10)]
public class WarpGateController : MonoBehaviour
{
    [Tooltip("リング全体の回転速度（度/秒）")]
    public float rotateSpeed = 30f;
    [Tooltip("上下の浮遊幅（メートル）")]
    public float floatAmplitude = 0.3f;
    [Tooltip("浮遊周期（秒）")]
    public float floatPeriod = 3f;

    private float _appliedYOffset = 0f;
    private bool  _hasApplied     = false;

    void Update()
    {
        // ARNavigationManager_snap.UpdateDestinationVisibility() が座標を更新する前に前フレームの浮遊オフセットを戻す
        if (_hasApplied)
        {
            transform.localPosition -= Vector3.up * _appliedYOffset;
            _hasApplied = false;
        }
    }

    void LateUpdate()
    {
        // ゆっくり回転してポータル感を演出
        transform.Rotate(Vector3.up, rotateSpeed * Time.deltaTime, Space.World);

        // 上下に浮遊
        float period = Mathf.Max(0.1f, floatPeriod);
        float y = Mathf.Sin(Time.time * (2f * Mathf.PI / period)) * floatAmplitude;
        transform.localPosition += Vector3.up * y;
        _appliedYOffset = y;
        _hasApplied     = true;
    }
}
