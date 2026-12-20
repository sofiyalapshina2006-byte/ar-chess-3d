import Foundation

struct FirebaseGameStateDto: Codable {
    var board64: String
    var turn: String
    var castling: String
    var enPassant: String
    var moveNumber: Int
    var lastFrom: String
    var lastTo: String
    var lastNotation: String
    var whitePlayerId: String
    var blackPlayerId: String
    var version: Int
    var updatedAt: Int64

    func turnColor() -> PieceColor {
        turn.lowercased() == "black" ? .black : .white
    }

    static func initial(whiteId: String = "", blackId: String = "") -> FirebaseGameStateDto {
        FirebaseGameStateDto(
            board64: ChessEngine.initialBoardString,
            turn: "white",
            castling: "KQkq",
            enPassant: "--",
            moveNumber: 1,
            lastFrom: "--",
            lastTo: "--",
            lastNotation: "",
            whitePlayerId: whiteId,
            blackPlayerId: blackId,
            version: 1,
            updatedAt: Int64(Date().timeIntervalSince1970 * 1000.0)
        )
    }

    static func fromEngine(_ engine: ChessEngine, whiteId: String, blackId: String, nextVersion: Int) -> FirebaseGameStateDto {
        FirebaseGameStateDto(
            board64: engine.serializeBoard(),
            turn: engine.currentTurn == .black ? "black" : "white",
            castling: engine.castlingRights,
            enPassant: engine.enPassantTarget.isValid ? engine.enPassantTarget.toAlgebraic() : "--",
            moveNumber: engine.moveNumber,
            lastFrom: engine.lastMoveFrom.isValid ? engine.lastMoveFrom.toAlgebraic() : "--",
            lastTo: engine.lastMoveTo.isValid ? engine.lastMoveTo.toAlgebraic() : "--",
            lastNotation: engine.lastMoveNotation,
            whitePlayerId: whiteId,
            blackPlayerId: blackId,
            version: nextVersion,
            updatedAt: Int64(Date().timeIntervalSince1970 * 1000.0)
        )
    }
}

final class FirebaseChessService {
    private let databaseUrl = "https://ar-chess-3d-default-rtdb.firebaseio.com"
    private let roomId = "chess_match_1"
    private let prefPlayerIdKey = "ARChess_iOS_PlayerId"

    let localPlayerId: String
    private(set) var latestState: FirebaseGameStateDto = .initial()
    private(set) var isConnected: Bool = false
    private(set) var statusMessage: String = "Подключение к Firebase..."

    var onStateReceived: ((FirebaseGameStateDto, Bool) -> Void)?
    var onConnectionChanged: ((Bool, String) -> Void)?

    private var pollTimer: Timer?
    private var isFetching: Bool = false
    private var lastAppliedVersion: Int = -1
    private var hasReceivedInitial: Bool = false

    private var endpointUrl: URL {
        URL(string: "\(databaseUrl)/games/\(roomId).json")!
    }

    init() {
        if let saved = UserDefaults.standard.string(forKey: prefPlayerIdKey), !saved.isEmpty {
            localPlayerId = saved
        } else {
            let shortId = String(UUID().uuidString.replacingOccurrences(of: "-", with: "").prefix(8)).lowercased()
            localPlayerId = "ios_\(shortId)"
            UserDefaults.standard.set(localPlayerId, forKey: prefPlayerIdKey)
        }
    }

    func startSync() {
        stopSync()
        fetchState()
        pollTimer = Timer.scheduledTimer(withTimeInterval: 0.65, repeats: true) { [weak self] _ in
            self?.fetchState()
        }
    }

    func stopSync() {
        pollTimer?.invalidate()
        pollTimer = nil
    }

    func claimSide(_ side: PieceColor, completion: @escaping (Bool, String) -> Void) {
        guard side != .none else {
            completion(false, "Выберите Белых или Черных")
            return
        }

        var req = URLRequest(url: endpointUrl)
        req.httpMethod = "GET"
        req.timeoutInterval = 8

        URLSession.shared.dataTask(with: req) { [weak self] data, _, err in
            guard let self = self else { return }
            if let err = err {
                DispatchQueue.main.async { completion(false, "Нет связи с Firebase: \(err.localizedDescription)") }
                return
            }

            var state: FirebaseGameStateDto
            if let data = data,
               let text = String(data: data, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines),
               !text.isEmpty, text != "null",
               let parsed = try? JSONDecoder().decode(FirebaseGameStateDto.self, from: data),
               parsed.board64.count == 64 {
                state = parsed
            } else {
                state = .initial()
            }

            let takenByOther: Bool
            if side == .white {
                takenByOther = !state.whitePlayerId.isEmpty && state.whitePlayerId != self.localPlayerId
            } else {
                takenByOther = !state.blackPlayerId.isEmpty && state.blackPlayerId != self.localPlayerId
            }

            if takenByOther {
                let name = (side == .white) ? "Белые" : "Черные"
                DispatchQueue.main.async {
                    completion(false, "Сторона «\(name)» уже занята! Выберите свободную или нажмите «Сбросить».")
                }
                return
            }

            if side == .white {
                state.whitePlayerId = self.localPlayerId
                if state.blackPlayerId == self.localPlayerId { state.blackPlayerId = "" }
            } else {
                state.blackPlayerId = self.localPlayerId
                if state.whitePlayerId == self.localPlayerId { state.whitePlayerId = "" }
            }
            state.version = max(1, state.version + 1)
            state.updatedAt = Int64(Date().timeIntervalSince1970 * 1000.0)

            self.putState(state) { ok in
                DispatchQueue.main.async {
                    if ok {
                        self.latestState = state
                        self.lastAppliedVersion = state.version
                        self.onStateReceived?(state, true)
                        completion(true, side == .white ? "Вы играете за Белых!" : "Вы играете за Черных!")
                    } else {
                        completion(false, "Не удалось сохранить выбор в Firebase")
                    }
                }
            }
        }.resume()
    }

