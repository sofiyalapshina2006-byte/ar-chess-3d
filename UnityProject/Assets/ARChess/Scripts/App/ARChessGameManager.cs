using System.Collections.Generic;
using UnityEngine;
using ARChess.Core;
using ARChess.Network;
using ARChess.AR;
using ARChess.Board3D;
using ARChess.Media;
using ARChess.UI;

namespace ARChess.App
{
    public class ARChessGameManager : MonoBehaviour
    {
        [Header("Scene References")]
        public Canvas mainCanvas;
        public FirebaseChessService firebaseService;
        public ARBoardAnchorController arAnchor;
        public ChessBoard3DController board3D;
        public ARVideoController videoController;
        public ChessAudioManager audioManager;
        public ChessHUDController hud;

        private ChessEngine _engine;
        private PieceColor _localPlayerSide = PieceColor.None;
        private BoardCoord _selectedSquare = new BoardCoord(-1, -1);
        private List<ChessMove> _currentLegalMoves = new List<ChessMove>();

        private bool _awaitingPromotion;
        private BoardCoord _pendingPromoFrom;
        private BoardCoord _pendingPromoTo;
        private GameStatus _lastAnnouncedStatus = GameStatus.Playing;

        private void Awake()
        {
            _engine = new ChessEngine();
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
        }

        private void Start()
        {
            // 1. Build simplified HUD & connect video output
            hud.BuildUI(mainCanvas, () => videoController != null ? videoController.ProgressNormalized : 0f);
            if (videoController != null)
            {
                videoController.AttachUIOutput(hud.ModalVideoRawImage);
                videoController.OnPlayStateChanged += playing => hud.UpdateVideoPlayState(playing);
            }

            // 2. Build 3D Board & 3D AR Video Panel on AR Anchor
            board3D.BuildBoardIfNeeded(arAnchor.BoardAnchor);
            if (videoController != null)
            {
                videoController.Build3DARVideoPanel(arAnchor.BoardAnchor);
            }
            board3D.SyncFullBoard(_engine, animateLastMove: false);
            board3D.UpdateHighlights(_engine, _selectedSquare, _currentLegalMoves);

            // 3. Subscribe to Events
            SubscribeEvents();

            // 4. Start Firebase Sync
            firebaseService.StartSync();
            RefreshAllUI();
        }

        private void SubscribeEvents()
        {
            board3D.OnSquareTapped += HandleSquareTapped;

            arAnchor.OnTrackingStateChanged += (visible, statusText) =>
            {
                hud.UpdateARStatus(visible, statusText, arAnchor.IsBoardLocked, arAnchor.IsDemoPlacementActive);
                if (visible && videoController != null && videoController.Is3DScreenVisible)
                {
                    videoController.EnsureVideoStarted();
                }
            };

            firebaseService.OnConnectionStatusChanged += (connected, msg) =>
            {
                hud.UpdateConnectionStatus(connected, msg);
                RefreshSideSlots();
            };

            firebaseService.OnStateReceived += HandleRemoteStateReceived;

            // Simplified HUD Buttons
            hud.OnChooseSideRequested += HandleChooseSide;
            hud.OnOpenVideoModalRequested += () =>
            {
                hud.SetVideoModalVisible(true);
                videoController?.SetUIModalOpen(true);
            };
            hud.OnCloseVideoModalRequested += () =>
            {
                hud.SetVideoModalVisible(false);
                videoController?.SetUIModalOpen(false);
            };
            hud.OnVideoPlayPauseRequested += () => videoController?.TogglePlayPause();
            hud.OnToggleLockRequested += () =>
            {
                arAnchor.ToggleLockBoard();
                hud.ShowToast(arAnchor.IsBoardLocked ? "Доска закреплена" : "Слежение за маркером");
            };
            hud.OnToggleDemoPlacementRequested += () =>
            {
                arAnchor.ToggleDemoPlacement();
                hud.ShowToast(arAnchor.IsDemoPlacementActive ? "Доска открыта без метки" : "Наведите на маркер");
            };
            hud.OnResetGameRequested += HandleResetGame;
            hud.OnResetSlotsRequested += HandleResetSlots;
            hud.OnPromotionChosen += HandlePromotionChosen;
        }

