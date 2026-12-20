using System;
using UnityEngine;
using UnityEngine.UI;
using ARChess.Core;

namespace ARChess.UI
{
    /// <summary>
    /// Minimal, clean, touch-friendly mobile HUD for AR Chess.
    /// Simplified layout: 2 side buttons on start screen, 1 compact top status pill,
    /// and 1 single bottom row of 4 clear buttons during gameplay.
    /// </summary>
    public class ChessHUDController : MonoBehaviour
    {
        public event Action<PieceColor, bool> OnChooseSideRequested;
        public event Action OnOpenVideoModalRequested;
        public event Action OnCloseVideoModalRequested;
        public event Action OnVideoPlayPauseRequested;
        public event Action OnToggleLockRequested;
        public event Action OnToggleDemoPlacementRequested;
        public event Action OnResetGameRequested;
        public event Action OnResetSlotsRequested;
        public event Action<PieceType> OnPromotionChosen;

        public RawImage ModalVideoRawImage { get; private set; }

        private Font _font;
        private Sprite _roundedSprite;

        // Unified Royal Obsidian & Warm Gold Palette
        private static readonly Color ColPanelDark     = new Color(0.07f, 0.09f, 0.14f, 0.88f);
        private static readonly Color ColCardSurface   = new Color(0.11f, 0.14f, 0.21f, 0.96f);
        private static readonly Color ColButtonUnified = new Color(0.17f, 0.21f, 0.30f, 0.98f);
        private static readonly Color ColButtonAccent  = new Color(0.82f, 0.65f, 0.28f, 0.98f);
        private static readonly Color ColIvorySurface  = new Color(0.94f, 0.91f, 0.84f, 0.98f);
        private static readonly Color ColTextIvory     = new Color(0.96f, 0.93f, 0.86f, 1.00f);
        private static readonly Color ColTextGold      = new Color(0.92f, 0.76f, 0.38f, 1.00f);
        private static readonly Color ColTextDark      = new Color(0.09f, 0.11f, 0.17f, 1.00f);
        private static readonly Color ColTextMuted     = new Color(0.72f, 0.75f, 0.82f, 1.00f);
        private static readonly Color ColStatusCheck   = new Color(0.68f, 0.22f, 0.22f, 0.95f);

        // In-Game HUD
        private GameObject _hudRoot;
        private Text _playerSideText;
        private Image _connectionDot;
        private Text _turnBannerText;
        private Image _turnBannerBg;
        private Text _lockBtnText;

        // Scan prompt
        private GameObject _scanPromptPanel;

        // Side Selection Modal
        private GameObject _sideModal;
        private Text _sideWhiteStatus;
        private Text _sideBlackStatus;
        private Text _sideInfoMessage;
        private Text _sideConnectionBadge;

        // Video Modal
        private GameObject _videoModal;
        private Text _videoPlayPauseBtnText;
        private Image _videoProgressFill;

        // Promotion & Game Over
        private GameObject _promotionModal;
        private GameObject _gameOverModal;
        private Text _gameOverTitle;
        private Text _gameOverSubtitle;

        // Toast
        private GameObject _toastPanel;
        private Text _toastText;
        private float _toastTimer;

        private Func<float> _videoProgressProvider;

        public void BuildUI(Canvas canvas, Func<float> videoProgressProvider)
        {
            _videoProgressProvider = videoProgressProvider;
            _font = LoadBuiltinFont();
            _roundedSprite = CreateRoundedRectSprite(64, 16);

            var scaler = canvas.GetComponent<CanvasScaler>();
            if (scaler == null) scaler = canvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 1920f);
            scaler.matchWidthOrHeight = 0.5f;

            if (canvas.GetComponent<GraphicRaycaster>() == null)
                canvas.gameObject.AddComponent<GraphicRaycaster>();

            var safeGo = new GameObject("SafeAreaRoot", typeof(RectTransform));
            safeGo.transform.SetParent(canvas.transform, false);
            var safeRt = safeGo.GetComponent<RectTransform>();
            ApplySafeArea(safeRt);

            BuildMinimalHUD(safeRt);
            BuildScanPrompt(safeRt);
            BuildSideSelectionModal(safeRt);
            BuildVideoModal(safeRt);
            BuildPromotionModal(safeRt);
            BuildGameOverModal(safeRt);
            BuildToast(safeRt);

