import UIKit
import SceneKit
import AVFoundation

final class ChessViewController: UIViewController {
    // Unified Royal Obsidian & Warm Gold Palette (100% matching Android APK!)
    private let colPanelDark     = UIColor(red: 0.07, green: 0.09, blue: 0.14, alpha: 0.88)
    private let colCardSurface   = UIColor(red: 0.11, green: 0.14, blue: 0.21, alpha: 0.96)
    private let colButtonUnified = UIColor(red: 0.17, green: 0.21, blue: 0.30, alpha: 0.98)
    private let colButtonAccent  = UIColor(red: 0.82, green: 0.65, blue: 0.28, alpha: 0.98)
    private let colIvorySurface  = UIColor(red: 0.94, green: 0.91, blue: 0.84, alpha: 0.98)
    private let colTextIvory     = UIColor(red: 0.96, green: 0.93, blue: 0.86, alpha: 1.00)
    private let colTextGold      = UIColor(red: 0.92, green: 0.76, blue: 0.38, alpha: 1.00)
    private let colTextDark      = UIColor(red: 0.09, green: 0.11, blue: 0.17, alpha: 1.00)
    private let colTextMuted     = UIColor(red: 0.72, green: 0.75, blue: 0.82, alpha: 1.00)
    private let colStatusCheck   = UIColor(red: 0.68, green: 0.22, blue: 0.22, alpha: 0.95)

    // Core systems
    private let engine = ChessEngine()
    private let firebase = FirebaseChessService()
    private let cameraManager = ARCameraSessionManager()
    private let board3D = ChessBoard3DScene()
    private let audio = ChessAudioManager()

    // State
    private var localSide: PieceColor = .none
    private var selectedSquare: BoardCoord = .invalid
    private var legalMoves: [ChessMove] = []
    private var pendingPromoFrom: BoardCoord = .invalid
    private var pendingPromoTo: BoardCoord = .invalid
    private var isBoardVisible = false
    private var isBoardLocked = false
    private var isDemoPlacement = false
    private var hasTrackedPose = false
    private var lastSeenMarkerTime: TimeInterval = 0
    private var markerHideTimer: Timer?
    private var lastAnnouncedStatus: GameStatus = .playing

    private final class PassThroughView: UIView {
        override func hitTest(_ point: CGPoint, with event: UIEvent?) -> UIView? {
            let hit = super.hitTest(point, with: event)
            return hit === self ? nil : hit
        }
    }

    // Views
    private let cameraContainer = UIView()
    private let scnView = SCNView()
    private let hudContainer = PassThroughView()

    // Top bar
    private let connDot = UIView()
    private let sideLabel = UILabel()
    private let turnPill = UIView()
    private let turnLabel = UILabel()

    // Bottom 4 buttons
    private let lockButton = UIButton(type: .system)

    // Scan prompt
    private let scanPrompt = UIView()

    // Start Side Modal
    private let sideModal = UIView()
    private let sideConnLabel = UILabel()
    private let whiteStatusLabel = UILabel()
    private let blackStatusLabel = UILabel()
    private let sideInfoLabel = UILabel()

    // Video Modal (dedicated AVPlayer independent from 3D AR billboard player)
    private let videoModal = UIView()
    private let videoHostView = UIView()
    private var modalVideoPlayer: AVPlayer?
    private var modalVideoObserver: NSObjectProtocol?
    private var modalVideoLayer: AVPlayerLayer?
    private let videoPlayPauseBtn = UIButton(type: .system)

    // Promotion & Game Over Modals
    private let promoModal = UIView()
    private let gameOverModal = UIView()
    private let gameOverTitle = UILabel()
    private let gameOverSubtitle = UILabel()

    // Toast
    private let toastView = UIView()
    private let toastLabel = UILabel()
    private var toastWorkItem: DispatchWorkItem?

    override var preferredStatusBarStyle: UIStatusBarStyle { .lightContent }
    override var supportedInterfaceOrientations: UIInterfaceOrientationMask { .portrait }

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = UIColor(red: 0.05, green: 0.07, blue: 0.12, alpha: 1.0)
        UIApplication.shared.isIdleTimerDisabled = true

        setupCameraAndScene()
        buildHUD()
        buildScanPrompt()
        buildSideModal()
        buildVideoModal()
        buildPromoModal()
        buildGameOverModal()
        buildToast()

        board3D.syncFullBoard(engine, animateLastMove: false)
        board3D.updateHighlights(engine: engine, selected: selectedSquare, legalMoves: legalMoves)

        wireCallbacks()
        firebase.startSync()
        refreshAllUI()

