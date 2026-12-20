using UnityEngine;
using ARChess.Core;

namespace ARChess.Board3D
{
    public enum TileHighlightState
    {
        Normal = 0,
        Selected = 1,
        LegalMove = 2,
        LegalCapture = 3,
        LastMove = 4,
        KingInCheck = 5
    }

    public class ChessTileView : MonoBehaviour
    {
        public BoardCoord coord;
        public bool isDarkSquare;

        private Renderer _tileRenderer;
        private Material _baseMaterial;
        private GameObject _highlightOverlay;
        private Renderer _overlayRenderer;
        private Material _overlayMat;

        public void Initialize(BoardCoord coord, bool isDark, Material baseMat, float tileSize)
        {
            this.coord = coord;
            this.isDarkSquare = isDark;
            _baseMaterial = baseMat;
            _tileRenderer = GetComponent<Renderer>();
            if (_tileRenderer != null) _tileRenderer.sharedMaterial = baseMat;

            // Create crisp highlight marker quad sitting cleanly above the tile top
            _highlightOverlay = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _highlightOverlay.name = "Highlight";
            _highlightOverlay.transform.SetParent(transform, false);
            _highlightOverlay.transform.localPosition = new Vector3(0f, 0.58f, 0f);
            _highlightOverlay.transform.localScale = new Vector3(0.88f, 0.10f, 0.88f);
            Destroy(_highlightOverlay.GetComponent<Collider>());

            _overlayRenderer = _highlightOverlay.GetComponent<Renderer>();
            Shader shader = Shader.Find("Standard");
            _overlayMat = new Material(shader);
            _overlayMat.EnableKeyword("_EMISSION");
            _overlayMat.SetFloat("_Glossiness", 0.65f);
            _overlayRenderer.sharedMaterial = _overlayMat;
            _highlightOverlay.SetActive(false);
        }

        public void SetHighlight(TileHighlightState state)
        {
            if (_highlightOverlay == null || _overlayMat == null) return;

            if (state == TileHighlightState.Normal)
            {
                _highlightOverlay.SetActive(false);
                return;
            }

            _highlightOverlay.SetActive(true);
            switch (state)
            {
                case TileHighlightState.Selected:
                    _highlightOverlay.transform.localScale = new Vector3(0.92f, 0.18f, 0.92f);
                    ApplyOverlayColor(new Color(0.95f, 0.78f, 0.22f), 0.7f);
                    break;
                case TileHighlightState.LegalMove:
                    _highlightOverlay.transform.localScale = new Vector3(0.42f, 0.22f, 0.42f);
                    ApplyOverlayColor(new Color(0.18f, 0.86f, 0.52f), 0.8f);
                    break;
                case TileHighlightState.LegalCapture:
                    _highlightOverlay.transform.localScale = new Vector3(0.92f, 0.22f, 0.92f);
                    ApplyOverlayColor(new Color(0.95f, 0.22f, 0.22f), 0.85f);
                    break;
                case TileHighlightState.LastMove:
                    _highlightOverlay.transform.localScale = new Vector3(0.94f, 0.10f, 0.94f);
                    ApplyOverlayColor(new Color(0.32f, 0.62f, 0.95f), 0.35f);
                    break;
                case TileHighlightState.KingInCheck:
                    _highlightOverlay.transform.localScale = new Vector3(0.96f, 0.24f, 0.96f);
                    ApplyOverlayColor(new Color(1.0f, 0.12f, 0.12f), 1.1f);
                    break;
            }
        }

        private void ApplyOverlayColor(Color color, float emission)
        {
            _overlayMat.color = color;
            _overlayMat.SetColor("_EmissionColor", color * emission);
        }
    }
}