            ShowSideSelectionModal(true);
            SetVideoModalVisible(false);
            SetPromotionModalVisible(false);
            SetGameOverModalVisible(false);
        }

        private void Update()
        {
            if (_toastTimer > 0f)
            {
                _toastTimer -= Time.deltaTime;
                if (_toastTimer <= 0f && _toastPanel != null)
                {
                    _toastPanel.SetActive(false);
                }
            }

            if (_videoModal != null && _videoModal.activeSelf && _videoProgressFill != null && _videoProgressProvider != null)
            {
                _videoProgressFill.fillAmount = Mathf.Clamp01(_videoProgressProvider());
            }
        }

        // ==================== PUBLIC STATE UPDATES ====================

        public void ShowToast(string message, float duration = 2.4f)
        {
            if (_toastPanel == null || _toastText == null) return;
            _toastText.text = message;
            _toastPanel.SetActive(true);
            _toastTimer = duration;
        }

        public void ShowSideSelectionModal(bool visible)
        {
            if (_sideModal != null) _sideModal.SetActive(visible);
            if (_hudRoot != null) _hudRoot.SetActive(!visible);
            if (visible && _scanPromptPanel != null) _scanPromptPanel.SetActive(false);
        }

        public void UpdateSideSlotStatus(string whiteOwner, string blackOwner, string localId, string connectionSummary)
        {
            if (_sideWhiteStatus != null)
            {
                _sideWhiteStatus.text = string.IsNullOrEmpty(whiteOwner) ? "Свободно"
                    : (whiteOwner == localId ? "Выбрано вами" : "Занято");
                _sideWhiteStatus.color = string.IsNullOrEmpty(whiteOwner)
                    ? new Color(0.24f, 0.30f, 0.40f)
                    : (whiteOwner == localId ? new Color(0.65f, 0.47f, 0.12f) : new Color(0.68f, 0.22f, 0.22f));
            }

            if (_sideBlackStatus != null)
            {
                _sideBlackStatus.text = string.IsNullOrEmpty(blackOwner) ? "Свободно"
                    : (blackOwner == localId ? "Выбрано вами" : "Занято");
                _sideBlackStatus.color = string.IsNullOrEmpty(blackOwner)
                    ? ColTextMuted
                    : (blackOwner == localId ? ColTextGold : new Color(0.86f, 0.44f, 0.40f));
            }

            if (_sideConnectionBadge != null)
            {
                _sideConnectionBadge.text = connectionSummary;
            }
        }

        public void SetSideSelectionError(string message)
        {
            if (_sideInfoMessage != null) _sideInfoMessage.text = message;
        }

        public void UpdateConnectionStatus(bool connected, string message)
        {
            if (_connectionDot != null)
            {
                _connectionDot.color = connected ? ColTextGold : ColTextMuted;
            }
            if (_sideConnectionBadge != null) _sideConnectionBadge.text = message;
        }

        public void UpdateGameHUD(PieceColor localSide, PieceColor currentTurn, GameStatus status, string lastMove, bool isDemoMode)
        {
            if (_playerSideText != null)
            {
                string sideStr = localSide == PieceColor.White ? "БЕЛЫЕ"
                    : localSide == PieceColor.Black ? "ЧЕРНЫЕ" : "—";
                _playerSideText.text = sideStr;
            }

            if (_turnBannerText != null && _turnBannerBg != null)
            {
                bool isMyTurn = isDemoMode || localSide == currentTurn;
                string turnName = currentTurn == PieceColor.White ? "Белых" : "Черных";

                if (status == GameStatus.CheckmateWhiteWins)
                {
                    _turnBannerText.text = "МАТ • Белые победили";
                    _turnBannerBg.color = ColButtonAccent;
                    _turnBannerText.color = ColTextDark;
                }
                else if (status == GameStatus.CheckmateBlackWins)
                {
                    _turnBannerText.text = "МАТ • Черные победили";
                    _turnBannerBg.color = ColButtonAccent;
                    _turnBannerText.color = ColTextDark;
                }
                else if (status == GameStatus.Stalemate)
                {
                    _turnBannerText.text = "ПАТ • Ничья";
                    _turnBannerBg.color = ColButtonUnified;
                    _turnBannerText.color = ColTextIvory;
                }
                else if (status == GameStatus.Check)
                {
                    _turnBannerText.text = isMyTurn ? "ШАХ! ВАШ ХОД" : $"ШАХ! Ход {turnName}";
                    _turnBannerBg.color = ColStatusCheck;
                    _turnBannerText.color = ColTextIvory;
                }
                else
                {
                    if (isDemoMode)
                    {
                        _turnBannerText.text = $"Ход {turnName}";
                        _turnBannerBg.color = ColButtonAccent;
                        _turnBannerText.color = ColTextDark;
                    }
                    else
                    {
                        _turnBannerText.text = isMyTurn ? "ВАШ ХОД!" : $"Ход {turnName}...";
                        _turnBannerBg.color = isMyTurn ? ColButtonAccent : ColButtonUnified;
                        _turnBannerText.color = isMyTurn ? ColTextDark : ColTextIvory;
                    }
                }
            }
        }