        markerHideTimer = Timer.scheduledTimer(withTimeInterval: 0.35, repeats: true) { [weak self] _ in
            self?.checkMarkerTimeout()
        }
    }

    override func viewDidLayoutSubviews() {
        super.viewDidLayoutSubviews()
        cameraManager.updateLayout(bounds: cameraContainer.bounds)
        modalVideoLayer?.frame = videoHostView.bounds
    }

    deinit {
        markerHideTimer?.invalidate()
        firebase.stopSync()
        cameraManager.stop()
        modalVideoPlayer?.pause()
        modalVideoPlayer?.replaceCurrentItem(with: nil)
        if let obs = modalVideoObserver {
            NotificationCenter.default.removeObserver(obs)
        }
    }

    private func setupCameraAndScene() {
        cameraContainer.frame = view.bounds
        cameraContainer.autoresizingMask = [.flexibleWidth, .flexibleHeight]
        view.addSubview(cameraContainer)

        scnView.frame = view.bounds
        scnView.autoresizingMask = [.flexibleWidth, .flexibleHeight]
        scnView.backgroundColor = .clear
        scnView.scene = board3D.scene
        scnView.pointOfView = board3D.cameraNode
        scnView.antialiasingMode = .multisampling2X
        scnView.isPlaying = true
        view.addSubview(scnView)

        let tap = UITapGestureRecognizer(target: self, action: #selector(handleSceneTap(_:)))
        scnView.addGestureRecognizer(tap)

        cameraManager.configurePreview(in: cameraContainer, fovDegrees: 56.0)
    }

    private func wireCallbacks() {
        cameraManager.onPoseDetected = { [weak self] pose in
            guard let self = self else { return }
            guard !self.isDemoPlacement && !self.isBoardLocked else { return }
            self.lastSeenMarkerTime = Date().timeIntervalSince1970
            self.board3D.applyTrackedPose(pose, smooth: self.hasTrackedPose)
            self.hasTrackedPose = true
            if !self.isBoardVisible {
                self.isBoardVisible = true
                self.refreshARUI()
            }
        }

        cameraManager.onPermissionDenied = { [weak self] in
            self?.showToast("Нет доступа к камере — нажмите «Без метки»")
        }

        firebase.onConnectionChanged = { [weak self] connected, msg in
            guard let self = self else { return }
            self.connDot.backgroundColor = connected ? self.colTextGold : self.colTextMuted
            self.sideConnLabel.text = msg
            self.refreshSideSlots()
        }

        firebase.onStateReceived = { [weak self] dto, isInitial in
            self?.handleRemoteState(dto, isInitial: isInitial)
        }
    }

    private func checkMarkerTimeout() {
        if isBoardVisible && !isDemoPlacement && !isBoardLocked {
            if Date().timeIntervalSince1970 - lastSeenMarkerTime > 2.2 {
                isBoardVisible = false
                hasTrackedPose = false
                board3D.anchorNode.isHidden = true
                refreshARUI()
            }
        }
    }

    // ==================== GAME LOGIC ====================

    private func handleRemoteState(_ dto: FirebaseGameStateDto, isInitial: Bool) {
        let prevBoard = engine.serializeBoard()
        engine.loadState(
            board64: dto.board64,
            turn: dto.turnColor(),
            castling: dto.castling,
            enPassantAlg: dto.enPassant,
            moveNumber: dto.moveNumber,
            lastFromAlg: dto.lastFrom,
            lastToAlg: dto.lastTo,
            lastNotation: dto.lastNotation
        )

        let changed = prevBoard != engine.serializeBoard()
        if changed || isInitial {
            selectedSquare = .invalid
            legalMoves = []
            board3D.syncFullBoard(engine, animateLastMove: !isInitial)
            board3D.updateHighlights(engine: engine, selected: selectedSquare, legalMoves: legalMoves)

            if !isInitial && changed {
                playStatusSound(wasCapture: false)
                if localSide != .none && engine.currentTurn == localSide {
                    showToast("Ход соперника: \(dto.lastNotation) — ВАШ ХОД!")
                }
            }
        }
        refreshAllUI()
        checkGameOver()
    }

    @objc private func handleSceneTap(_ gesture: UITapGestureRecognizer) {
        guard localSide != .none && isBoardVisible && promoModal.isHidden && sideModal.isHidden && videoModal.isHidden else { return }
        let pt = gesture.location(in: scnView)
        let hits = scnView.hitTest(pt, options: [
            .searchMode: SCNHitTestSearchMode.all.rawValue,
            .ignoreHiddenNodes: true
        ])
        var tappedCoord: BoardCoord? = nil
        for hit in hits {
            if let c = board3D.coordFromHitNode(hit.node) {
                tappedCoord = c
                break
            }
        }
        guard let tapped = tappedCoord else { return }

        if engine.currentTurn != localSide {
            showToast("Сейчас ход соперника")
            return
        }

        if selectedSquare.isValid {
            for m in legalMoves where m.to == tapped {
                if engine.isPromotionMove(from: selectedSquare, to: tapped) {
                    pendingPromoFrom = selectedSquare
                    pendingPromoTo = tapped
                    promoModal.isHidden = false
                    return
                }
                executeLocalMove(from: selectedSquare, to: tapped, promotion: .none)
                return
            }
        }

        let piece = engine.getPiece(tapped)
        if !piece.isEmpty && piece.color == localSide && piece.color == engine.currentTurn {
            if selectedSquare == tapped {
                selectedSquare = .invalid
                legalMoves = []
            } else {
                selectedSquare = tapped
                legalMoves = engine.getLegalMoves(for: tapped)
                audio.playSelect()
            }
        } else {
            selectedSquare = .invalid
            legalMoves = []
        }

        board3D.updateHighlights(engine: engine, selected: selectedSquare, legalMoves: legalMoves)
    }

    private func executeLocalMove(from: BoardCoord, to: BoardCoord, promotion: PieceType) {
        guard let executed = engine.tryMakeMove(from: from, to: to, promotion: promotion) else { return }
        selectedSquare = .invalid
        legalMoves = []
        board3D.syncFullBoard(engine, animateLastMove: true)
        board3D.updateHighlights(engine: engine, selected: selectedSquare, legalMoves: legalMoves)
        playStatusSound(wasCapture: executed.isCapture)

        firebase.pushBoardState(engine) { [weak self] ok in
            if !ok { self?.showToast("Нет связи с Firebase") }
        }
        refreshAllUI()
        checkGameOver()
    }

    private func playStatusSound(wasCapture: Bool) {
        if engine.status == .checkmateWhiteWins || engine.status == .checkmateBlackWins {
            audio.playVictory()
        } else if engine.status == .check {
            audio.playCheck()
        } else if wasCapture {
            audio.playCapture()
        } else {
            audio.playMove()
        }
    }

    private func checkGameOver() {
        if engine.status == lastAnnouncedStatus { return }
        lastAnnouncedStatus = engine.status
        switch engine.status {
        case .checkmateWhiteWins:
            gameOverTitle.text = "ШАХ И МАТ!"
            gameOverSubtitle.text = "Победа БЕЛЫХ!"
            gameOverModal.isHidden = false
        case .checkmateBlackWins:
            gameOverTitle.text = "ШАХ И МАТ!"
            gameOverSubtitle.text = "Победа ЧЕРНЫХ!"
            gameOverModal.isHidden = false
        case .stalemate:
            gameOverTitle.text = "ПАТ • НИЧЬЯ"
            gameOverSubtitle.text = "Нет доступных ходов"
            gameOverModal.isHidden = false
        default:
            break
        }
    }

    // ==================== BUTTON ACTIONS ====================

    private func chooseSide(_ side: PieceColor) {
        sideInfoLabel.text = "Подключение..."
        firebase.claimSide(side) { [weak self] ok, msg in
            guard let self = self else { return }
            if !ok {
                self.sideInfoLabel.text = msg
                self.showToast(msg)
                return
            }
            self.localSide = side
            self.selectedSquare = .invalid
            self.legalMoves = []
            self.board3D.setOrientation(for: side)
            self.sideInfoLabel.text = ""
            self.sideModal.isHidden = true
            self.hudContainer.isHidden = false
            self.showToast(msg)
            self.refreshAllUI()
        }
    }

    @objc private func tapWhite() { chooseSide(.white) }
    @objc private func tapBlack() { chooseSide(.black) }

    @objc private func tapOpenVideo() {
        videoModal.isHidden = false
        modalVideoLayer?.frame = videoHostView.bounds
        modalVideoPlayer?.play()
        videoPlayPauseBtn.setTitle("Пауза", for: .normal)
    }

    @objc private func tapCloseVideo() {
        modalVideoPlayer?.pause()
        videoModal.isHidden = true
    }

    @objc private func tapVideoPlayPause() {
        guard let player = modalVideoPlayer else { return }
        if player.rate > 0 {
            player.pause()
            videoPlayPauseBtn.setTitle("Играть", for: .normal)
        } else {
            player.play()
            videoPlayPauseBtn.setTitle("Пауза", for: .normal)
        }
    }

    @objc private func tapLockOrDemo() {
        if !isBoardVisible || isDemoPlacement {
            tapToggleDemo()
        } else {
            isBoardLocked.toggle()
            cameraManager.isTrackingEnabled = !isBoardLocked
            showToast(isBoardLocked ? "Доска закреплена" : "Слежение за маркером")
            refreshARUI()
        }
    }

    @objc private func tapToggleDemo() {
        isDemoPlacement.toggle()
        if isDemoPlacement {
            isBoardVisible = true
            isBoardLocked = true
            cameraManager.isTrackingEnabled = false
            board3D.placeBoardInFrontOfCamera()
            showToast("Доска открыта без метки")
        } else {
            isBoardVisible = false
            isBoardLocked = false
            hasTrackedPose = false
            board3D.anchorNode.isHidden = true
            cameraManager.isTrackingEnabled = true
            showToast("Наведите на ч/б маркер")
        }
        refreshARUI()
    }

    @objc private func tapSwitchSide() {
        sideModal.isHidden = false
        hudContainer.isHidden = true
        scanPrompt.isHidden = true
        refreshSideSlots()
    }

    @objc private func tapResetGame() {
        engine.resetBoard()
        selectedSquare = .invalid
        legalMoves = []
        lastAnnouncedStatus = .playing
        gameOverModal.isHidden = true
        board3D.syncFullBoard(engine, animateLastMove: false)
        board3D.updateHighlights(engine: engine, selected: selectedSquare, legalMoves: legalMoves)
        firebase.resetRoomGame(clearPlayerSlots: false) { [weak self] ok in
            self?.showToast(ok ? "Новая партия!" : "Ошибка сброса")
        }
        refreshAllUI()
    }

    @objc private func tapResetSlots() {
        engine.resetBoard()
        localSide = .none
        firebase.resetRoomGame(clearPlayerSlots: true) { [weak self] ok in
            self?.sideInfoLabel.text = ok ? "Слоты очищены — выберите сторону" : "Ошибка сброса"
            self?.refreshAllUI()
        }
    }

    @objc private func tapPromoQueen()  { completePromotion(.queen) }
    @objc private func tapPromoRook()   { completePromotion(.rook) }
    @objc private func tapPromoBishop() { completePromotion(.bishop) }
    @objc private func tapPromoKnight() { completePromotion(.knight) }

    private func completePromotion(_ pt: PieceType) {
        promoModal.isHidden = true
        executeLocalMove(from: pendingPromoFrom, to: pendingPromoTo, promotion: pt)
    }

    @objc private func tapCloseGameOver() { gameOverModal.isHidden = true }

    // ==================== UI REFRESH ====================

    private func refreshAllUI() {
        refreshSideSlots()
        sideLabel.text = localSide == .white ? "БЕЛЫЕ" : (localSide == .black ? "ЧЕРНЫЕ" : "—")

        let isMyTurn = (localSide == engine.currentTurn)
        let turnName = (engine.currentTurn == .white) ? "Белых" : "Черных"
        switch engine.status {
        case .checkmateWhiteWins:
            turnLabel.text = "МАТ • Белые победили"
            turnPill.backgroundColor = colButtonAccent
            turnLabel.textColor = colTextDark
        case .checkmateBlackWins:
            turnLabel.text = "МАТ • Черные победили"
            turnPill.backgroundColor = colButtonAccent
            turnLabel.textColor = colTextDark
        case .stalemate:
            turnLabel.text = "ПАТ • Ничья"
            turnPill.backgroundColor = colButtonUnified
            turnLabel.textColor = colTextIvory
        case .check:
            turnLabel.text = isMyTurn ? "ШАХ! ВАШ ХОД" : "ШАХ! Ход \(turnName)"
            turnPill.backgroundColor = colStatusCheck
            turnLabel.textColor = colTextIvory
        case .playing:
            turnLabel.text = isMyTurn ? "ВАШ ХОД!" : "Ход \(turnName)..."
            turnPill.backgroundColor = isMyTurn ? colButtonAccent : colButtonUnified
            turnLabel.textColor = isMyTurn ? colTextDark : colTextIvory
        }

        refreshARUI()
    }

    private func refreshARUI() {
        scanPrompt.isHidden = isBoardVisible || !sideModal.isHidden
        if !isBoardVisible {
            lockButton.setTitle("Без метки", for: .normal)
        } else if isDemoPlacement {
            lockButton.setTitle("К метке", for: .normal)
        } else {
            lockButton.setTitle(isBoardLocked ? "Открепить" : "Закрепить", for: .normal)
        }
    }

    private func refreshSideSlots() {
        let st = firebase.latestState
        if st.whitePlayerId.isEmpty {
            whiteStatusLabel.text = "Свободно"
            whiteStatusLabel.textColor = UIColor(red: 0.24, green: 0.30, blue: 0.40, alpha: 1.0)
        } else if st.whitePlayerId == firebase.localPlayerId {
            whiteStatusLabel.text = "Выбрано вами"
            whiteStatusLabel.textColor = UIColor(red: 0.65, green: 0.47, blue: 0.12, alpha: 1.0)
        } else {
            whiteStatusLabel.text = "Занято"
            whiteStatusLabel.textColor = UIColor(red: 0.68, green: 0.22, blue: 0.22, alpha: 1.0)
        }

        if st.blackPlayerId.isEmpty {
            blackStatusLabel.text = "Свободно"
            blackStatusLabel.textColor = colTextMuted
        } else if st.blackPlayerId == firebase.localPlayerId {
            blackStatusLabel.text = "Выбрано вами"
            blackStatusLabel.textColor = colTextGold
        } else {
            blackStatusLabel.text = "Занято"
            blackStatusLabel.textColor = UIColor(red: 0.86, green: 0.44, blue: 0.40, alpha: 1.0)
        }
    }

    private func showToast(_ msg: String) {
        toastWorkItem?.cancel()
        toastLabel.text = msg
        toastView.isHidden = false
        let item = DispatchWorkItem { [weak self] in self?.toastView.isHidden = true }
        toastWorkItem = item
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.4, execute: item)
    }

    // ==================== UI BUILDERS (OBSIDIAN & GOLD) ====================

    private func buildHUD() {
        hudContainer.translatesAutoresizingMaskIntoConstraints = false
        hudContainer.isHidden = true
        view.addSubview(hudContainer)
        NSLayoutConstraint.activate([
            hudContainer.topAnchor.constraint(equalTo: view.safeAreaLayoutGuide.topAnchor),
            hudContainer.bottomAnchor.constraint(equalTo: view.safeAreaLayoutGuide.bottomAnchor),
            hudContainer.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            hudContainer.trailingAnchor.constraint(equalTo: view.trailingAnchor)
        ])

        // Slim Top Pill
        let topBar = makeCard(color: colPanelDark, radius: 14)
        hudContainer.addSubview(topBar)
        NSLayoutConstraint.activate([
            topBar.topAnchor.constraint(equalTo: hudContainer.topAnchor, constant: 10),
            topBar.leadingAnchor.constraint(equalTo: hudContainer.leadingAnchor, constant: 14),
            topBar.trailingAnchor.constraint(equalTo: hudContainer.trailingAnchor, constant: -14),
            topBar.heightAnchor.constraint(equalToConstant: 52)
        ])

        connDot.translatesAutoresizingMaskIntoConstraints = false
        connDot.layer.cornerRadius = 5
        connDot.backgroundColor = colTextGold
        topBar.addSubview(connDot)

        sideLabel.translatesAutoresizingMaskIntoConstraints = false
        sideLabel.font = .boldSystemFont(ofSize: 15)
        sideLabel.textColor = colTextIvory
        sideLabel.text = "БЕЛЫЕ"
        topBar.addSubview(sideLabel)

        turnPill.translatesAutoresizingMaskIntoConstraints = false
        turnPill.layer.cornerRadius = 10
        turnPill.backgroundColor = colButtonAccent
        topBar.addSubview(turnPill)

        turnLabel.translatesAutoresizingMaskIntoConstraints = false
        turnLabel.font = .boldSystemFont(ofSize: 14)
        turnLabel.textAlignment = .center
        turnLabel.textColor = colTextDark
        turnPill.addSubview(turnLabel)

        NSLayoutConstraint.activate([
            connDot.leadingAnchor.constraint(equalTo: topBar.leadingAnchor, constant: 14),
            connDot.centerYAnchor.constraint(equalTo: topBar.centerYAnchor),
            connDot.widthAnchor.constraint(equalToConstant: 10),
            connDot.heightAnchor.constraint(equalToConstant: 10),

            sideLabel.leadingAnchor.constraint(equalTo: connDot.trailingAnchor, constant: 8),
            sideLabel.centerYAnchor.constraint(equalTo: topBar.centerYAnchor),

            turnPill.trailingAnchor.constraint(equalTo: topBar.trailingAnchor, constant: -8),
            turnPill.centerYAnchor.constraint(equalTo: topBar.centerYAnchor),
            turnPill.heightAnchor.constraint(equalToConstant: 36),
            turnPill.widthAnchor.constraint(equalTo: topBar.widthAnchor, multiplier: 0.56),

            turnLabel.topAnchor.constraint(equalTo: turnPill.topAnchor),
            turnLabel.bottomAnchor.constraint(equalTo: turnPill.bottomAnchor),
            turnLabel.leadingAnchor.constraint(equalTo: turnPill.leadingAnchor, constant: 6),
            turnLabel.trailingAnchor.constraint(equalTo: turnPill.trailingAnchor, constant: -6)
        ])

        // Single Unified Bottom Row (4 Buttons in Obsidian & Gold!)
        let dock = makeCard(color: colPanelDark, radius: 14)
        hudContainer.addSubview(dock)
        NSLayoutConstraint.activate([
            dock.bottomAnchor.constraint(equalTo: hudContainer.bottomAnchor, constant: -10),
            dock.leadingAnchor.constraint(equalTo: hudContainer.leadingAnchor, constant: 14),
            dock.trailingAnchor.constraint(equalTo: hudContainer.trailingAnchor, constant: -14),
            dock.heightAnchor.constraint(equalToConstant: 56)
        ])

        let bVideo = makeButton("Видео", bg: colButtonUnified, fg: colTextIvory, action: #selector(tapOpenVideo))
        styleButton(lockButton, title: "Без метки", bg: colButtonUnified, fg: colTextGold, action: #selector(tapLockOrDemo))
        let bSide  = makeButton("Сторона", bg: colButtonUnified, fg: colTextIvory, action: #selector(tapSwitchSide))
        let bReset = makeButton("Заново", bg: colButtonUnified, fg: colTextIvory, action: #selector(tapResetGame))

        let stack = UIStackView(arrangedSubviews: [bVideo, lockButton, bSide, bReset])
        stack.translatesAutoresizingMaskIntoConstraints = false
        stack.axis = .horizontal
        stack.distribution = .fillEqually
        stack.spacing = 8
        dock.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.topAnchor.constraint(equalTo: dock.topAnchor, constant: 8),
            stack.bottomAnchor.constraint(equalTo: dock.bottomAnchor, constant: -8),
            stack.leadingAnchor.constraint(equalTo: dock.leadingAnchor, constant: 8),
            stack.trailingAnchor.constraint(equalTo: dock.trailingAnchor, constant: -8)
        ])
    }

    private func buildScanPrompt() {
        scanPrompt.translatesAutoresizingMaskIntoConstraints = false
        scanPrompt.backgroundColor = colPanelDark
        scanPrompt.layer.cornerRadius = 16
        scanPrompt.isHidden = true
        view.addSubview(scanPrompt)

        let lbl = UILabel()
        lbl.translatesAutoresizingMaskIntoConstraints = false
        lbl.text = "Наведите камеру на ч/б маркер"
        lbl.font = .boldSystemFont(ofSize: 16)
        lbl.textColor = colTextIvory
        lbl.textAlignment = .center
        scanPrompt.addSubview(lbl)

        let btn = makeButton("Открыть доску без метки", bg: colButtonAccent, fg: colTextDark, action: #selector(tapToggleDemo))
        scanPrompt.addSubview(btn)

        NSLayoutConstraint.activate([
            scanPrompt.centerXAnchor.constraint(equalTo: view.centerXAnchor),
            scanPrompt.centerYAnchor.constraint(equalTo: view.centerYAnchor),
            scanPrompt.widthAnchor.constraint(equalTo: view.widthAnchor, multiplier: 0.80),

            lbl.topAnchor.constraint(equalTo: scanPrompt.topAnchor, constant: 18),
            lbl.leadingAnchor.constraint(equalTo: scanPrompt.leadingAnchor, constant: 14),
            lbl.trailingAnchor.constraint(equalTo: scanPrompt.trailingAnchor, constant: -14),

            btn.topAnchor.constraint(equalTo: lbl.bottomAnchor, constant: 14),
            btn.leadingAnchor.constraint(equalTo: scanPrompt.leadingAnchor, constant: 20),
            btn.trailingAnchor.constraint(equalTo: scanPrompt.trailingAnchor, constant: -20),
            btn.heightAnchor.constraint(equalToConstant: 46),
            btn.bottomAnchor.constraint(equalTo: scanPrompt.bottomAnchor, constant: -18)
        ])
    }

    private func buildSideModal() {
        sideModal.translatesAutoresizingMaskIntoConstraints = false
        sideModal.backgroundColor = UIColor(red: 0.04, green: 0.06, blue: 0.10, alpha: 0.86)
        view.addSubview(sideModal)
        pinFull(sideModal, to: view)

        let card = makeCard(color: colCardSurface, radius: 20)
        sideModal.addSubview(card)

        let title = UILabel()
        title.translatesAutoresizingMaskIntoConstraints = false
        title.text = "AR CHESS"
        title.font = .boldSystemFont(ofSize: 30)
        title.textColor = colTextGold
        title.textAlignment = .center

        sideConnLabel.translatesAutoresizingMaskIntoConstraints = false
        sideConnLabel.text = "Firebase Online"
        sideConnLabel.font = .systemFont(ofSize: 14)
        sideConnLabel.textColor = colTextMuted
        sideConnLabel.textAlignment = .center

        let wBtn = makeButton("БЕЛЫЕ", bg: colIvorySurface, fg: colTextDark, action: #selector(tapWhite), fontSize: 20)
        whiteStatusLabel.translatesAutoresizingMaskIntoConstraints = false
        whiteStatusLabel.font = .boldSystemFont(ofSize: 12)
        whiteStatusLabel.textAlignment = .center
        wBtn.addSubview(whiteStatusLabel)

        let bBtn = makeButton("ЧЕРНЫЕ", bg: colButtonUnified, fg: colTextGold, action: #selector(tapBlack), fontSize: 20)
        blackStatusLabel.translatesAutoresizingMaskIntoConstraints = false
        blackStatusLabel.font = .boldSystemFont(ofSize: 12)
        blackStatusLabel.textAlignment = .center
        bBtn.addSubview(blackStatusLabel)

        sideInfoLabel.translatesAutoresizingMaskIntoConstraints = false
        sideInfoLabel.font = .systemFont(ofSize: 13)
        sideInfoLabel.textColor = colTextGold
        sideInfoLabel.textAlignment = .center
        sideInfoLabel.numberOfLines = 2

        let vidBtn = makeButton("Видео", bg: colButtonUnified, fg: colTextGold, action: #selector(tapOpenVideo))
        let rstBtn = makeButton("Сбросить", bg: colButtonUnified, fg: colTextIvory, action: #selector(tapResetSlots))
        let footer = UIStackView(arrangedSubviews: [vidBtn, rstBtn])
        footer.translatesAutoresizingMaskIntoConstraints = false
        footer.axis = .horizontal
        footer.distribution = .fillEqually
        footer.spacing = 10

        for sub in [title, sideConnLabel, wBtn, bBtn, sideInfoLabel, footer] { card.addSubview(sub) }

        NSLayoutConstraint.activate([
            card.centerXAnchor.constraint(equalTo: sideModal.centerXAnchor),
            card.centerYAnchor.constraint(equalTo: sideModal.centerYAnchor),
            card.widthAnchor.constraint(equalTo: sideModal.widthAnchor, multiplier: 0.84),

            title.topAnchor.constraint(equalTo: card.topAnchor, constant: 24),
            title.centerXAnchor.constraint(equalTo: card.centerXAnchor),

            sideConnLabel.topAnchor.constraint(equalTo: title.bottomAnchor, constant: 6),
            sideConnLabel.leadingAnchor.constraint(equalTo: card.leadingAnchor, constant: 16),
            sideConnLabel.trailingAnchor.constraint(equalTo: card.trailingAnchor, constant: -16),

            wBtn.topAnchor.constraint(equalTo: sideConnLabel.bottomAnchor, constant: 22),
            wBtn.leadingAnchor.constraint(equalTo: card.leadingAnchor, constant: 20),
            wBtn.trailingAnchor.constraint(equalTo: card.trailingAnchor, constant: -20),
            wBtn.heightAnchor.constraint(equalToConstant: 72),

            whiteStatusLabel.bottomAnchor.constraint(equalTo: wBtn.bottomAnchor, constant: -6),
            whiteStatusLabel.centerXAnchor.constraint(equalTo: wBtn.centerXAnchor),

            bBtn.topAnchor.constraint(equalTo: wBtn.bottomAnchor, constant: 14),
            bBtn.leadingAnchor.constraint(equalTo: card.leadingAnchor, constant: 20),
            bBtn.trailingAnchor.constraint(equalTo: card.trailingAnchor, constant: -20),
            bBtn.heightAnchor.constraint(equalToConstant: 72),

            blackStatusLabel.bottomAnchor.constraint(equalTo: bBtn.bottomAnchor, constant: -6),
            blackStatusLabel.centerXAnchor.constraint(equalTo: bBtn.centerXAnchor),

            sideInfoLabel.topAnchor.constraint(equalTo: bBtn.bottomAnchor, constant: 12),
            sideInfoLabel.leadingAnchor.constraint(equalTo: card.leadingAnchor, constant: 16),
            sideInfoLabel.trailingAnchor.constraint(equalTo: card.trailingAnchor, constant: -16),

            footer.topAnchor.constraint(equalTo: sideInfoLabel.bottomAnchor, constant: 14),
            footer.leadingAnchor.constraint(equalTo: card.leadingAnchor, constant: 20),
            footer.trailingAnchor.constraint(equalTo: card.trailingAnchor, constant: -20),
            footer.heightAnchor.constraint(equalToConstant: 46),
            footer.bottomAnchor.constraint(equalTo: card.bottomAnchor, constant: -20)
        ])
    }

    private func buildVideoModal() {
        videoModal.translatesAutoresizingMaskIntoConstraints = false
        videoModal.backgroundColor = UIColor(red: 0.03, green: 0.04, blue: 0.08, alpha: 0.92)
        videoModal.isHidden = true
        view.addSubview(videoModal)
        pinFull(videoModal, to: view)

        let card = makeCard(color: colCardSurface, radius: 18)
        videoModal.addSubview(card)

        videoHostView.translatesAutoresizingMaskIntoConstraints = false
        videoHostView.backgroundColor = .black
        videoHostView.layer.cornerRadius = 10
        videoHostView.clipsToBounds = true
        card.addSubview(videoHostView)

        if let url = Bundle.main.url(forResource: "ARChessIntro", withExtension: "mp4") {
            let item = AVPlayerItem(url: url)
            let player = AVPlayer(playerItem: item)
            player.actionAtItemEnd = .none
            self.modalVideoPlayer = player
            self.modalVideoObserver = NotificationCenter.default.addObserver(
                forName: .AVPlayerItemDidPlayToEndTime,
                object: item,
                queue: .main
            ) { [weak player] _ in
                player?.seek(to: .zero)
                player?.play()
            }
            let layer = AVPlayerLayer(player: player)
            layer.videoGravity = .resizeAspect
            videoHostView.layer.addSublayer(layer)
            modalVideoLayer = layer
        }

        styleButton(videoPlayPauseBtn, title: "Пауза", bg: colButtonAccent, fg: colTextDark, action: #selector(tapVideoPlayPause))
        let closeBtn = makeButton("Закрыть", bg: colButtonUnified, fg: colTextIvory, action: #selector(tapCloseVideo))
        let row = UIStackView(arrangedSubviews: [videoPlayPauseBtn, closeBtn])
        row.translatesAutoresizingMaskIntoConstraints = false
        row.axis = .horizontal
        row.distribution = .fillEqually
        row.spacing = 10
        card.addSubview(row)

        NSLayoutConstraint.activate([
            card.centerXAnchor.constraint(equalTo: videoModal.centerXAnchor),
            card.centerYAnchor.constraint(equalTo: videoModal.centerYAnchor),
            card.widthAnchor.constraint(equalTo: videoModal.widthAnchor, multiplier: 0.90),

            videoHostView.topAnchor.constraint(equalTo: card.topAnchor, constant: 14),
            videoHostView.leadingAnchor.constraint(equalTo: card.leadingAnchor, constant: 14),
            videoHostView.trailingAnchor.constraint(equalTo: card.trailingAnchor, constant: -14),
            videoHostView.heightAnchor.constraint(equalTo: videoHostView.widthAnchor, multiplier: 9.0 / 16.0),

            row.topAnchor.constraint(equalTo: videoHostView.bottomAnchor, constant: 14),
            row.leadingAnchor.constraint(equalTo: card.leadingAnchor, constant: 14),
            row.trailingAnchor.constraint(equalTo: card.trailingAnchor, constant: -14),
            row.heightAnchor.constraint(equalToConstant: 46),
            row.bottomAnchor.constraint(equalTo: card.bottomAnchor, constant: -14)
        ])
    }

    private func buildPromoModal() {
        promoModal.translatesAutoresizingMaskIntoConstraints = false
        promoModal.backgroundColor = UIColor(red: 0.03, green: 0.04, blue: 0.08, alpha: 0.85)
        promoModal.isHidden = true
        view.addSubview(promoModal)
        pinFull(promoModal, to: view)

        let card = makeCard(color: colCardSurface, radius: 18)
        promoModal.addSubview(card)

        let title = UILabel()
        title.translatesAutoresizingMaskIntoConstraints = false
        title.text = "ВЫБЕРИТЕ ФИГУРУ"
        title.font = .boldSystemFont(ofSize: 18)
        title.textColor = colTextGold
        title.textAlignment = .center
        card.addSubview(title)

        let r1 = UIStackView(arrangedSubviews: [
            makeButton("Ферзь", bg: colButtonAccent, fg: colTextDark, action: #selector(tapPromoQueen)),
            makeButton("Ладья", bg: colButtonUnified, fg: colTextIvory, action: #selector(tapPromoRook))
        ])
        r1.translatesAutoresizingMaskIntoConstraints = false
        r1.axis = .horizontal; r1.distribution = .fillEqually; r1.spacing = 10

        let r2 = UIStackView(arrangedSubviews: [
            makeButton("Слон", bg: colButtonUnified, fg: colTextIvory, action: #selector(tapPromoBishop)),
            makeButton("Конь", bg: colButtonUnified, fg: colTextIvory, action: #selector(tapPromoKnight))
        ])
        r2.translatesAutoresizingMaskIntoConstraints = false
        r2.axis = .horizontal; r2.distribution = .fillEqually; r2.spacing = 10

        card.addSubview(r1)
        card.addSubview(r2)

        NSLayoutConstraint.activate([
            card.centerXAnchor.constraint(equalTo: promoModal.centerXAnchor),
            card.centerYAnchor.constraint(equalTo: promoModal.centerYAnchor),
            card.widthAnchor.constraint(equalTo: promoModal.widthAnchor, multiplier: 0.82),

            title.topAnchor.constraint(equalTo: card.topAnchor, constant: 18),
            title.centerXAnchor.constraint(equalTo: card.centerXAnchor),

            r1.topAnchor.constraint(equalTo: title.bottomAnchor, constant: 16),
            r1.leadingAnchor.constraint(equalTo: card.leadingAnchor, constant: 16),
            r1.trailingAnchor.constraint(equalTo: card.trailingAnchor, constant: -16),
            r1.heightAnchor.constraint(equalToConstant: 48),

            r2.topAnchor.constraint(equalTo: r1.bottomAnchor, constant: 10),
            r2.leadingAnchor.constraint(equalTo: card.leadingAnchor, constant: 16),
            r2.trailingAnchor.constraint(equalTo: card.trailingAnchor, constant: -16),
            r2.heightAnchor.constraint(equalToConstant: 48),
            r2.bottomAnchor.constraint(equalTo: card.bottomAnchor, constant: -18)
        ])
    }

    private func buildGameOverModal() {
        gameOverModal.translatesAutoresizingMaskIntoConstraints = false
        gameOverModal.backgroundColor = UIColor(red: 0.03, green: 0.04, blue: 0.08, alpha: 0.86)
        gameOverModal.isHidden = true
        view.addSubview(gameOverModal)
        pinFull(gameOverModal, to: view)

        let card = makeCard(color: colCardSurface, radius: 18)
        gameOverModal.addSubview(card)

        gameOverTitle.translatesAutoresizingMaskIntoConstraints = false
        gameOverTitle.font = .boldSystemFont(ofSize: 24)
        gameOverTitle.textColor = colTextGold
        gameOverTitle.textAlignment = .center

        gameOverSubtitle.translatesAutoresizingMaskIntoConstraints = false
        gameOverSubtitle.font = .systemFont(ofSize: 16)
        gameOverSubtitle.textColor = colTextIvory
        gameOverSubtitle.textAlignment = .center

        let row = UIStackView(arrangedSubviews: [
            makeButton("Заново", bg: colButtonAccent, fg: colTextDark, action: #selector(tapResetGame)),
            makeButton("Закрыть", bg: colButtonUnified, fg: colTextIvory, action: #selector(tapCloseGameOver))
        ])
        row.translatesAutoresizingMaskIntoConstraints = false
        row.axis = .horizontal; row.distribution = .fillEqually; row.spacing = 10

        card.addSubview(gameOverTitle)
        card.addSubview(gameOverSubtitle)
        card.addSubview(row)

        NSLayoutConstraint.activate([
            card.centerXAnchor.constraint(equalTo: gameOverModal.centerXAnchor),
            card.centerYAnchor.constraint(equalTo: gameOverModal.centerYAnchor),
            card.widthAnchor.constraint(equalTo: gameOverModal.widthAnchor, multiplier: 0.82),

            gameOverTitle.topAnchor.constraint(equalTo: card.topAnchor, constant: 22),
            gameOverTitle.centerXAnchor.constraint(equalTo: card.centerXAnchor),

            gameOverSubtitle.topAnchor.constraint(equalTo: gameOverTitle.bottomAnchor, constant: 10),
            gameOverSubtitle.centerXAnchor.constraint(equalTo: card.centerXAnchor),

            row.topAnchor.constraint(equalTo: gameOverSubtitle.bottomAnchor, constant: 20),
            row.leadingAnchor.constraint(equalTo: card.leadingAnchor, constant: 16),
            row.trailingAnchor.constraint(equalTo: card.trailingAnchor, constant: -16),
            row.heightAnchor.constraint(equalToConstant: 46),
            row.bottomAnchor.constraint(equalTo: card.bottomAnchor, constant: -18)
        ])
    }

    private func buildToast() {
        toastView.translatesAutoresizingMaskIntoConstraints = false
        toastView.backgroundColor = colPanelDark
        toastView.layer.cornerRadius = 12
        toastView.isHidden = true
        toastView.isUserInteractionEnabled = false
        view.addSubview(toastView)

        toastLabel.translatesAutoresizingMaskIntoConstraints = false
        toastLabel.font = .boldSystemFont(ofSize: 13)
        toastLabel.textColor = colTextGold
        toastLabel.textAlignment = .center
        toastLabel.numberOfLines = 2
        toastView.addSubview(toastLabel)

        NSLayoutConstraint.activate([
            toastView.topAnchor.constraint(equalTo: view.safeAreaLayoutGuide.topAnchor, constant: 70),
            toastView.centerXAnchor.constraint(equalTo: view.centerXAnchor),
            toastView.widthAnchor.constraint(lessThanOrEqualTo: view.widthAnchor, multiplier: 0.86),

            toastLabel.topAnchor.constraint(equalTo: toastView.topAnchor, constant: 8),
            toastLabel.bottomAnchor.constraint(equalTo: toastView.bottomAnchor, constant: -8),
            toastLabel.leadingAnchor.constraint(equalTo: toastView.leadingAnchor, constant: 14),
            toastLabel.trailingAnchor.constraint(equalTo: toastView.trailingAnchor, constant: -14)
        ])
    }

    // ==================== HELPERS ====================

    private func makeCard(color: UIColor, radius: CGFloat) -> UIView {
        let v = UIView()
        v.translatesAutoresizingMaskIntoConstraints = false
        v.backgroundColor = color
        v.layer.cornerRadius = radius
        return v
    }

    private func makeButton(_ title: String, bg: UIColor, fg: UIColor, action: Selector, fontSize: CGFloat = 14) -> UIButton {
        let b = UIButton(type: .system)
        styleButton(b, title: title, bg: bg, fg: fg, action: action, fontSize: fontSize)
        return b
    }

    private func styleButton(_ b: UIButton, title: String, bg: UIColor, fg: UIColor, action: Selector, fontSize: CGFloat = 14) {
        b.translatesAutoresizingMaskIntoConstraints = false
        b.setTitle(title, for: .normal)
        b.backgroundColor = bg
        b.setTitleColor(fg, for: .normal)
        b.titleLabel?.font = .boldSystemFont(ofSize: fontSize)
        b.layer.cornerRadius = 10
        b.addTarget(self, action: action, for: .touchUpInside)
    }

    private func pinFull(_ child: UIView, to parent: UIView) {
        NSLayoutConstraint.activate([
            child.topAnchor.constraint(equalTo: parent.topAnchor),
            child.bottomAnchor.constraint(equalTo: parent.bottomAnchor),
            child.leadingAnchor.constraint(equalTo: parent.leadingAnchor),
            child.trailingAnchor.constraint(equalTo: parent.trailingAnchor)
        ])
    }
}