        private void HandleChooseSide(PieceColor side, bool force)
        {
            hud.SetSideSelectionError("Подключение...");
            firebaseService.ClaimSide(side, force, (success, msg) =>
            {
                if (!success)
                {
                    hud.SetSideSelectionError(msg);
                    hud.ShowToast(msg, 3f);
                    return;
                }

                _localPlayerSide = side;
                _selectedSquare = new BoardCoord(-1, -1);
                _currentLegalMoves.Clear();

                board3D.SetOrientationForPlayer(side);
                hud.SetSideSelectionError("");
                hud.ShowSideSelectionModal(false);
                hud.ShowToast(msg);

                RefreshAllUI();
            });
        }

        private void HandleRemoteStateReceived(FirebaseGameStateDto dto, bool isInitialLoad)
        {
            if (dto == null) return;

            string prevBoard = _engine.SerializeBoard();
            _engine.LoadState(
                dto.board64,
                dto.GetTurnColor(),
                dto.castling,
                dto.enPassant,
                dto.moveNumber,
                dto.lastFrom,
                dto.lastTo,
                dto.lastNotation
            );

            bool boardChanged = prevBoard != _engine.SerializeBoard();
            if (boardChanged || isInitialLoad)
            {
                _selectedSquare = new BoardCoord(-1, -1);
                _currentLegalMoves.Clear();
                board3D.SyncFullBoard(_engine, animateLastMove: !isInitialLoad);
                board3D.UpdateHighlights(_engine, _selectedSquare, _currentLegalMoves);

                if (!isInitialLoad && boardChanged)
                {
                    PlayAudioForStatus(wasCapture: false);
                    if (_localPlayerSide != PieceColor.None && _engine.CurrentTurn == _localPlayerSide)
                    {
                        hud.ShowToast($"Ход соперника: {dto.lastNotation} — ВАШ ХОД!");
                    }
                }
            }

            RefreshAllUI();
            CheckAndShowGameOverModal();
        }

        private void HandleSquareTapped(BoardCoord tapped)
        {
            if (_awaitingPromotion || _localPlayerSide == PieceColor.None) return;
            if (!tapped.IsValid) return;

            bool isDemo = !firebaseService.IsFirebaseEnabled;

            if (!isDemo && _engine.CurrentTurn != _localPlayerSide)
            {
                hud.ShowToast("Сейчас ход соперника");
                return;
            }

            if (_selectedSquare.IsValid)
            {
                foreach (var move in _currentLegalMoves)
                {
                    if (move.to == tapped)
                    {
                        if (_engine.IsPromotionMove(_selectedSquare, tapped))
                        {
                            _awaitingPromotion = true;
                            _pendingPromoFrom = _selectedSquare;
                            _pendingPromoTo = tapped;
                            hud.SetPromotionModalVisible(true);
                            return;
                        }

                        ExecuteLocalMove(_selectedSquare, tapped, PieceType.None);
                        return;
                    }
                }
            }

            var piece = _engine.GetPiece(tapped);
            bool canSelect = !piece.IsEmpty && piece.color == _engine.CurrentTurn &&
                             (isDemo || piece.color == _localPlayerSide);

            if (canSelect)
            {
                if (_selectedSquare == tapped)
                {
                    _selectedSquare = new BoardCoord(-1, -1);
                    _currentLegalMoves.Clear();
                }
                else
                {
                    _selectedSquare = tapped;
                    _currentLegalMoves = _engine.GetLegalMovesForSquare(tapped);
                    audioManager?.PlaySelect();
                }
            }
            else
            {
                _selectedSquare = new BoardCoord(-1, -1);
                _currentLegalMoves.Clear();
            }

            board3D.UpdateHighlights(_engine, _selectedSquare, _currentLegalMoves);
        }

        private void HandlePromotionChosen(PieceType promoType)
        {
            _awaitingPromotion = false;
            hud.SetPromotionModalVisible(false);
            ExecuteLocalMove(_pendingPromoFrom, _pendingPromoTo, promoType);
        }

