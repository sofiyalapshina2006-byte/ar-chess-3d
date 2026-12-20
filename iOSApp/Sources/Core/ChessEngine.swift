import Foundation

enum PieceColor: Int {
    case none = 0
    case white = 1
    case black = 2

    var opponent: PieceColor {
        switch self {
        case .white: return .black
        case .black: return .white
        case .none: return .none
        }
    }
}

enum PieceType: Int {
    case none = 0
    case pawn = 1
    case rook = 2
    case knight = 3
    case bishop = 4
    case queen = 5
    case king = 6
}

enum GameStatus: Int {
    case playing = 0
    case check = 1
    case checkmateWhiteWins = 2
    case checkmateBlackWins = 3
    case stalemate = 4
}

struct BoardCoord: Equatable, Hashable {
    var file: Int // 0..7 (a..h)
    var rank: Int // 0..7 (1..8)

    static let invalid = BoardCoord(file: -1, rank: -1)
    var isValid: Bool { file >= 0 && file < 8 && rank >= 0 && rank < 8 }

    func toAlgebraic() -> String {
        guard isValid else { return "--" }
        let scalars = UnicodeScalar(97 + file)!
        return "\(Character(scalars))\(rank + 1)"
    }

    static func fromAlgebraic(_ s: String) -> BoardCoord {
        let chars = Array(s.lowercased())
        guard chars.count >= 2,
              let fAscii = chars[0].asciiValue,
              let rAscii = chars[1].asciiValue else { return .invalid }
        let f = Int(fAscii) - 97
        let r = Int(rAscii) - 49
        let c = BoardCoord(file: f, rank: r)
        return c.isValid ? c : .invalid
    }
}

struct ChessPiece: Equatable {
    var color: PieceColor
    var type: PieceType

    static let empty = ChessPiece(color: .none, type: .none)
    var isEmpty: Bool { color == .none || type == .none }

    func toChar() -> Character {
        guard !isEmpty else { return "." }
        let base: Character
        switch type {
        case .pawn: base = "p"
        case .rook: base = "r"
        case .knight: base = "n"
        case .bishop: base = "b"
        case .queen: base = "q"
        case .king: base = "k"
        case .none: return "."
        }
        return color == .white ? Character(String(base).uppercased()) : base
    }

    static func fromChar(_ ch: Character) -> ChessPiece {
        if ch == "." || ch == " " { return .empty }
        let col: PieceColor = ch.isUppercase ? .white : .black
        let lower = Character(String(ch).lowercased())
        let t: PieceType
        switch lower {
        case "p": t = .pawn
        case "r": t = .rook
        case "n": t = .knight
        case "b": t = .bishop
        case "q": t = .queen
        case "k": t = .king
        default: t = .none
        }
        return t == .none ? .empty : ChessPiece(color: col, type: t)
    }
}

struct ChessMove {
    var from: BoardCoord
    var to: BoardCoord
    var promotion: PieceType = .none
    var isCapture: Bool = false
    var isCastleKingSide: Bool = false
    var isCastleQueenSide: Bool = false
    var isEnPassant: Bool = false

    func toNotation() -> String {
        var s = "\(from.toAlgebraic())-\(to.toAlgebraic())"
        if promotion != .none {
            let p: String
            switch promotion {
            case .queen: p = "Q"
            case .rook: p = "R"
            case .bishop: p = "B"
            case .knight: p = "N"
            default: p = ""
            }
            if !p.isEmpty { s += "=\(p)" }
        }
        return s
    }
}

final class ChessEngine {
    static let initialBoardString =
        "RNBQKBNR" +
        "PPPPPPPP" +
        "........" +
        "........" +
        "........" +
        "........" +
        "pppppppp" +
        "rnbqkbnr"

    private var board: [ChessPiece] = Array(repeating: .empty, count: 64)

    private(set) var currentTurn: PieceColor = .white
    private(set) var status: GameStatus = .playing
    private(set) var castlingRights: String = "KQkq"
    private(set) var enPassantTarget: BoardCoord = .invalid
    private(set) var moveNumber: Int = 1
    private(set) var lastMoveFrom: BoardCoord = .invalid
    private(set) var lastMoveTo: BoardCoord = .invalid
    private(set) var lastMoveNotation: String = ""

