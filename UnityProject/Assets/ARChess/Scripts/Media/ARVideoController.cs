using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace ARChess.Media
{
    /// <summary>
    /// Controls embedded MP4 video playback rendered simultaneously to:
    /// 1) A floating 3D AR Holographic Screen beside the chessboard.
    /// 2) An interactive UI Video Modal (RawImage + Play/Pause/Restart/Close buttons).
    /// </summary>
    public class ARVideoController : MonoBehaviour
    {
        public VideoClip promoClip;

        private VideoPlayer _videoPlayer;
        private RenderTexture _renderTexture;
        private GameObject _arScreenRoot;
        private RawImage _uiVideoTarget;
        private bool _is3DScreenVisible = true;
        private bool _isUiModalOpen = false;

        public bool IsPlaying => _videoPlayer != null && _videoPlayer.isPlaying;
        public bool Is3DScreenVisible => _is3DScreenVisible;
        public float ProgressNormalized =>
            (_videoPlayer != null && _videoPlayer.length > 0.01)
                ? (float)(_videoPlayer.time / _videoPlayer.length)
                : 0f;

        public event Action<bool> OnPlayStateChanged;

        private void Awake()
        {
            _renderTexture = new RenderTexture(960, 540, 0, RenderTextureFormat.ARGB32);
            _renderTexture.Create();

            _videoPlayer = gameObject.GetComponent<VideoPlayer>();
            if (_videoPlayer == null) _videoPlayer = gameObject.AddComponent<VideoPlayer>();

            _videoPlayer.playOnAwake = false;
            _videoPlayer.isLooping = true;
            _videoPlayer.renderMode = VideoRenderMode.RenderTexture;
            _videoPlayer.targetTexture = _renderTexture;
            _videoPlayer.audioOutputMode = VideoAudioOutputMode.None;
            _videoPlayer.source = VideoSource.VideoClip;
            _videoPlayer.clip = promoClip;
            _videoPlayer.skipOnDrop = true;
            _videoPlayer.prepareCompleted += OnPrepared;
        }

        private void OnDestroy()
        {
            if (_videoPlayer != null)
            {
                _videoPlayer.prepareCompleted -= OnPrepared;
            }
            if (_renderTexture != null)
            {
                _renderTexture.Release();
                Destroy(_renderTexture);
            }
        }

        public void AttachUIOutput(RawImage uiTarget)
        {
            _uiVideoTarget = uiTarget;
            if (_uiVideoTarget != null)
            {
                _uiVideoTarget.texture = _renderTexture;
                _uiVideoTarget.color = Color.white;
            }
        }

        /// <summary>
        /// Creates a sleek 3D floating holographic video panel anchored beside the AR chessboard.
        /// </summary>
        public GameObject Build3DARVideoPanel(Transform boardAnchor)
        {
            if (_arScreenRoot != null) Destroy(_arScreenRoot);

            _arScreenRoot = new GameObject("AR_3D_VideoDisplay");
            _arScreenRoot.transform.SetParent(boardAnchor, false);
            // Position nicely behind/beside the board (board is ~0.26m wide)
            _arScreenRoot.transform.localPosition = new Vector3(0f, 0.085f, 0.168f);
            _arScreenRoot.transform.localRotation = Quaternion.Euler(14f, 0f, 0f);

            // Outer metallic gold-accented frame
            var frame = GameObject.CreatePrimitive(PrimitiveType.Cube);
            frame.name = "VideoFrame";
            frame.transform.SetParent(_arScreenRoot.transform, false);
            frame.transform.localScale = new Vector3(0.205f, 0.122f, 0.008f);
            Destroy(frame.GetComponent<Collider>());
            var frameMat = new Material(Shader.Find("Standard"));
            frameMat.color = new Color(0.08f, 0.10f, 0.15f);
            frameMat.SetFloat("_Metallic", 0.7f);
            frameMat.SetFloat("_Glossiness", 0.75f);
            frame.GetComponent<Renderer>().sharedMaterial = frameMat;

            // Golden top & bottom accent trim bars
            var goldMat = new Material(Shader.Find("Standard"));
            goldMat.color = new Color(0.86f, 0.68f, 0.28f);
            goldMat.SetFloat("_Metallic", 0.85f);
            goldMat.SetFloat("_Glossiness", 0.8f);

            foreach (float yOff in new[] { 0.062f, -0.062f })
            {
                var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bar.transform.SetParent(_arScreenRoot.transform, false);
                bar.transform.localPosition = new Vector3(0f, yOff, 0f);
                bar.transform.localScale = new Vector3(0.210f, 0.0045f, 0.010f);
                Destroy(bar.GetComponent<Collider>());
                bar.GetComponent<Renderer>().sharedMaterial = goldMat;
            }

            // Support pillar connecting down to board edge
            var stand = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            stand.name = "StandPillar";
            stand.transform.SetParent(_arScreenRoot.transform, false);
            stand.transform.localPosition = new Vector3(0f, -0.075f, 0.004f);
            stand.transform.localScale = new Vector3(0.014f, 0.022f, 0.014f);
            Destroy(stand.GetComponent<Collider>());
            stand.GetComponent<Renderer>().sharedMaterial = goldMat;

            // Video screen quad (Unlit/Texture so it renders bright & sharp in AR!)
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "VideoScreenQuad";
            quad.transform.SetParent(_arScreenRoot.transform, false);
            quad.transform.localPosition = new Vector3(0f, 0f, -0.0046f);
            quad.transform.localScale = new Vector3(0.192f, 0.108f, 1f);
            Destroy(quad.GetComponent<Collider>());

            Shader unlit = Shader.Find("Unlit/Texture");
            if (unlit == null) unlit = Shader.Find("Standard");
            var screenMat = new Material(unlit);
            screenMat.mainTexture = _renderTexture;
            quad.GetComponent<Renderer>().sharedMaterial = screenMat;

            // Backface quad so player on the Black side also sees the video cleanly!
            var backQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            backQuad.name = "VideoScreenQuadBack";
            backQuad.transform.SetParent(_arScreenRoot.transform, false);
            backQuad.transform.localPosition = new Vector3(0f, 0f, 0.0046f);
            backQuad.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            backQuad.transform.localScale = new Vector3(0.192f, 0.108f, 1f);
            Destroy(backQuad.GetComponent<Collider>());
            backQuad.GetComponent<Renderer>().sharedMaterial = screenMat;

            _arScreenRoot.SetActive(_is3DScreenVisible);
            EnsureVideoStarted();
            return _arScreenRoot;
        }

        public void EnsureVideoStarted()
        {
            if (_videoPlayer == null || _videoPlayer.clip == null) return;
            if (_videoPlayer.isPrepared)
            {
                if (!_videoPlayer.isPlaying)
                {
                    _videoPlayer.Play();
                    OnPlayStateChanged?.Invoke(true);
                }
            }
            else
            {
                _videoPlayer.Prepare();
            }
        }

        private void OnPrepared(VideoPlayer vp)
        {
            vp.Play();
            OnPlayStateChanged?.Invoke(true);
        }

        public void Set3DScreenVisible(bool visible)
        {
            _is3DScreenVisible = visible;
            if (_arScreenRoot != null)
            {
                _arScreenRoot.SetActive(visible);
            }
            if (visible) EnsureVideoStarted();
        }

        public void Toggle3DScreen()
        {
            Set3DScreenVisible(!_is3DScreenVisible);
        }

        public void SetUIModalOpen(bool open)
        {
            _isUiModalOpen = open;
            if (open) EnsureVideoStarted();
        }

        public void TogglePlayPause()
        {
            if (_videoPlayer == null || _videoPlayer.clip == null) return;
            if (_videoPlayer.isPlaying)
            {
                _videoPlayer.Pause();
                OnPlayStateChanged?.Invoke(false);
            }
            else
            {
                EnsureVideoStarted();
            }
        }

        public void RestartVideo()
        {
            if (_videoPlayer == null || _videoPlayer.clip == null) return;
            _videoPlayer.time = 0;
            EnsureVideoStarted();
        }
    }
}
