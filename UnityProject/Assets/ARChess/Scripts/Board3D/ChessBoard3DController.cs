using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using ARChess.Core;

namespace ARChess.Board3D
{
    public class ChessBoard3DController : MonoBehaviour
    {
        public const float TileSize = 0.030f; // 8 * 0.03 = 0.24m playable area
        public const float BoardTopY = 0.0130f; // Pieces sit cleanly above tile tops (0.0122f) — zero Z-fighting!

        [Header("Sculpted 3D Chess Piece Meshes")]
        public Mesh pawnMesh;
        public Mesh rookMesh;
        public Mesh knightMesh;
        public Mesh bishopMesh;
        public Mesh queenMesh;
        public Mesh kingMesh;

        [Header("Shader Variant Keep-Alive Materials")]
        public Material[] preloadedMaterials;

        public event Action<BoardCoord> OnSquareTapped;

        private Transform _boardRoot;
        private Transform _piecesContainer;
        private Transform _turnCrown;
        private Renderer _turnCrownRenderer;
        private ParticleSystem _captureParticles;

        private readonly ChessTileView[,] _tiles = new ChessTileView[8, 8];
        private readonly ChessPieceView[,] _pieceViews = new ChessPieceView[8, 8];

        private Material _lightTileMat;
        private Material _darkTileMat;
        private Material _whitePieceMat;
        private Material _blackPieceMat;
        private Material _frameWoodMat;
        private Material _goldTrimMat;

        private bool _isBuilt;
        private bool _showHints = true;
        private PieceColor _orientedForColor = PieceColor.White;

        public Transform BoardRoot => _boardRoot;

        public void BuildBoardIfNeeded(Transform parentAnchor)
        {
            if (_isBuilt) return;

            CreateMaterials();

            var rootGo = new GameObject("ChessBoard3D_Root");
            rootGo.transform.SetParent(parentAnchor, false);
            rootGo.transform.localPosition = Vector3.zero;
            rootGo.transform.localRotation = Quaternion.identity;
            _boardRoot = rootGo.transform;

            // 1. Sculpted mahogany base slab (y: 0.000 -> 0.0080)
            var baseSlab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            baseSlab.name = "BoardBase";
            baseSlab.transform.SetParent(_boardRoot, false);
            baseSlab.transform.localPosition = new Vector3(0f, 0.0040f, 0f);
            baseSlab.transform.localScale = new Vector3(0.280f, 0.0080f, 0.280f);
            Destroy(baseSlab.GetComponent<Collider>());
            baseSlab.GetComponent<Renderer>().sharedMaterial = _frameWoodMat;

            // 2. Gleaming gold trim inlay frame around the 8x8 grid
            float borderOffset = 0.1235f;
            float borderLen = 0.252f;
            CreateGoldBar(_boardRoot, new Vector3(0f, 0.0096f, borderOffset), new Vector3(borderLen, 0.0026f, 0.005f));
            CreateGoldBar(_boardRoot, new Vector3(0f, 0.0096f, -borderOffset), new Vector3(borderLen, 0.0026f, 0.005f));
            CreateGoldBar(_boardRoot, new Vector3(borderOffset, 0.0096f, 0f), new Vector3(0.005f, 0.0026f, borderLen));
            CreateGoldBar(_boardRoot, new Vector3(-borderOffset, 0.0096f, 0f), new Vector3(0.005f, 0.0026f, borderLen));

            // 3. 64 Individual 3D Chess Tiles (y: 0.0084 -> 0.0122)
            var tilesParent = new GameObject("Tiles").transform;
            tilesParent.SetParent(_boardRoot, false);

            for (int r = 0; r < 8; r++)
            {
                for (int f = 0; f < 8; f++)
                {
                    bool isDark = (f + r) % 2 == 0; // a1 (0,0) is dark in standard chess!
                    var tileGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    tileGo.name = $"Tile_{(char)('a' + f)}{r + 1}";
                    tileGo.transform.SetParent(tilesParent, false);
                    tileGo.transform.localPosition = SquareToLocalPos(new BoardCoord(f, r), 0.0103f);
                    tileGo.transform.localScale = new Vector3(TileSize * 0.99f, 0.0038f, TileSize * 0.99f);

                    var view = tileGo.AddComponent<ChessTileView>();
                    view.Initialize(new BoardCoord(f, r), isDark, isDark ? _darkTileMat : _lightTileMat, TileSize);
                    _tiles[f, r] = view;
                }
            }

            // 4. Container for 3D Pieces
            _piecesContainer = new GameObject("Pieces3D").transform;
            _piecesContainer.SetParent(_boardRoot, false);

            // 5. Floating 3D Turn Crown Indicator above the side of the board
            BuildFloatingTurnIndicator();

            // 6. Particle burst for captures
            BuildCaptureParticles();

            _isBuilt = true;
        }