    init() {
        resetBoard()
    }

    func resetBoard() {
        loadState(
            board64: ChessEngine.initialBoardString,
            turn: .white,
            castling: "KQkq",
            enPassantAlg: "--",
            moveNumber: 1,
            lastFromAlg: "--",
            lastToAlg: "--",
            lastNotation: ""
        )
    }

    func getPiece(file: Int, rank: Int) -> ChessPiece {
        guard file >= 0 && file < 8 && rank >= 0 && rank < 8 else { return .empty }
        return board[rank * 8 + file]
    }

    func getPiece(_ coord: BoardCoord) -> ChessPiece {
        getPiece(file: coord.file, rank: coord.rank)
    }

    private func setPiece(file: Int, rank: Int, _ piece: ChessPiece) {
        board[rank * 8 + file] = piece
    }

    func serializeBoard() -> String {
        String(board.map { $0.toChar() })
    }

    func loadState(
        board64: String,
        turn: PieceColor,
        castling: String,
        enPassantAlg: String,
        moveNumber: Int,
        lastFromAlg: String,
        lastToAlg: String,
        lastNotation: String
    ) {
        let chars = Array(board64.count == 64 ? board64 : ChessEngine.initialBoardString)
        for i in 0..<64 {
            board[i] = ChessPiece.fromChar(chars[i])
        }
        self.currentTurn = (turn == .black) ? .black : .white
        self.castlingRights = castling.isEmpty ? "-" : castling
        self.enPassantTarget = BoardCoord.fromAlgebraic(enPassantAlg)
        self.moveNumber = max(1, moveNumber)
        self.lastMoveFrom = BoardCoord.fromAlgebraic(lastFromAlg)
        self.lastMoveTo = BoardCoord.fromAlgebraic(lastToAlg)
        self.lastMoveNotation = lastNotation
        updateGameStatus()
    }

    func isPromotionMove(from: BoardCoord, to: BoardCoord) -> Bool {
        let p = getPiece(from)
        guard p.type == .pawn else { return false }
        return (p.color == .white && to.rank == 7) || (p.color == .black && to.rank == 0)
    }

    func getLegalMoves(for from: BoardCoord) -> [ChessMove] {
        let piece = getPiece(from)
        guard !piece.isEmpty && piece.color == currentTurn else { return [] }
        let pseudo = generatePseudoLegalMoves(from: from, piece: piece)
        return pseudo.filter { !leavesKingInCheck($0, moverColor: piece.color) }
    }

    func tryMakeMove(from: BoardCoord, to: BoardCoord, promotion: PieceType) -> ChessMove? {
        if status == .checkmateWhiteWins || status == .checkmateBlackWins || status == .stalemate {
            return nil
        }
        let legal = getLegalMoves(for: from)
        var matched: ChessMove? = nil
        for m in legal where m.to == to {
            if m.promotion == .none || m.promotion == promotion || (promotion == .none && m.promotion == .queen) {
                matched = m
                if m.promotion == promotion { break }
            }
        }
        guard let move = matched else { return nil }

        applyMoveInternal(move)
        lastMoveFrom = move.from
        lastMoveTo = move.to
        lastMoveNotation = move.toNotation()
        if currentTurn == .black { moveNumber += 1 }
        currentTurn = currentTurn.opponent
        updateGameStatus()
        return move
    }

    func findKing(_ color: PieceColor) -> BoardCoord {
        for r in 0..<8 {
            for f in 0..<8 {
                let p = getPiece(file: f, rank: r)
                if p.color == color && p.type == .king {
                    return BoardCoord(file: f, rank: r)
                }
            }
        }
        return .invalid
    }

    func isKingInCheck(_ color: PieceColor) -> Bool {
        let kp = findKing(color)
        guard kp.isValid else { return false }
        return isSquareAttacked(kp, by: color.opponent)
    }

