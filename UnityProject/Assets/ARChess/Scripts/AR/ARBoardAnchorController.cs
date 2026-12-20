using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

namespace ARChess.AR
{
    /// <summary>
    /// Universal Cross-Platform AR Camera & Marker Anchor Controller.
    /// Uses native Unity WebCamTexture + pure-C# FiducialMarkerDetector (ZERO ARCore / ARKit / Google Play Services!).
    /// Works on ALL Android 6.0+ phones (including old/budget/Huawei/Xiaomi devices) AND all iPhones.
    /// </summary>
    public class ARBoardAnchorController : MonoBehaviour
    {
        public Camera arCamera;
        public float markerPhysicalSizeMeters = 0.15f;

        public Transform BoardAnchor { get; private set; }
        public bool IsBoardVisible { get; private set; }
        public bool IsMarkerTracked { get; private set; }
        public bool IsBoardLocked { get; private set; }
        public bool IsDemoPlacementActive { get; private set; }
        public bool IsCameraRunning => _webCam != null && _webCam.isPlaying;

        public event Action<bool, string> OnTrackingStateChanged;

        private WebCamTexture _webCam;
        private RawImage _cameraBackgroundImage;
        private RectTransform _cameraBgRect;
        private Color32[] _pixelBuffer;
        private FiducialMarkerDetector _detector;

        private Vector3 _targetPos;
        private Quaternion _targetRot = Quaternion.identity;
        private bool _hasTargetPose;
        private float _lastSeenTime = -10f;
        private int _frameCounter = 0;

        private float _lastRawDisplayW = 1080f;
        private float _lastRawDisplayH = 1920f;

        private const float MarkerPersistSeconds = 2.2f;

        private void Awake()
        {
            var anchorGo = new GameObject("AR_ChessBoard_Anchor");
            BoardAnchor = anchorGo.transform;
            BoardAnchor.position = new Vector3(0f, -0.05f, 0.48f);
            BoardAnchor.rotation = Quaternion.Euler(-28f, 0f, 0f);
            BoardAnchor.gameObject.SetActive(false);

            _detector = new FiducialMarkerDetector(120, 160);
        }

        private void Start()
        {
            if (arCamera == null) arCamera = Camera.main;
            BuildCameraBackgroundCanvas();
            StartCoroutine(InitCameraWithPermissionRoutine());
        }

        private void OnDestroy()
        {
            if (_webCam != null)
            {
                if (_webCam.isPlaying) _webCam.Stop();
                Destroy(_webCam);
                _webCam = null;
            }
        }

        private void BuildCameraBackgroundCanvas()
        {
            if (arCamera == null) return;

            var bgCanvasGo = new GameObject("AR_CameraBackgroundCanvas");
            var bgCanvas = bgCanvasGo.AddComponent<Canvas>();
            bgCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            bgCanvas.worldCamera = arCamera;
            bgCanvas.planeDistance = 24f;
            bgCanvas.sortingOrder = -100;

            var imgGo = new GameObject("CameraFeedRawImage", typeof(RectTransform), typeof(RawImage));
            imgGo.transform.SetParent(bgCanvasGo.transform, false);
            _cameraBackgroundImage = imgGo.GetComponent<RawImage>();
            _cameraBackgroundImage.color = new Color(0.06f, 0.08f, 0.12f, 1f);
            _cameraBackgroundImage.raycastTarget = false;

            _cameraBgRect = imgGo.GetComponent<RectTransform>();
            _cameraBgRect.anchorMin = new Vector2(0.5f, 0.5f);
            _cameraBgRect.anchorMax = new Vector2(0.5f, 0.5f);
            _cameraBgRect.pivot = new Vector2(0.5f, 0.5f);
            _cameraBgRect.anchoredPosition = Vector2.zero;
        }