        public void UpdateARStatus(bool boardVisible, string statusText, bool isLocked, bool isDemoPlacement)
        {
            if (_scanPromptPanel != null)
            {
                bool showPrompt = !boardVisible && (_sideModal == null || !_sideModal.activeSelf);
                _scanPromptPanel.SetActive(showPrompt);
            }
            if (_lockBtnText != null)
            {
                if (!boardVisible) _lockBtnText.text = "Без метки";
                else if (isDemoPlacement) _lockBtnText.text = "К метке";
                else _lockBtnText.text = isLocked ? "Открепить" : "Закрепить";
            }
        }

        public void SetVideoModalVisible(bool visible)
        {
            if (_videoModal != null) _videoModal.SetActive(visible);
        }

        public void UpdateVideoPlayState(bool playing)
        {
            if (_videoPlayPauseBtnText != null)
                _videoPlayPauseBtnText.text = playing ? "Пауза" : "Играть";
        }

        public void SetPromotionModalVisible(bool visible)
        {
            if (_promotionModal != null) _promotionModal.SetActive(visible);
        }

        public void SetGameOverModalVisible(bool visible, string title = "", string subtitle = "")
        {
            if (_gameOverModal != null) _gameOverModal.SetActive(visible);
            if (visible)
            {
                if (_gameOverTitle != null) _gameOverTitle.text = title;
                if (_gameOverSubtitle != null) _gameOverSubtitle.text = subtitle;
            }
        }

        // ==================== MINIMAL UNIFIED UI BUILDERS ====================