    private func updateGameStatus() {
        let inCheck = isKingInCheck(currentTurn)
        let hasMove = hasAnyLegalMove(currentTurn)
        if !hasMove {
            if inCheck {
                status = (currentTurn == .white) ? .checkmateBlackWins : .checkmateWhiteWins
            } else {
                status = .stalemate
            }
        } else {
            status = inCheck ? .check : .playing
        }
    }

    private func hasAnyLegalMove(_ color: PieceColor) -> Bool {
        for r in 0..<8 {
            for f in 0..<8 {
                let p = getPiece(file: f, rank: r)
                guard p.color == color else { continue }
                let pseudo = generatePseudoLegalMoves(from: BoardCoord(file: f, rank: r), piece: p)
                for m in pseudo {
                    if !leavesKingInCheck(m, moverColor: color) { return true }
                }
            }
        }
        return false
    }

    private func applyMoveInternal(_ m: ChessMove) {
        let moving = getPiece(m.from)
        let target = getPiece(m.to)

        if m.isEnPassant {
            let capRank = moving.color == .white ? m.to.rank - 1 : m.to.rank + 1
            setPiece(file: m.to.file, rank: capRank, .empty)
        }

        setPiece(file: m.from.file, rank: m.from.rank, .empty)
        if m.promotion != .none {
            setPiece(file: m.to.file, rank: m.to.rank, ChessPiece(color: moving.color, type: m.promotion))
        } else {
            setPiece(file: m.to.file, rank: m.to.rank, moving)
        }

        if m.isCastleKingSide {
            let r = moving.color == .white ? 0 : 7
            setPiece(file: 5, rank: r, getPiece(file: 7, rank: r))
            setPiece(file: 7, rank: r, .empty)
        } else if m.isCastleQueenSide {
            let r = moving.color == .white ? 0 : 7
            setPiece(file: 3, rank: r, getPiece(file: 0, rank: r))
            setPiece(file: 0, rank: r, .empty)
        }

        if moving.type == .pawn && abs(m.to.rank - m.from.rank) == 2 {
            enPassantTarget = BoardCoord(file: m.from.file, rank: (m.from.rank + m.to.rank) / 2)
        } else {
            enPassantTarget = .invalid
        }

        updateCastlingRights(moving: moving, from: m.from, captured: target, to: m.to)
    }

    private func updateCastlingRights(moving: ChessPiece, from: BoardCoord, captured: ChessPiece, to: BoardCoord) {
        var cr = castlingRights
        if moving.type == .king {
            if moving.color == .white {
                cr = cr.replacingOccurrences(of: "K", with: "").replacingOccurrences(of: "Q", with: "")
            } else {
                cr = cr.replacingOccurrences(of: "k", with: "").replacingOccurrences(of: "q", with: "")
            }
        }
        if from.file == 0 && from.rank == 0 { cr = cr.replacingOccurrences(of: "Q", with: "") }
        if from.file == 7 && from.rank == 0 { cr = cr.replacingOccurrences(of: "K", with: "") }
        if from.file == 0 && from.rank == 7 { cr = cr.replacingOccurrences(of: "q", with: "") }
        if from.file == 7 && from.rank == 7 { cr = cr.replacingOccurrences(of: "k", with: "") }

        if !captured.isEmpty && captured.type == .rook {
            if to.file == 0 && to.rank == 0 { cr = cr.replacingOccurrences(of: "Q", with: "") }
            if to.file == 7 && to.rank == 0 { cr = cr.replacingOccurrences(of: "K", with: "") }
            if to.file == 0 && to.rank == 7 { cr = cr.replacingOccurrences(of: "q", with: "") }
            if to.file == 7 && to.rank == 7 { cr = cr.replacingOccurrences(of: "k", with: "") }
        }

        castlingRights = cr.isEmpty ? "-" : cr
    }

    private func leavesKingInCheck(_ m: ChessMove, moverColor: PieceColor) -> Bool {
        let boardBackup = board
        let crBackup = castlingRights
        let epBackup = enPassantTarget
        applyMoveInternal(m)
        let inCheck = isKingInCheck(moverColor)
        board = boardBackup
        castlingRights = crBackup
        enPassantTarget = epBackup
        return inCheck
    }