        private IEnumerator InitCameraWithPermissionRoutine()
        {
            yield return null;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
            {
                Permission.RequestUserPermission(Permission.Camera);
                float waitStart = Time.realtimeSinceStartup;
                while (!Permission.HasUserAuthorizedPermission(Permission.Camera) &&
                       Time.realtimeSinceStartup - waitStart < 15f)
                {
                    yield return new WaitForSeconds(0.25f);
                }
            }

            if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
            {
                OnTrackingStateChanged?.Invoke(IsBoardVisible, "Нет доступа к камере — нажмите «Без метки»");
                yield break;
            }
#elif UNITY_IOS && !UNITY_EDITOR
            yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
            if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
            {
                OnTrackingStateChanged?.Invoke(IsBoardVisible, "Нет доступа к камере — нажмите «Без метки»");
                yield break;
            }
#endif
            StartRearCamera();
        }

        private void StartRearCamera()
        {
            WebCamDevice[] devices = WebCamTexture.devices;
            if (devices == null || devices.Length == 0)
            {
                OnTrackingStateChanged?.Invoke(IsBoardVisible, "Камера не найдена — нажмите «Без метки»");
                return;
            }

            string selectedName = devices[0].name;
            for (int i = 0; i < devices.Length; i++)
            {
                if (!devices[i].isFrontFacing)
                {
                    selectedName = devices[i].name;
                    break;
                }
            }

            // 640x480 @ 30fps is super fast and rock-solid even on 2016 Android phones!
            _webCam = new WebCamTexture(selectedName, 640, 480, 30);
            _webCam.Play();

            if (_cameraBackgroundImage != null)
            {
                _cameraBackgroundImage.texture = _webCam;
                _cameraBackgroundImage.color = Color.white;
            }
        }

        private void Update()
        {
            UpdateCameraBackgroundLayout();

            if (!IsDemoPlacementActive && !IsBoardLocked && _webCam != null && _webCam.isPlaying && _webCam.width > 16)
            {
                _frameCounter++;
                // Run vision tracker at ~15-20 Hz (every 2 frames) for silky smooth FPS on old phones
                if (_webCam.didUpdateThisFrame || (_frameCounter % 2 == 0))
                {
                    ProcessCameraFrame();
                }

                // Hide board only if marker has been lost for more than MarkerPersistSeconds
                if (IsBoardVisible && (Time.time - _lastSeenTime) > MarkerPersistSeconds)
                {
                    IsMarkerTracked = false;
                    IsBoardVisible = false;
                    _hasTargetPose = false;
                    BoardAnchor.gameObject.SetActive(false);
                    OnTrackingStateChanged?.Invoke(false, "Наведите на маркер");
                }
            }

            // Smooth pose interpolation so 3D chessboard never jitters
            if (IsBoardVisible && _hasTargetPose && !IsBoardLocked && !IsDemoPlacementActive)
            {
                float lerp = 1f - Mathf.Exp(-9f * Time.deltaTime);
                BoardAnchor.position = Vector3.Lerp(BoardAnchor.position, _targetPos, lerp);
                BoardAnchor.rotation = Quaternion.Slerp(BoardAnchor.rotation, _targetRot, lerp);
            }
        }

        private void UpdateCameraBackgroundLayout()
        {
            if (_webCam == null || _cameraBgRect == null || _webCam.width <= 16 || _webCam.height <= 16) return;

            var parentRt = _cameraBgRect.parent as RectTransform;
            if (parentRt == null) return;

            float screenW = parentRt.rect.width;
            float screenH = parentRt.rect.height;
            if (screenW <= 1f || screenH <= 1f) return;

            int rotAngle = _webCam.videoRotationAngle;
            bool rotated90 = (rotAngle == 90 || rotAngle == 270);

            float camAspect = (float)_webCam.width / _webCam.height;
            float targetW = rotated90 ? screenH : screenW;
            float targetH = rotated90 ? screenW : screenH;

            // Aspect-Fill so live camera covers 100% of screen with ZERO distortion
            float rawW, rawH;
            if (targetW / targetH > camAspect)
            {
                rawW = targetW;
                rawH = targetW / camAspect;
            }
            else
            {
                rawH = targetH;
                rawW = targetH * camAspect;
            }

            _cameraBgRect.sizeDelta = new Vector2(rawW, rawH);
            _cameraBgRect.localEulerAngles = new Vector3(0f, 0f, -rotAngle);

            float scaleY = _webCam.videoVerticallyMirrored ? -1f : 1f;
            _cameraBgRect.localScale = new Vector3(1f, scaleY, 1f);

            _lastRawDisplayW = rawW;
            _lastRawDisplayH = rawH;
        }

