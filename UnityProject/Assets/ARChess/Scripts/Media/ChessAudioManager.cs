using UnityEngine;

namespace ARChess.Media
{
    public class ChessAudioManager : MonoBehaviour
    {
        public AudioClip moveClip;
        public AudioClip captureClip;
        public AudioClip selectClip;
        public AudioClip checkClip;
        public AudioClip victoryClip;

        private AudioSource _source;

        private void Awake()
        {
            _source = gameObject.GetComponent<AudioSource>();
            if (_source == null) _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0f;
            _source.volume = 0.85f;
        }

        public void PlayMove() => Play(moveClip, 0.9f);
        public void PlayCapture() => Play(captureClip, 1.0f);
        public void PlaySelect() => Play(selectClip, 0.65f);
        public void PlayCheck() => Play(checkClip, 0.95f);
        public void PlayVictory() => Play(victoryClip, 1.0f);

        private void Play(AudioClip clip, float volume)
        {
            if (clip != null && _source != null)
            {
                _source.PlayOneShot(clip, volume);
            }
        }
    }
}