    private func generatePseudoLegalMoves(from: BoardCoord, piece: ChessPiece) -> [ChessMove] {
        var moves: [ChessMove] = []
        switch piece.type {
        case .pawn:
            generatePawnMoves(from: from, color: piece.color, moves: &moves)
        case .knight:
            let offs = [(1,2),(2,1),(2,-1),(1,-2),(-1,-2),(-2,-1),(-2,1),(-1,2)]
            for (df, dr) in offs {
                let to = BoardCoord(file: from.file + df, rank: from.rank + dr)
                guard to.isValid else { continue }
                let t = getPiece(to)
                if t.isEmpty || t.color != piece.color {
                    moves.append(ChessMove(from: from, to: to, isCapture: !t.isEmpty))
                }
            }
        case .bishop:
            generateSliding(from: from, color: piece.color, dirs: [(1,1),(1,-1),(-1,1),(-1,-1)], moves: &moves)
        case .rook:
            generateSliding(from: from, color: piece.color, dirs: [(1,0),(-1,0),(0,1),(0,-1)], moves: &moves)
        case .queen:
            generateSliding(from: from, color: piece.color, dirs: [(1,0),(-1,0),(0,1),(0,-1),(1,1),(1,-1),(-1,1),(-1,-1)], moves: &moves)
        case .king:
            generateKingMoves(from: from, color: piece.color, moves: &moves)
        case .none:
            break
        }
        return moves
    }

    private func generatePawnMoves(from: BoardCoord, color: PieceColor, moves: inout [ChessMove]) {
        let dir = (color == .white) ? 1 : -1
        let startRank = (color == .white) ? 1 : 6
        let promoRank = (color == .white) ? 7 : 0

        let one = BoardCoord(file: from.file, rank: from.rank + dir)
        if one.isValid && getPiece(one).isEmpty {
            addPawnMove(from: from, to: one, isCap: false, isEp: false, promoRank: promoRank, moves: &moves)
            let two = BoardCoord(file: from.file, rank: from.rank + dir * 2)
            if from.rank == startRank && two.isValid && getPiece(two).isEmpty {
                moves.append(ChessMove(from: from, to: two))
            }
        }

        for df in [-1, 1] {
            let cap = BoardCoord(file: from.file + df, rank: from.rank + dir)
            guard cap.isValid else { continue }
            let target = getPiece(cap)
            if !target.isEmpty && target.color != color {
                addPawnMove(from: from, to: cap, isCap: true, isEp: false, promoRank: promoRank, moves: &moves)
            } else if enPassantTarget.isValid && cap == enPassantTarget {
                moves.append(ChessMove(from: from, to: cap, isCapture: true, isEnPassant: true))
            }
        }
    }

    private func addPawnMove(from: BoardCoord, to: BoardCoord, isCap: Bool, isEp: Bool, promoRank: Int, moves: inout [ChessMove]) {
        if to.rank == promoRank {
            for pt: PieceType in [.queen, .rook, .bishop, .knight] {
                moves.append(ChessMove(from: from, to: to, promotion: pt, isCapture: isCap, isEnPassant: isEp))
            }
        } else {
            moves.append(ChessMove(from: from, to: to, isCapture: isCap, isEnPassant: isEp))
        }
    }

    private func generateSliding(from: BoardCoord, color: PieceColor, dirs: [(Int, Int)], moves: inout [ChessMove]) {
        for (df, dr) in dirs {
            var f = from.file + df
            var r = from.rank + dr
            while f >= 0 && f < 8 && r >= 0 && r < 8 {
                let to = BoardCoord(file: f, rank: r)
                let t = getPiece(to)
                if t.isEmpty {
                    moves.append(ChessMove(from: from, to: to))
                } else {
                    if t.color != color {
                        moves.append(ChessMove(from: from, to: to, isCapture: true))
                    }
                    break
                }
                f += df
                r += dr
            }
        }
    }

