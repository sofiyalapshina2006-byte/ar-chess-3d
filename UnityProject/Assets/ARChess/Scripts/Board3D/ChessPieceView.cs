using UnityEngine;
using ARChess.Core;

namespace ARChess.Board3D
{
    public class ChessPieceView : MonoBehaviour
    {
        public ChessPiece pieceData;
        public BoardCoord coord;

        private Vector3 _baseLocalPos;
        private Vector3 _moveStartPos;
        private Vector3 _moveTargetPos;
        private float _moveTimer;
        private float _moveDuration = 0.28f;
        private bool _isMoving;
        private bool _isSelected;

        public void Setup(ChessPiece data, BoardCoord startCoord, Vector3 localPos)
        {
            pieceData = data;
            coord = startCoord;
            _baseLocalPos = localPos;
            _moveTargetPos = localPos;
            transform.localPosition = localPos;
            _isMoving = false;
            _isSelected = false;
        }

        public void MoveTo(BoardCoord targetCoord, Vector3 targetLocalPos, float duration = 0.28f)
        {
            coord = targetCoord;
            _moveStartPos = transform.localPosition;
            _moveTargetPos = targetLocalPos;
            _baseLocalPos = targetLocalPos;
            _moveDuration = Mathf.Max(0.08f, duration);
            _moveTimer = 0f;
            _isMoving = true;
            _isSelected = false;
        }

        public void SetSelected(bool selected)
        {
            _isSelected = selected;
            if (!selected && !_isMoving)
            {
                transform.localPosition = _baseLocalPos;
            }
        }

        private void Update()
        {
            if (_isMoving)
            {
                _moveTimer += Time.deltaTime;
                float t = Mathf.Clamp01(_moveTimer / _moveDuration);
                float smooth = t * t * (3f - 2f * t);
                Vector3 pos = Vector3.Lerp(_moveStartPos, _moveTargetPos, smooth);
                // Smooth parabolic arc jump so knights & sliding pieces look tactile in 3D AR
                pos.y += Mathf.Sin(t * Mathf.PI) * 0.022f;
                transform.localPosition = pos;

                if (t >= 1f)
                {
                    _isMoving = false;
                    transform.localPosition = _moveTargetPos;
                }
            }
            else if (_isSelected)
            {
                float hover = 0.008f + Mathf.Sin(Time.time * 6f) * 0.0025f;
                transform.localPosition = _baseLocalPos + new Vector3(0f, hover, 0f);
            }
        }
    }
}