        private void CreateGoldBar(Transform parent, Vector3 pos, Vector3 scale)
        {
            var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.name = "GoldTrim";
            bar.transform.SetParent(parent, false);
            bar.transform.localPosition = pos;
            bar.transform.localScale = scale;
            Destroy(bar.GetComponent<Collider>());
            bar.GetComponent<Renderer>().sharedMaterial = _goldTrimMat;
        }

        private void BuildFloatingTurnIndicator()
        {
            var holder = new GameObject("TurnIndicator3D");
            holder.transform.SetParent(_boardRoot, false);
            holder.transform.localPosition = new Vector3(-0.16f, 0.055f, 0f);

            var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            orb.name = "TurnOrb";
            orb.transform.SetParent(holder.transform, false);
            orb.transform.localScale = new Vector3(0.020f, 0.020f, 0.020f);
            Destroy(orb.GetComponent<Collider>());

            _turnCrown = holder.transform;
            _turnCrownRenderer = orb.GetComponent<Renderer>();
            var mat = new Material(Shader.Find("Standard"));
            mat.EnableKeyword("_EMISSION");
            mat.SetFloat("_Metallic", 0.5f);
            mat.SetFloat("_Glossiness", 0.85f);
            _turnCrownRenderer.sharedMaterial = mat;

            // Orbiting ring around indicator
            var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.transform.SetParent(holder.transform, false);
            ring.transform.localScale = new Vector3(0.032f, 0.0018f, 0.032f);
            ring.transform.localRotation = Quaternion.Euler(25f, 0f, 15f);
            Destroy(ring.GetComponent<Collider>());
            ring.GetComponent<Renderer>().sharedMaterial = _goldTrimMat;
        }