        private void BuildMinimalHUD(RectTransform root)
        {
            _hudRoot = new GameObject("InGameHUD", typeof(RectTransform));
            _hudRoot.transform.SetParent(root, false);
            StretchFull(_hudRoot.GetComponent<RectTransform>());

            // 1. SINGLE SLIM TOP STATUS PILL (Obsidian & Gold)
            var topBar = CreatePanel(_hudRoot.transform, "TopPill", ColPanelDark);
            var topRt = topBar.GetComponent<RectTransform>();
            topRt.anchorMin = new Vector2(0f, 1f);
            topRt.anchorMax = new Vector2(1f, 1f);
            topRt.pivot = new Vector2(0.5f, 1f);
            topRt.offsetMin = new Vector2(24f, -118f);
            topRt.offsetMax = new Vector2(-24f, -18f);

            var dotGo = new GameObject("ConnDot", typeof(RectTransform), typeof(Image));
            dotGo.transform.SetParent(topRt, false);
            _connectionDot = dotGo.GetComponent<Image>();
            _connectionDot.sprite = _roundedSprite;
            _connectionDot.color = ColTextGold;
            var dotRt = dotGo.GetComponent<RectTransform>();
            dotRt.anchorMin = new Vector2(0f, 0.5f);
            dotRt.anchorMax = new Vector2(0f, 0.5f);
            dotRt.pivot = new Vector2(0f, 0.5f);
            dotRt.anchoredPosition = new Vector2(24f, 0f);
            dotRt.sizeDelta = new Vector2(18f, 18f);

            _playerSideText = CreateText(topRt, "SideText", "БЕЛЫЕ", 28, TextAnchor.MiddleLeft, ColTextIvory, FontStyle.Bold);
            SetAnchoredRect(_playerSideText.rectTransform, new Vector2(0f, 0f), new Vector2(0.36f, 1f), new Vector2(54f, 0f), Vector2.zero);

            var turnGo = CreatePanel(topRt, "TurnPill", ColButtonAccent);
            _turnBannerBg = turnGo.GetComponent<Image>();
            SetAnchoredRect(turnGo.GetComponent<RectTransform>(), new Vector2(0.38f, 0.14f), new Vector2(0.98f, 0.86f), Vector2.zero, Vector2.zero);

            _turnBannerText = CreateText(turnGo.transform, "TurnText", "ВАШ ХОД!", 27, TextAnchor.MiddleCenter, ColTextDark, FontStyle.Bold);
            StretchFull(_turnBannerText.rectTransform);

            // 2. SINGLE UNIFIED BOTTOM ROW — 4 BUTTONS IN ONE COHESIVE OBSIDIAN & GOLD PALETTE!
            var dock = CreatePanel(_hudRoot.transform, "BottomDock", ColPanelDark);
            var dockRt = dock.GetComponent<RectTransform>();
            dockRt.anchorMin = new Vector2(0f, 0f);
            dockRt.anchorMax = new Vector2(1f, 0f);
            dockRt.pivot = new Vector2(0.5f, 0f);
            dockRt.offsetMin = new Vector2(24f, 22f);
            dockRt.offsetMax = new Vector2(-24f, 134f);

            var hlg = dock.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(14, 14, 14, 14);
            hlg.spacing = 12f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            CreateButton(dockRt, "Видео", ColButtonUnified, () => OnOpenVideoModalRequested?.Invoke(), 25, ColTextIvory);
            _lockBtnText = CreateButton(dockRt, "Без метки", ColButtonUnified, () =>
            {
                if (_lockBtnText.text == "Без метки" || _lockBtnText.text == "К метке")
                    OnToggleDemoPlacementRequested?.Invoke();
                else
                    OnToggleLockRequested?.Invoke();
            }, 24, ColTextGold);
            CreateButton(dockRt, "Сторона", ColButtonUnified, () => ShowSideSelectionModal(true), 24, ColTextIvory);
            CreateButton(dockRt, "Заново", ColButtonUnified, () => OnResetGameRequested?.Invoke(), 25, ColTextIvory);
        }

        private void BuildScanPrompt(RectTransform root)
        {
            _scanPromptPanel = CreatePanel(root, "ARScanPrompt", ColPanelDark);
            var rt = _scanPromptPanel.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.10f, 0.42f);
            rt.anchorMax = new Vector2(0.90f, 0.58f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var title = CreateText(rt, "ScanTitle", "Наведите камеру на ч/б маркер", 30, TextAnchor.MiddleCenter, ColTextIvory, FontStyle.Bold);
            SetAnchoredRect(title.rectTransform, new Vector2(0f, 0.50f), new Vector2(1f, 0.92f), new Vector2(20f, 0f), new Vector2(-20f, 0f));

            var btn = CreateStandaloneButton(rt, "Открыть доску без метки", ColButtonAccent,
                () => OnToggleDemoPlacementRequested?.Invoke(), 26, ColTextDark);
            SetAnchoredRect(btn.GetComponent<RectTransform>(), new Vector2(0.12f, 0.12f), new Vector2(0.88f, 0.48f), Vector2.zero, Vector2.zero);

            _scanPromptPanel.SetActive(false);
        }