    private func generateKingMoves(from: BoardCoord, color: PieceColor, moves: inout [ChessMove]) {
        for df in -1...1 {
            for dr in -1...1 {
                if df == 0 && dr == 0 { continue }
                let to = BoardCoord(file: from.file + df, rank: from.rank + dr)
                guard to.isValid else { continue }
                let t = getPiece(to)
                if t.isEmpty || t.color != color {
                    moves.append(ChessMove(from: from, to: to, isCapture: !t.isEmpty))
                }
            }
        }

        let homeRank = (color == .white) ? 0 : 7
        if from.file == 4 && from.rank == homeRank && !isSquareAttacked(from, by: color.opponent) {
            let kChar = (color == .white) ? "K" : "k"
            let qChar = (color == .white) ? "Q" : "q"
            if castlingRights.contains(kChar) &&
                getPiece(file: 5, rank: homeRank).isEmpty &&
                getPiece(file: 6, rank: homeRank).isEmpty &&
                getPiece(file: 7, rank: homeRank).type == .rook &&
                getPiece(file: 7, rank: homeRank).color == color &&
                !isSquareAttacked(BoardCoord(file: 5, rank: homeRank), by: color.opponent) &&
                !isSquareAttacked(BoardCoord(file: 6, rank: homeRank), by: color.opponent) {
                moves.append(ChessMove(from: from, to: BoardCoord(file: 6, rank: homeRank), isCastleKingSide: true))
            }
            if castlingRights.contains(qChar) &&
                getPiece(file: 3, rank: homeRank).isEmpty &&
                getPiece(file: 2, rank: homeRank).isEmpty &&
                getPiece(file: 1, rank: homeRank).isEmpty &&
                getPiece(file: 0, rank: homeRank).type == .rook &&
                getPiece(file: 0, rank: homeRank).color == color &&
                !isSquareAttacked(BoardCoord(file: 3, rank: homeRank), by: color.opponent) &&
                !isSquareAttacked(BoardCoord(file: 2, rank: homeRank), by: color.opponent) {
                moves.append(ChessMove(from: from, to: BoardCoord(file: 2, rank: homeRank), isCastleQueenSide: true))
            }
        }
    }

    func isSquareAttacked(_ sq: BoardCoord, by attacker: PieceColor) -> Bool {
        let pawnDir = (attacker == .white) ? -1 : 1
        for df in [-1, 1] {
            let p = getPiece(file: sq.file + df, rank: sq.rank + pawnDir)
            if p.color == attacker && p.type == .pawn { return true }
        }
        let kOff = [(1,2),(2,1),(2,-1),(1,-2),(-1,-2),(-2,-1),(-2,1),(-1,2)]
        for (df, dr) in kOff {
            let p = getPiece(file: sq.file + df, rank: sq.rank + dr)
            if p.color == attacker && p.type == .knight { return true }
        }
        for df in -1...1 {
            for dr in -1...1 {
                if df == 0 && dr == 0 { continue }
                let p = getPiece(file: sq.file + df, rank: sq.rank + dr)
                if p.color == attacker && p.type == .king { return true }
            }
        }
        for (df, dr) in [(1,0),(-1,0),(0,1),(0,-1)] {
            var f = sq.file + df, r = sq.rank + dr
            while f >= 0 && f < 8 && r >= 0 && r < 8 {
                let p = getPiece(file: f, rank: r)
                if !p.isEmpty {
                    if p.color == attacker && (p.type == .rook || p.type == .queen) { return true }
                    break
                }
                f += df; r += dr
            }
        }
        for (df, dr) in [(1,1),(1,-1),(-1,1),(-1,-1)] {
            var f = sq.file + df, r = sq.rank + dr
            while f >= 0 && f < 8 && r >= 0 && r < 8 {
                let p = getPiece(file: f, rank: r)
                if !p.isEmpty {
                    if p.color == attacker && (p.type == .bishop || p.type == .queen) { return true }
                    break
                }
                f += df; r += dr
            }
        }
        return false
    }
}