        private void BuildCaptureParticles()
        {
            var go = new GameObject("CaptureBurstFX");
            go.transform.SetParent(_boardRoot, false);
            _captureParticles = go.AddComponent<ParticleSystem>();

            var main = _captureParticles.main;
            main.playOnAwake = false;
            main.duration = 0.45f;
            main.loop = false;
            main.startLifetime = 0.45f;
            main.startSpeed = 0.14f;
            main.startSize = 0.008f;
            main.startColor = new Color(1f, 0.82f, 0.28f, 1f);
            main.gravityModifier = 0.25f;
            main.maxParticles = 40;

            var emission = _captureParticles.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 22) });

            var shape = _captureParticles.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.008f;

            var psRenderer = go.GetComponent<ParticleSystemRenderer>();
            var pMat = new Material(Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Standard"));
            pMat.color = new Color(1f, 0.84f, 0.30f);
            psRenderer.sharedMaterial = pMat;
        }

        private void CreateMaterials()
        {
            Shader std = Shader.Find("Standard");

            _lightTileMat = new Material(std);
            _lightTileMat.color = new Color(0.93f, 0.89f, 0.81f);
            _lightTileMat.SetFloat("_Metallic", 0.05f);
            _lightTileMat.SetFloat("_Glossiness", 0.65f);

            _darkTileMat = new Material(std);
            _darkTileMat.color = new Color(0.18f, 0.22f, 0.29f);
            _darkTileMat.SetFloat("_Metallic", 0.15f);
            _darkTileMat.SetFloat("_Glossiness", 0.72f);

            _whitePieceMat = new Material(std);
            _whitePieceMat.color = new Color(0.97f, 0.94f, 0.86f);
            _whitePieceMat.SetFloat("_Metallic", 0.12f);
            _whitePieceMat.SetFloat("_Glossiness", 0.78f);

            _blackPieceMat = new Material(std);
            _blackPieceMat.color = new Color(0.14f, 0.15f, 0.19f);
            _blackPieceMat.SetFloat("_Metallic", 0.45f);
            _blackPieceMat.SetFloat("_Glossiness", 0.82f);

            _frameWoodMat = new Material(std);
            _frameWoodMat.color = new Color(0.24f, 0.14f, 0.09f);
            _frameWoodMat.SetFloat("_Metallic", 0.08f);
            _frameWoodMat.SetFloat("_Glossiness", 0.55f);

            _goldTrimMat = new Material(std);
            _goldTrimMat.color = new Color(0.86f, 0.68f, 0.26f);
            _goldTrimMat.SetFloat("_Metallic", 0.88f);
            _goldTrimMat.SetFloat("_Glossiness", 0.82f);
        }

        public void SetOrientationForPlayer(PieceColor playerColor)
        {
            _orientedForColor = playerColor;
            if (_boardRoot != null)
            {
                float yaw = playerColor == PieceColor.Black ? 180f : 0f;
                _boardRoot.localRotation = Quaternion.Euler(0f, yaw, 0f);
            }
        }

        public void ToggleOrientation()
        {
            SetOrientationForPlayer(_orientedForColor == PieceColor.White ? PieceColor.Black : PieceColor.White);
        }

        public void SetHintsEnabled(bool enabled)
        {
            _showHints = enabled;
        }

        public Vector3 SquareToLocalPos(BoardCoord c, float y = BoardTopY)
        {
            float x = (c.file - 3.5f) * TileSize;
            float z = (c.rank - 3.5f) * TileSize;
            return new Vector3(x, y, z);
        }

        public void SyncFullBoard(ChessEngine engine, bool animateLastMove = true)
        {
            if (!_isBuilt || engine == null) return;

            UpdateTurnIndicatorColor(engine.CurrentTurn);

            // Check if we can smoothly animate the last move instead of destroying everything
            bool animated = false;
            if (animateLastMove && engine.LastMoveFrom.IsValid && engine.LastMoveTo.IsValid)
            {
                var movingView = _pieceViews[engine.LastMoveFrom.file, engine.LastMoveFrom.rank];
                var engineDestPiece = engine.GetPiece(engine.LastMoveTo);

                if (movingView != null &&
                    !engineDestPiece.IsEmpty &&
                    movingView.pieceData.color == engineDestPiece.color &&
                    engine.GetPiece(engine.LastMoveFrom).IsEmpty)
                {
                    // Remove any captured piece view on destination
                    var existingDest = _pieceViews[engine.LastMoveTo.file, engine.LastMoveTo.rank];
                    if (existingDest != null)
                    {
                        PlayCaptureBurst(engine.LastMoveTo);
                        Destroy(existingDest.gameObject);
                        _pieceViews[engine.LastMoveTo.file, engine.LastMoveTo.rank] = null;
                    }

                    // If piece promoted, replace mesh cleanly; otherwise animate glide!
                    if (movingView.pieceData.type == engineDestPiece.type)
                    {
                        _pieceViews[engine.LastMoveFrom.file, engine.LastMoveFrom.rank] = null;
                        _pieceViews[engine.LastMoveTo.file, engine.LastMoveTo.rank] = movingView;
                        movingView.MoveTo(engine.LastMoveTo, SquareToLocalPos(engine.LastMoveTo));
                        animated = true;
                    }
                }
            }

            // Reconcile any discrepancies (castling rooks, en passant, promotion, full reset)
            for (int r = 0; r < 8; r++)
            {
                for (int f = 0; f < 8; f++)
                {
                    var expected = engine.GetPiece(f, r);
                    var current = _pieceViews[f, r];

                    if (expected.IsEmpty)
                    {
                        if (current != null)
                        {
                            Destroy(current.gameObject);
                            _pieceViews[f, r] = null;
                        }
                    }
                    else
                    {
                        bool matches = current != null &&
                                       current.pieceData.color == expected.color &&
                                       current.pieceData.type == expected.type;
                        if (!matches)
                        {
                            if (current != null) Destroy(current.gameObject);
                            _pieceViews[f, r] = SpawnPieceView(expected, new BoardCoord(f, r));
                        }
                        else if (!animated)
                        {
                            current.Setup(expected, new BoardCoord(f, r), SquareToLocalPos(new BoardCoord(f, r)));
                        }
                    }
                }
            }
        }

        private ChessPieceView SpawnPieceView(ChessPiece piece, BoardCoord coord)
        {
            var go = new GameObject($"{piece.color}_{piece.type}_{coord.ToAlgebraic()}");
            go.transform.SetParent(_piecesContainer, false);

            Mesh m = GetMeshForPiece(piece.type);
            if (m != null)
            {
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = m;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = piece.color == PieceColor.White ? _whitePieceMat : _blackPieceMat;

                // Scale sculpted OBJ (unit ~0.72 diameter, 1.0..1.9 height) to fit 30mm tile crisply
                float scale = 0.032f;
                go.transform.localScale = Vector3.one * scale;
            }
            else
            {
                var fallback = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                fallback.transform.SetParent(go.transform, false);
                fallback.transform.localPosition = new Vector3(0f, 0.018f, 0f);
                fallback.transform.localScale = new Vector3(0.018f, 0.018f, 0.018f);
                Destroy(fallback.GetComponent<Collider>());
                fallback.GetComponent<Renderer>().sharedMaterial =
                    piece.color == PieceColor.White ? _whitePieceMat : _blackPieceMat;
            }

            // Face White toward +Z (toward Black), Black toward -Z (toward White)
            float yRot = piece.color == PieceColor.White ? 0f : 180f;
            go.transform.localRotation = Quaternion.Euler(0f, yRot, 0f);

            // Add generous collider for smooth finger touch selection on mobile screens!
            var col = go.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.85f, 0f);
            col.size = new Vector3(0.82f, 1.75f, 0.82f);

            var view = go.AddComponent<ChessPieceView>();
            view.Setup(piece, coord, SquareToLocalPos(coord));
            return view;
        }

        private Mesh GetMeshForPiece(PieceType type) => type switch
        {
            PieceType.Pawn => pawnMesh,
            PieceType.Rook => rookMesh,
            PieceType.Knight => knightMesh,
            PieceType.Bishop => bishopMesh,
            PieceType.Queen => queenMesh,
            PieceType.King => kingMesh,
            _ => null
        };

        public void UpdateHighlights(ChessEngine engine, BoardCoord selectedSquare, List<ChessMove> legalMoves)
        {
            if (!_isBuilt) return;

            // Reset all tiles & piece hover
            for (int r = 0; r < 8; r++)
            {
                for (int f = 0; f < 8; f++)
                {
                    _tiles[f, r].SetHighlight(TileHighlightState.Normal);
                    if (_pieceViews[f, r] != null) _pieceViews[f, r].SetSelected(false);
                }
            }

            // Last move highlight
            if (engine.LastMoveFrom.IsValid)
                _tiles[engine.LastMoveFrom.file, engine.LastMoveFrom.rank].SetHighlight(TileHighlightState.LastMove);
            if (engine.LastMoveTo.IsValid)
                _tiles[engine.LastMoveTo.file, engine.LastMoveTo.rank].SetHighlight(TileHighlightState.LastMove);

            // King in check highlight
            if (engine.Status == GameStatus.Check ||
                engine.Status == GameStatus.CheckmateWhiteWins ||
                engine.Status == GameStatus.CheckmateBlackWins)
            {
                var kingSq = engine.FindKing(engine.CurrentTurn);
                if (kingSq.IsValid)
                    _tiles[kingSq.file, kingSq.rank].SetHighlight(TileHighlightState.KingInCheck);
            }

            // Selected square & piece elevation
            if (selectedSquare.IsValid)
            {
                _tiles[selectedSquare.file, selectedSquare.rank].SetHighlight(TileHighlightState.Selected);
                var pv = _pieceViews[selectedSquare.file, selectedSquare.rank];
                if (pv != null) pv.SetSelected(true);
            }

            // Legal move hints
            if (_showHints && legalMoves != null)
            {
                foreach (var m in legalMoves)
                {
                    if (!m.to.IsValid) continue;
                    _tiles[m.to.file, m.to.rank].SetHighlight(
                        m.isCapture ? TileHighlightState.LegalCapture : TileHighlightState.LegalMove);
                }
            }
        }

        public void PlayCaptureBurst(BoardCoord coord)
        {
            if (_captureParticles == null) return;
            _captureParticles.transform.localPosition = SquareToLocalPos(coord, BoardTopY + 0.015f);
            _captureParticles.Play();
        }

        private void UpdateTurnIndicatorColor(PieceColor turn)
        {
            if (_turnCrownRenderer == null) return;
            var mat = _turnCrownRenderer.sharedMaterial;
            if (turn == PieceColor.White)
            {
                mat.color = new Color(0.98f, 0.96f, 0.90f);
                mat.SetColor("_EmissionColor", new Color(0.95f, 0.88f, 0.65f) * 0.65f);
            }
            else
            {
                mat.color = new Color(0.18f, 0.22f, 0.30f);
                mat.SetColor("_EmissionColor", new Color(0.88f, 0.62f, 0.18f) * 0.75f);
            }
        }

        private void Update()
        {
            if (!_isBuilt) return;

            // Animate floating 3D turn indicator
            if (_turnCrown != null)
            {
                _turnCrown.Rotate(Vector3.up, 42f * Time.deltaTime, Space.Self);
                var p = _turnCrown.localPosition;
                p.y = 0.055f + Mathf.Sin(Time.time * 2.6f) * 0.006f;
                _turnCrown.localPosition = p;
            }

            HandlePointerInput();
        }

        private void HandlePointerInput()
        {
            if (_boardRoot == null || !_boardRoot.gameObject.activeInHierarchy) return;

            bool pressed = false;
            Vector2 screenPos = Vector2.zero;
            int pointerId = -1;

            if (Input.touchCount > 0)
            {
                Touch touch = Input.GetTouch(0);
                if (touch.phase == TouchPhase.Began)
                {
                    pressed = true;
                    screenPos = touch.position;
                    pointerId = touch.fingerId;
                }
            }
            else if (Input.GetMouseButtonDown(0))
            {
                pressed = true;
                screenPos = Input.mousePosition;
                pointerId = -1;
            }

            if (!pressed) return;

            // Ignore taps on UI buttons / modals
            if (EventSystem.current != null)
            {
                if (pointerId >= 0 && EventSystem.current.IsPointerOverGameObject(pointerId)) return;
                if (pointerId < 0 && EventSystem.current.IsPointerOverGameObject()) return;
            }

            Camera cam = Camera.main;
            if (cam == null) return;

            Ray ray = cam.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, 10f))
            {
                var pieceView = hit.collider.GetComponentInParent<ChessPieceView>();
                if (pieceView != null)
                {
                    OnSquareTapped?.Invoke(pieceView.coord);
                    return;
                }

                var tileView = hit.collider.GetComponentInParent<ChessTileView>();
                if (tileView != null)
                {
                    OnSquareTapped?.Invoke(tileView.coord);
                }
            }
        }
    }
}