        private void BuildSideSelectionModal(RectTransform root)
        {
            _sideModal = CreatePanel(root, "SideSelectionModal", new Color(0.04f, 0.06f, 0.10f, 0.86f));
            StretchFull(_sideModal.GetComponent<RectTransform>());

            var card = CreatePanel(_sideModal.transform, "SideCard", ColCardSurface);
            var crt = card.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(0.08f, 0.22f);
            crt.anchorMax = new Vector2(0.92f, 0.78f);
            crt.offsetMin = Vector2.zero;
            crt.offsetMax = Vector2.zero;

            var title = CreateText(crt, "Logo", "AR CHESS", 56, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold);
            SetAnchoredRect(title.rectTransform, new Vector2(0f, 0.82f), new Vector2(1f, 0.96f), Vector2.zero, Vector2.zero);

            _sideConnectionBadge = CreateText(crt, "ConnBadge", "Firebase Online", 24, TextAnchor.MiddleCenter, ColTextMuted);
            SetAnchoredRect(_sideConnectionBadge.rectTransform, new Vector2(0.06f, 0.74f), new Vector2(0.94f, 0.82f), Vector2.zero, Vector2.zero);

            // WHITE BUTTON (Warm Ivory matching chess set)
            var wBtn = CreateStandaloneButton(crt, "БЕЛЫЕ", ColIvorySurface,
                () => OnChooseSideRequested?.Invoke(PieceColor.White, false), 38, ColTextDark);
            SetAnchoredRect(wBtn.GetComponent<RectTransform>(), new Vector2(0.08f, 0.52f), new Vector2(0.92f, 0.70f), Vector2.zero, Vector2.zero);
            _sideWhiteStatus = CreateText(wBtn.transform, "WStatus", "Свободно", 22, TextAnchor.LowerCenter, new Color(0.24f, 0.30f, 0.40f), FontStyle.Bold);
            SetAnchoredRect(_sideWhiteStatus.rectTransform, new Vector2(0f, 0.08f), new Vector2(1f, 0.36f), Vector2.zero, Vector2.zero);

            // BLACK BUTTON (Obsidian Slate with Gold text)
            var bBtn = CreateStandaloneButton(crt, "ЧЕРНЫЕ", ColButtonUnified,
                () => OnChooseSideRequested?.Invoke(PieceColor.Black, false), 38, ColTextGold);
            SetAnchoredRect(bBtn.GetComponent<RectTransform>(), new Vector2(0.08f, 0.30f), new Vector2(0.92f, 0.48f), Vector2.zero, Vector2.zero);
            _sideBlackStatus = CreateText(bBtn.transform, "BStatus", "Свободно", 22, TextAnchor.LowerCenter, ColTextMuted, FontStyle.Bold);
            SetAnchoredRect(_sideBlackStatus.rectTransform, new Vector2(0f, 0.08f), new Vector2(1f, 0.36f), Vector2.zero, Vector2.zero);

            _sideInfoMessage = CreateText(crt, "InfoMsg", "", 22, TextAnchor.MiddleCenter, ColTextGold);
            SetAnchoredRect(_sideInfoMessage.rectTransform, new Vector2(0.06f, 0.19f), new Vector2(0.94f, 0.28f), Vector2.zero, Vector2.zero);

            var utilRow = CreateHorizontalRow(crt, "StartUtilRow");
            SetAnchoredRect(utilRow, new Vector2(0.08f, 0.05f), new Vector2(0.92f, 0.17f), Vector2.zero, Vector2.zero);
            CreateButton(utilRow, "Видео", ColButtonUnified, () => OnOpenVideoModalRequested?.Invoke(), 26, ColTextGold);
            CreateButton(utilRow, "Сбросить", ColButtonUnified, () => OnResetSlotsRequested?.Invoke(), 26, ColTextIvory);
        }