        private void ProcessCameraFrame()
        {
            if (arCamera == null || _detector == null) return;

            int texW = _webCam.width;
            int texH = _webCam.height;
            int needed = texW * texH;
            if (_pixelBuffer == null || _pixelBuffer.Length != needed)
            {
                _pixelBuffer = new Color32[needed];
            }

            _webCam.GetPixels32(_pixelBuffer);

            var parentRt = _cameraBgRect != null ? _cameraBgRect.parent as RectTransform : null;
            float screenW = parentRt != null && parentRt.rect.width > 1f ? parentRt.rect.width : Screen.width;
            float screenH = parentRt != null && parentRt.rect.height > 1f ? parentRt.rect.height : Screen.height;

            // Keep detection buffer proportional to screen aspect (~120x160 in portrait, ~160x120 in landscape)
            int bufW = screenW >= screenH ? 160 : 120;
            int bufH = Mathf.Clamp(Mathf.RoundToInt(bufW * (screenH / Mathf.Max(1f, screenW))), 96, 180);
            _detector.Resize(bufW, bufH);

            _detector.FillGrayscaleFromWebCam(
                _pixelBuffer,
                texW,
                texH,
                _webCam.videoRotationAngle,
                _webCam.videoVerticallyMirrored,
                screenW,
                screenH,
                _lastRawDisplayW,
                _lastRawDisplayH
            );

            if (_detector.TryDetectAndEstimatePose(
                    arCamera,
                    markerPhysicalSizeMeters,
                    out Vector3 worldPos,
                    out Quaternion worldRot,
                    out _))
            {
                _lastSeenTime = Time.time;
                _targetPos = worldPos;
                _targetRot = worldRot;

                if (!_hasTargetPose)
                {
                    BoardAnchor.position = worldPos;
                    BoardAnchor.rotation = worldRot;
                    _hasTargetPose = true;
                }

                if (!IsBoardVisible || !IsMarkerTracked)
                {
                    IsMarkerTracked = true;
                    IsBoardVisible = true;
                    BoardAnchor.gameObject.SetActive(true);
                    OnTrackingStateChanged?.Invoke(true, "Маркер найден");
                }
            }
        }

        public void ToggleLockBoard()
        {
            if (!IsBoardVisible)
            {
                ToggleDemoPlacement();
                return;
            }
            IsBoardLocked = !IsBoardLocked;
            OnTrackingStateChanged?.Invoke(true, IsBoardLocked ? "Доска закреплена" : "Слежение за маркером");
        }

        public void ToggleDemoPlacement()
        {
            IsDemoPlacementActive = !IsDemoPlacementActive;

            if (IsDemoPlacementActive)
            {
                Camera cam = arCamera != null ? arCamera : Camera.main;
                if (cam != null)
                {
                    // Place board cleanly in front of camera tilted ergonomically toward player!
                    BoardAnchor.position = cam.transform.position + cam.transform.forward * 0.46f + cam.transform.up * -0.05f;
                    BoardAnchor.rotation = cam.transform.rotation * Quaternion.Euler(-48f, 0f, 0f);
                }
                else
                {
                    BoardAnchor.position = new Vector3(0f, -0.05f, 0.46f);
                    BoardAnchor.rotation = Quaternion.Euler(-48f, 0f, 0f);
                }

                IsBoardVisible = true;
                IsBoardLocked = true;
                BoardAnchor.gameObject.SetActive(true);
                OnTrackingStateChanged?.Invoke(true, "Режим без метки");
            }
            else
            {
                IsBoardLocked = false;
                IsMarkerTracked = false;
                IsBoardVisible = false;
                _hasTargetPose = false;
                BoardAnchor.gameObject.SetActive(false);
                OnTrackingStateChanged?.Invoke(false, "Наведите на маркер");
            }
        }
    }
}
