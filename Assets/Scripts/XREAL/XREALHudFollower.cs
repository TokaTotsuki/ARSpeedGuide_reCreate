using UnityEngine;

/// <summary>
/// XREAL One Pro の視界に対して World Space HUD を緩やかに追従（Lazy Follow）させる。
/// 歩行中に視界を塞がないよう、少し下方・指定距離に配置し、頭を大きく回したときのみ滑らかに追従する。
/// </summary>
public class XREALHudFollower : MonoBehaviour
{
    [Tooltip("カメラからの前方距離（m）")]
    public float distance = 1.8f;
    [Tooltip("目線からの上下オフセット（m）。負値で少し下方に配置")]
    public float verticalOffset = -0.25f;
    [Tooltip("追従の滑らかさ")]
    public float smoothSpeed = 4.0f;
    [Tooltip("この角度（度）以上カメラが横向いたときに追従を開始")]
    public float followAngleThreshold = 20.0f;
    [Tooltip("折りたたみ対象の操作パネル（任意）")]
    public GameObject collapsiblePanel;

    private Vector3 _targetForward = Vector3.forward;
    private bool _initialized = false;

    void LateUpdate()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        Vector3 camFwdH = cam.transform.forward;
        camFwdH.y = 0f;
        if (camFwdH.sqrMagnitude < 0.0001f) camFwdH = Vector3.forward;
        camFwdH.Normalize();

        if (!_initialized)
        {
            _targetForward = camFwdH;
            transform.position = cam.transform.position + _targetForward * distance + Vector3.up * verticalOffset;
            transform.rotation = Quaternion.LookRotation(_targetForward, Vector3.up);
            _initialized = true;
            return;
        }

        float angle = Vector3.Angle(_targetForward, camFwdH);
        if (angle > followAngleThreshold)
        {
            _targetForward = Vector3.Slerp(_targetForward, camFwdH, Time.deltaTime * smoothSpeed);
        }

        Vector3 desiredPos = cam.transform.position + _targetForward * distance + Vector3.up * verticalOffset;
        transform.position = Vector3.Lerp(transform.position, desiredPos, Time.deltaTime * smoothSpeed * 1.5f);

        Vector3 lookDir = transform.position - cam.transform.position;
        lookDir.y = 0f;
        if (lookDir.sqrMagnitude > 0.0001f)
        {
            Quaternion desiredRot = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, desiredRot, Time.deltaTime * smoothSpeed * 1.5f);
        }
    }

    public void ToggleControlPanel()
    {
        if (collapsiblePanel != null)
        {
            collapsiblePanel.SetActive(!collapsiblePanel.activeSelf);
        }
    }
}