    func pushBoardState(_ engine: ChessEngine, completion: ((Bool) -> Void)? = nil) {
        let nextVer = latestState.version + 1
        let dto = FirebaseGameStateDto.fromEngine(
            engine,
            whiteId: latestState.whitePlayerId,
            blackId: latestState.blackPlayerId,
            nextVersion: nextVer
        )
        latestState = dto
        lastAppliedVersion = dto.version
        putState(dto) { ok in
            DispatchQueue.main.async { completion?(ok) }
        }
    }

    func resetRoomGame(clearPlayerSlots: Bool, completion: ((Bool) -> Void)? = nil) {
        let wId = clearPlayerSlots ? "" : latestState.whitePlayerId
        let bId = clearPlayerSlots ? "" : latestState.blackPlayerId
        var fresh = FirebaseGameStateDto.initial(whiteId: wId, blackId: bId)
        fresh.version = latestState.version + 1
        latestState = fresh
        lastAppliedVersion = fresh.version
        putState(fresh) { [weak self] ok in
            DispatchQueue.main.async {
                if ok { self?.onStateReceived?(fresh, true) }
                completion?(ok)
            }
        }
    }

    private func fetchState() {
        guard !isFetching else { return }
        isFetching = true

        var req = URLRequest(url: endpointUrl)
        req.httpMethod = "GET"
        req.timeoutInterval = 6

        URLSession.shared.dataTask(with: req) { [weak self] data, _, err in
            guard let self = self else { return }

            if err != nil {
                DispatchQueue.main.async {
                    self.isFetching = false
                    self.updateConnection(false, "Ожидание сети Firebase...")
                }
                return
            }

            let text = data.flatMap { String(data: $0, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines) }
            let parsedDto: FirebaseGameStateDto? = data.flatMap {
                try? JSONDecoder().decode(FirebaseGameStateDto.self, from: $0)
            }

            DispatchQueue.main.async {
                self.isFetching = false
                self.updateConnection(true, "Firebase Online")

                guard let text = text else { return }

                if text.isEmpty || text == "null" {
                    let initState = FirebaseGameStateDto.initial()
                    self.putState(initState, completion: nil)
                    return
                }

                guard let dto = parsedDto, dto.board64.count == 64 else { return }

                let changed = dto.version != self.lastAppliedVersion ||
                    dto.board64 != self.latestState.board64 ||
                    dto.whitePlayerId != self.latestState.whitePlayerId ||
                    dto.blackPlayerId != self.latestState.blackPlayerId

                self.latestState = dto
                if changed || !self.hasReceivedInitial {
                    let isInit = !self.hasReceivedInitial
                    self.hasReceivedInitial = true
                    self.lastAppliedVersion = dto.version
                    self.onStateReceived?(dto, isInit)
                }
            }
        }.resume()
    }

    private func putState(_ dto: FirebaseGameStateDto, completion: ((Bool) -> Void)?) {
        guard let body = try? JSONEncoder().encode(dto) else {
            completion?(false)
            return
        }
        var req = URLRequest(url: endpointUrl)
        req.httpMethod = "PUT"
        req.httpBody = body
        req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        req.timeoutInterval = 8

        URLSession.shared.dataTask(with: req) { [weak self] _, resp, err in
            let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
            let ok = (err == nil && code >= 200 && code < 300)
            if ok {
                self?.updateConnection(true, "Firebase Online")
            } else {
                self?.updateConnection(false, "Ошибка сети Firebase")
            }
            completion?(ok)
        }.resume()
    }

    private func updateConnection(_ connected: Bool, _ msg: String) {
        if connected == isConnected && msg == statusMessage { return }
        isConnected = connected
        statusMessage = msg
        DispatchQueue.main.async { [weak self] in
            self?.onConnectionChanged?(connected, msg)
        }
    }
}
