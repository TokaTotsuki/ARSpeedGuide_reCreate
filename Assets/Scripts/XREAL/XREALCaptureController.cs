using System;
using System.Collections;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Unity.XR.XREAL;

/// <summary>
/// XREAL One Pro + XREAL Eye 向けのアプリ内 MR 録画・スクリーンショット撮影コントローラ。
/// XREAL SDK 3.1.0 の XREALVideoCapture / XREALPhotoCapture (BlendMode.Blend) を使用し、
/// 現実カメラ映像と Unity AR 映像（UFO・経路・HUD）を合成して Beam Pro のギャラリーへ保存する。
/// </summary>
public class XREALCaptureController : MonoBehaviour
{
    [Header("Capture Settings")]
    [Tooltip("Blend: 現実(XREAL Eye)+AR合成 / VirtualOnly: ARのみ / CameraOnly: 現実のみ")]
    public BlendMode blendMode = BlendMode.Blend;
    public CaptureSide captureSide = CaptureSide.Single;

    [Header("UI References")]
    public Button recordButton;
    public TMP_Text recordButtonLabel;
    public Button photoButton;
    public TMP_Text statusText;

    private XREALVideoCapture _videoCapture;
    private XREALPhotoCapture _photoCapture;
    private Resolution _photoResolution;
    private bool _isRecordingBusy = false;
    private bool _isPhotoBusy = false;
    private string _currentVideoPath;

#if UNITY_ANDROID && !UNITY_EDITOR
    private NativeGalleryDataProvider _galleryProvider;
#else
    private MockGalleryDataProvider _galleryProvider;
#endif

    void Start()
    {
        if (recordButton != null)
        {
            recordButton.onClick.RemoveListener(ToggleVideoRecording);
            recordButton.onClick.AddListener(ToggleVideoRecording);
            if (recordButtonLabel == null)
                recordButtonLabel = recordButton.GetComponentInChildren<TMP_Text>();
        }
        if (photoButton != null)
        {
            photoButton.onClick.RemoveListener(TakePhoto);
            photoButton.onClick.AddListener(TakePhoto);
        }
        UpdateRecordButtonUI();
    }

    void OnDestroy()
    {
        try
        {
            _videoCapture?.Dispose();
            _videoCapture = null;
            _photoCapture?.Dispose();
            _photoCapture = null;
        }
        catch { }
    }

    // ─────────────────────────────────────────────
    // MR 動画録画
    // ─────────────────────────────────────────────

    public void ToggleVideoRecording()
    {
        if (_isPhotoBusy || _isRecordingBusy) return;

        if (_videoCapture != null && _videoCapture.IsRecording)
        {
            StopVideoRecording();
        }
        else
        {
            StartVideoRecording();
        }
    }

    private void StartVideoRecording()
    {
        _isRecordingBusy = true;
        SetStatus("MR録画を準備中…");

        if (_videoCapture == null)
        {
            XREALVideoCaptureUtility.CreateAsync(false, videoCapture =>
            {
                if (videoCapture == null)
                {
                    _isRecordingBusy = false;
                    SetStatus("録画初期化に失敗しました（XREAL Eye 接続を確認）");
                    return;
                }
                _videoCapture = videoCapture;
                BeginVideoMode();
            });
        }
        else
        {
            BeginVideoMode();
        }
    }

    private void BeginVideoMode()
    {
        var resolutions = XREALVideoCaptureUtility.SupportedResolutions?
            .OrderByDescending(r => r.width * r.height).ToList();
        Resolution res = (resolutions != null && resolutions.Count > 1)
            ? resolutions[1] // Middle 解像度（負荷と画質のバランス重視）
            : (resolutions != null && resolutions.Count > 0 ? resolutions[0] : new Resolution { width = 1280, height = 720 });

        var param = new CameraParameters
        {
            cameraType = Unity.XR.XREAL.CameraType.RGB,
            hologramOpacity = 0.0f,
            frameRate = NativeConstants.RECORD_FPS_DEFAULT,
            cameraResolutionWidth = res.width,
            cameraResolutionHeight = res.height,
            pixelFormat = CapturePixelFormat.PNG,
            blendMode = blendMode,
            audioState = AudioState.None, // マイク権限不要で安定動作
            captureSide = captureSide,
            backgroundColor = Color.black
        };

        _videoCapture.StartVideoModeAsync(param, result =>
        {
            if (!result.success)
            {
                _isRecordingBusy = false;
                SetStatus("録画モード開始に失敗しました");
                DisposeVideoCapture();
                return;
            }

            string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            _currentVideoPath = Path.Combine(Application.persistentDataPath, $"OnTimeWalker_{ts}.mp4");
            _videoCapture.StartRecordingAsync(_currentVideoPath, recResult =>
            {
                _isRecordingBusy = false;
                if (!recResult.success)
                {
                    SetStatus("録画開始に失敗しました");
                    DisposeVideoCapture();
                    return;
                }
                UpdateRecordButtonUI();
                SetStatus("● MR録画中…（もう一度「録画停止」で保存）");
            });
        }, true);
    }