        private void ExecuteLocalMove(BoardCoord from, BoardCoord to, PieceType promotion)
        {
            if (!_engine.TryMakeMove(from, to, promotion, out ChessMove executed))
            {
                return;
            }

            _selectedSquare = new BoardCoord(-1, -1);
            _currentLegalMoves.Clear();

            board3D.SyncFullBoard(_engine, animateLastMove: true);
            board3D.UpdateHighlights(_engine, _selectedSquare, _currentLegalMoves);

            PlayAudioForStatus(executed.isCapture);

            firebaseService.PushBoardState(_engine, ok =>
            {
                if (!ok && firebaseService.IsFirebaseEnabled)
                {
                    hud.ShowToast("Нет связи с Firebase", 3f);
                }
            });

            RefreshAllUI();
            CheckAndShowGameOverModal();
        }

        private void HandleResetGame()
        {
            _engine.ResetBoard();
            _selectedSquare = new BoardCoord(-1, -1);
            _currentLegalMoves.Clear();
            _lastAnnouncedStatus = GameStatus.Playing;
            hud.SetGameOverModalVisible(false);

            board3D.SyncFullBoard(_engine, animateLastMove: false);
            board3D.UpdateHighlights(_engine, _selectedSquare, _currentLegalMoves);

            firebaseService.ResetRoomGame(clearPlayerSlots: false, ok =>
            {
                hud.ShowToast(ok ? "Новая партия!" : "Ошибка сброса");
            });

            RefreshAllUI();
        }

        private void HandleResetSlots()
        {
            _engine.ResetBoard();
            _localPlayerSide = PieceColor.None;
            firebaseService.ResetRoomGame(clearPlayerSlots: true, ok =>
            {
                hud.SetSideSelectionError(ok ? "Слоты очищены — выберите сторону" : "Ошибка сброса");
                RefreshAllUI();
            });
        }

        private void PlayAudioForStatus(bool wasCapture)
        {
            if (audioManager == null) return;
            if (_engine.Status == GameStatus.CheckmateWhiteWins || _engine.Status == GameStatus.CheckmateBlackWins)
                audioManager.PlayVictory();
            else if (_engine.Status == GameStatus.Check)
                audioManager.PlayCheck();
            else if (wasCapture)
                audioManager.PlayCapture();
            else
                audioManager.PlayMove();
        }

        private void CheckAndShowGameOverModal()
        {
            if (_engine.Status == _lastAnnouncedStatus) return;
            _lastAnnouncedStatus = _engine.Status;

            if (_engine.Status == GameStatus.CheckmateWhiteWins)
                hud.SetGameOverModalVisible(true, "ШАХ И МАТ!", "Победа БЕЛЫХ!");
            else if (_engine.Status == GameStatus.CheckmateBlackWins)
                hud.SetGameOverModalVisible(true, "ШАХ И МАТ!", "Победа ЧЕРНЫХ!");
            else if (_engine.Status == GameStatus.Stalemate)
                hud.SetGameOverModalVisible(true, "ПАТ • НИЧЬЯ", "Нет доступных ходов");
        }

        private void RefreshSideSlots()
        {
            var st = firebaseService.LatestState;
            hud.UpdateSideSlotStatus(
                st?.whitePlayerId ?? "",
                st?.blackPlayerId ?? "",
                firebaseService.LocalPlayerId,
                firebaseService.StatusMessage
            );
        }

        private void RefreshAllUI()
        {
            RefreshSideSlots();
            hud.UpdateConnectionStatus(firebaseService.IsConnected, firebaseService.StatusMessage);
            hud.UpdateGameHUD(
                _localPlayerSide,
                _engine.CurrentTurn,
                _engine.Status,
                _engine.LastMoveNotation,
                isDemoMode: !firebaseService.IsFirebaseEnabled
            );
            hud.UpdateARStatus(
                arAnchor.IsBoardVisible,
                arAnchor.IsBoardVisible ? "Готово" : "Наведите на маркер",
                arAnchor.IsBoardLocked,
                arAnchor.IsDemoPlacementActive
            );
        }
    }
}