        private void BuildVideoModal(RectTransform root)
        {
            _videoModal = CreatePanel(root, "VideoModal", new Color(0.03f, 0.04f, 0.08f, 0.92f));
            StretchFull(_videoModal.GetComponent<RectTransform>());

            var card = CreatePanel(_videoModal.transform, "VideoCard", ColCardSurface);
            var crt = card.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(0.05f, 0.26f);
            crt.anchorMax = new Vector2(0.95f, 0.74f);
            crt.offsetMin = Vector2.zero;
            crt.offsetMax = Vector2.zero;

            var vidGo = new GameObject("VideoRawImage", typeof(RectTransform), typeof(RawImage));
            vidGo.transform.SetParent(crt, false);
            ModalVideoRawImage = vidGo.GetComponent<RawImage>();
            ModalVideoRawImage.color = Color.black;
            SetAnchoredRect(vidGo.GetComponent<RectTransform>(), new Vector2(0.04f, 0.24f), new Vector2(0.96f, 0.94f), Vector2.zero, Vector2.zero);

            var barBg = CreatePanel(crt, "ProgressBg", ColButtonUnified);
            SetAnchoredRect(barBg.GetComponent<RectTransform>(), new Vector2(0.04f, 0.19f), new Vector2(0.96f, 0.215f), Vector2.zero, Vector2.zero);

            var fillGo = new GameObject("ProgressFill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(barBg.transform, false);
            _videoProgressFill = fillGo.GetComponent<Image>();
            _videoProgressFill.sprite = _roundedSprite;
            _videoProgressFill.type = Image.Type.Filled;
            _videoProgressFill.fillMethod = Image.FillMethod.Horizontal;
            _videoProgressFill.color = ColButtonAccent;
            StretchFull(fillGo.GetComponent<RectTransform>());

            var controls = CreateHorizontalRow(crt, "VideoControls");
            SetAnchoredRect(controls, new Vector2(0.04f, 0.04f), new Vector2(0.96f, 0.16f), Vector2.zero, Vector2.zero);
            _videoPlayPauseBtnText = CreateButton(controls, "Пауза", ColButtonAccent, () => OnVideoPlayPauseRequested?.Invoke(), 27, ColTextDark);
            CreateButton(controls, "Закрыть", ColButtonUnified, () => OnCloseVideoModalRequested?.Invoke(), 27, ColTextIvory);
        }

        private void BuildPromotionModal(RectTransform root)
        {
            _promotionModal = CreatePanel(root, "PromotionModal", new Color(0.03f, 0.04f, 0.08f, 0.85f));
            StretchFull(_promotionModal.GetComponent<RectTransform>());

            var card = CreatePanel(_promotionModal.transform, "PromoCard", ColCardSurface);
            var crt = card.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(0.08f, 0.36f);
            crt.anchorMax = new Vector2(0.92f, 0.64f);
            crt.offsetMin = Vector2.zero;
            crt.offsetMax = Vector2.zero;

            var title = CreateText(crt, "PromoTitle", "ВЫБЕРИТЕ ФИГУРУ", 34, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold);
            SetAnchoredRect(title.rectTransform, new Vector2(0f, 0.72f), new Vector2(1f, 0.94f), Vector2.zero, Vector2.zero);

            var row1 = CreateHorizontalRow(crt, "PromoRow1");
            SetAnchoredRect(row1, new Vector2(0.06f, 0.40f), new Vector2(0.94f, 0.66f), Vector2.zero, Vector2.zero);
            CreateButton(row1, "Ферзь", ColButtonAccent, () => OnPromotionChosen?.Invoke(PieceType.Queen), 28, ColTextDark);
            CreateButton(row1, "Ладья", ColButtonUnified, () => OnPromotionChosen?.Invoke(PieceType.Rook), 28, ColTextIvory);

            var row2 = CreateHorizontalRow(crt, "PromoRow2");
            SetAnchoredRect(row2, new Vector2(0.06f, 0.08f), new Vector2(0.94f, 0.34f), Vector2.zero, Vector2.zero);
            CreateButton(row2, "Слон", ColButtonUnified, () => OnPromotionChosen?.Invoke(PieceType.Bishop), 28, ColTextIvory);
            CreateButton(row2, "Конь", ColButtonUnified, () => OnPromotionChosen?.Invoke(PieceType.Knight), 28, ColTextIvory);
        }

        private void BuildGameOverModal(RectTransform root)
        {
            _gameOverModal = CreatePanel(root, "GameOverModal", new Color(0.03f, 0.04f, 0.08f, 0.86f));
            StretchFull(_gameOverModal.GetComponent<RectTransform>());

            var card = CreatePanel(_gameOverModal.transform, "GameOverCard", ColCardSurface);
            var crt = card.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(0.08f, 0.35f);
            crt.anchorMax = new Vector2(0.92f, 0.65f);
            crt.offsetMin = Vector2.zero;
            crt.offsetMax = Vector2.zero;

            _gameOverTitle = CreateText(crt, "GoTitle", "ШАХ И МАТ!", 44, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold);
            SetAnchoredRect(_gameOverTitle.rectTransform, new Vector2(0f, 0.62f), new Vector2(1f, 0.92f), Vector2.zero, Vector2.zero);

            _gameOverSubtitle = CreateText(crt, "GoSub", "Победа Белых", 30, TextAnchor.MiddleCenter, ColTextIvory);
            SetAnchoredRect(_gameOverSubtitle.rectTransform, new Vector2(0f, 0.38f), new Vector2(1f, 0.62f), Vector2.zero, Vector2.zero);

            var row = CreateHorizontalRow(crt, "GoBtns");
            SetAnchoredRect(row, new Vector2(0.08f, 0.10f), new Vector2(0.92f, 0.32f), Vector2.zero, Vector2.zero);
            CreateButton(row, "Заново", ColButtonAccent, () => OnResetGameRequested?.Invoke(), 28, ColTextDark);
            CreateButton(row, "Закрыть", ColButtonUnified, () => SetGameOverModalVisible(false), 28, ColTextIvory);
        }

        private void BuildToast(RectTransform root)
        {
            _toastPanel = CreatePanel(root, "ToastBanner", ColPanelDark);
            var rt = _toastPanel.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.10f, 1f);
            rt.anchorMax = new Vector2(0.90f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(0f, -198f);
            rt.offsetMax = new Vector2(0f, -132f);

            _toastText = CreateText(rt, "ToastTxt", "", 24, TextAnchor.MiddleCenter, ColTextGold, FontStyle.Bold);
            StretchFull(_toastText.rectTransform);
            _toastPanel.SetActive(false);
        }

        // ==================== UI PRIMITIVE HELPERS ====================

        private GameObject CreatePanel(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = _roundedSprite;
            img.type = Image.Type.Sliced;
            img.color = color;
            return go;
        }

        private RectTransform CreateHorizontalRow(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var hlg = go.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 12f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;
            return go.GetComponent<RectTransform>();
        }

        private Text CreateButton(Transform parent, string label, Color bgColor, Action onClick, int fontSize = 26, Color? textColor = null)
        {
            var go = CreateStandaloneButton(parent, label, bgColor, onClick, fontSize, textColor);
            return go.GetComponentInChildren<Text>();
        }

        private GameObject CreateStandaloneButton(Transform parent, string label, Color bgColor, Action onClick, int fontSize = 26, Color? textColor = null)
        {
            var go = CreatePanel(parent, $"Btn_{label}", bgColor);
            var btn = go.AddComponent<Button>();
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.08f, 1.08f, 1.08f);
            colors.pressedColor = new Color(0.78f, 0.78f, 0.78f);
            btn.colors = colors;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            var txt = CreateText(go.transform, "Label", label, fontSize, TextAnchor.MiddleCenter, textColor ?? Color.white, FontStyle.Bold);
            StretchFull(txt.rectTransform);
            txt.rectTransform.offsetMin = new Vector2(8f, 4f);
            txt.rectTransform.offsetMax = new Vector2(-8f, -4f);
            return go;
        }

        private Text CreateText(Transform parent, string name, string content, int fontSize, TextAnchor align, Color color, FontStyle style = FontStyle.Normal)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = _font;
            t.text = content;
            t.fontSize = fontSize;
            t.alignment = align;
            t.color = color;
            t.fontStyle = style;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void SetAnchoredRect(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
        }

        private static void ApplySafeArea(RectTransform rt)
        {
            Rect sa = Screen.safeArea;
            if (Screen.width > 0 && Screen.height > 0)
            {
                rt.anchorMin = new Vector2(sa.x / Screen.width, sa.y / Screen.height);
                rt.anchorMax = new Vector2((sa.x + sa.width) / Screen.width, (sa.y + sa.height) / Screen.height);
            }
            else
            {
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
            }
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static Font LoadBuiltinFont()
        {
            Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
            return f;
        }

        private static Sprite CreateRoundedRectSprite(int size, int radius)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int dx = Mathf.Max(radius - x, 0, x - (size - 1 - radius));
                    int dy = Mathf.Max(radius - y, 0, y - (size - 1 - radius));
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    byte a = dist <= radius ? (byte)255 : (byte)0;
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(radius, radius, radius, radius));
        }
    }
}