    private void StopVideoRecording()
    {
        if (_videoCapture == null || !_videoCapture.IsRecording) return;
        _isRecordingBusy = true;
        SetStatus("録画を保存中…");

        _videoCapture.StopRecordingAsync(result =>
        {
            _videoCapture.StopVideoModeAsync(stopResult =>
            {
                string savedPath = _currentVideoPath;
                try
                {
                    var encoder = _videoCapture.GetContext().GetEncoder() as VideoEncoder;
                    if (encoder != null && !string.IsNullOrEmpty(encoder.EncodeConfig.outPutPath))
                        savedPath = encoder.EncodeConfig.outPutPath;
                }
                catch { }

                DisposeVideoCapture();
                _isRecordingBusy = false;
                UpdateRecordButtonUI();

                if (!string.IsNullOrEmpty(savedPath))
                {
                    string displayName = $"OnTimeWalker_{DateTime.Now:yyyyMMdd_HHmmss}.mp4";
                    StartCoroutine(InsertVideoDelayed(savedPath, displayName));
                }
                else
                {
                    SetStatus("録画を終了しました");
                }
            });
        });
    }

    private IEnumerator InsertVideoDelayed(string filePath, string displayName)
    {
        yield return new WaitForSeconds(0.15f);
        try
        {
            EnsureGalleryProvider();
            _galleryProvider.InsertVideo(filePath, displayName, "OnTimeWalker");
            SetStatus($"録画をギャラリーへ保存しました\n({displayName})");
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[XREALCapture] InsertVideo error: {ex.Message}");
            SetStatus($"録画保存完了: {Path.GetFileName(filePath)}");
        }
    }

    private void DisposeVideoCapture()
    {
        if (_videoCapture != null)
        {
            _videoCapture.Dispose();
            _videoCapture = null;
        }
    }

    // ─────────────────────────────────────────────
    // MR スクリーンショット撮影
    // ─────────────────────────────────────────────

    public void TakePhoto()
    {
        if (_isPhotoBusy || _isRecordingBusy) return;
        if (_videoCapture != null && _videoCapture.IsRecording)
        {
            SetStatus("録画中は静止画撮影できません（録画停止後に撮影してください）");
            return;
        }

        _isPhotoBusy = true;
        SetStatus("MRスクリーンショット撮影中…");

        XREALPhotoCapture.CreateAsync(false, captureObj =>
        {
            if (captureObj == null)
            {
                _isPhotoBusy = false;
                SetStatus("撮影初期化に失敗しました（XREAL Eye 接続を確認）");
                return;
            }

            _photoCapture = captureObj;
            var resolutions = XREALPhotoCapture.SupportedResolutions?
                .OrderByDescending(r => r.width * r.height).ToList();
            _photoResolution = (resolutions != null && resolutions.Count > 0)
                ? resolutions[0]
                : new Resolution { width = 1280, height = 720 };

            var param = new CameraParameters
            {
                cameraType = Unity.XR.XREAL.CameraType.RGB,
                hologramOpacity = 0.0f,
                frameRate = NativeConstants.RECORD_FPS_DEFAULT,
                cameraResolutionWidth = _photoResolution.width,
                cameraResolutionHeight = _photoResolution.height,
                pixelFormat = CapturePixelFormat.PNG,
                blendMode = blendMode,
                audioState = AudioState.None,
                captureSide = captureSide,
                backgroundColor = Color.black
            };

            _photoCapture.StartPhotoModeAsync(param, startRes =>
            {
                if (!startRes.success)
                {
                    SetStatus("撮影モード開始に失敗しました");
                    ClosePhotoCapture();
                    return;
                }

                _photoCapture.TakePhotoAsync((photoRes, frame) =>
                {
                    if (photoRes.success && frame != null && frame.TextureData != null)
                    {
                        SavePhotoBytes(frame.TextureData);
                    }
                    else
                    {
                        SetStatus("スクリーンショット撮影に失敗しました");
                    }
                    ClosePhotoCapture();
                });
            }, true);
        });
    }

    private void SavePhotoBytes(byte[] pngBytes)
    {
        string filename = $"OnTimeWalker_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        try
        {
            string dir = Path.Combine(Application.persistentDataPath, "XrealShots");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, filename), pngBytes);

            EnsureGalleryProvider();
            _galleryProvider.InsertImage(pngBytes, filename, "OnTimeWalker");
            SetStatus($"撮影完了！ギャラリーへ保存しました\n({filename})");
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[XREALCapture] SavePhoto error: {ex.Message}");
            SetStatus($"撮影保存完了: {filename}");
        }
    }

    private void ClosePhotoCapture()
    {
        if (_photoCapture == null)
        {
            _isPhotoBusy = false;
            return;
        }
        _photoCapture.StopPhotoModeAsync(_ =>
        {
            _photoCapture?.Dispose();
            _photoCapture = null;
            _isPhotoBusy = false;
        });
    }

    private void EnsureGalleryProvider()
    {
        if (_galleryProvider == null)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _galleryProvider = new NativeGalleryDataProvider();
#else
            _galleryProvider = new MockGalleryDataProvider();
#endif
        }
    }

    private void UpdateRecordButtonUI()
    {
        if (recordButtonLabel == null) return;
        bool rec = (_videoCapture != null && _videoCapture.IsRecording);
        recordButtonLabel.text = rec ? "■ 録画停止" : "● MR録画";
    }

    private void SetStatus(string msg)
    {
        if (statusText != null) statusText.text = msg;
        Debug.Log($"[XREALCapture] {msg}");
    }
}
