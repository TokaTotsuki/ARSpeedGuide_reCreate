using UnityEngine;

/// <summary>
/// XREAL One Pro 3D表示テスト用：ガイドUFOを前方でゆっくり周回飛行させ、
/// 6DoF立体視・浮遊・スピン・光の尾・信号待ち回転を室内でも一括確認できるようにする。
/// </summary>
public class XREALUFOTestOrbit : MonoBehaviour
{
    [Header("テスト軌道設定")]
    [Tooltip("周回の中心座標（開始位置からのオフセット）")]
    public Vector3 centerOffset = new Vector3(0f, -0.3f, 2.5f);
    [Tooltip("周回半径（m）")]
    public float orbitRadius = 0.8f;
    [Tooltip("移動速度（m/s）")]
    public float moveSpeed = 1.0f;

    [Header("信号待ちテスト")]
    [Tooltip("一定時間ごとに一時停止して信号待ち回転を確認する")]
    public bool testWaitingSpin = true;
    public float moveDuration = 7.0f;
    public float waitDuration = 3.0f;

    private Vector3 _center;
    private float _angle = 0f;
    private float _cycleTimer = 0f;
    private UFOFloatController _ufoCtrl;

    void Start()
    {
        _center = centerOffset;
        _ufoCtrl = GetComponentInChildren<UFOFloatController>();
        transform.position = _center + new Vector3(Mathf.Cos(_angle) * orbitRadius, 0f, Mathf.Sin(_angle) * orbitRadius);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        bool waiting = false;

        if (testWaitingSpin)
        {
            float cycle = Mathf.Max(0.1f, moveDuration + waitDuration);
            _cycleTimer = (_cycleTimer + dt) % cycle;
            waiting = _cycleTimer >= moveDuration;
        }

        if (_ufoCtrl != null)
        {
            _ufoCtrl.isWaiting = waiting;
        }

        if (!waiting)
        {
            float angularSpeed = moveSpeed / Mathf.Max(0.1f, orbitRadius);
            _angle += angularSpeed * dt;
            Vector3 nextPos = _center + new Vector3(Mathf.Cos(_angle) * orbitRadius, 0f, Mathf.Sin(_angle) * orbitRadius);
            Vector3 dir = nextPos - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.0001f)
            {
                transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            }
            transform.position = nextPos;
        }
    }
}
