using System;
using System.Collections.Generic;
using System.Text;

namespace ARChess.Core
{
    /// <summary>
    /// Complete FIDE Chess Rules Engine with full legal-move validation,
    /// castling, en passant, pawn promotion, check/checkmate/stalemate detection,
    /// and compact Firebase-friendly serialization.
    /// </summary>
    public class ChessEngine
    {
        public const string InitialBoardString =
            "RNBQKBNR" + // rank 1 (index 0) - White major pieces
            "PPPPPPPP" + // rank 2 (index 1) - White pawns
            "........" + // rank 3
            "........" + // rank 4
            "........" + // rank 5
            "........" + // rank 6
            "pppppppp" + // rank 7 (index 6) - Black pawns
            "rnbqkbnr";  // rank 8 (index 7) - Black major pieces

        private readonly ChessPiece[,] _board = new ChessPiece[8, 8];

        public PieceColor CurrentTurn { get; private set; } = PieceColor.White;
        public GameStatus Status { get; private set; } = GameStatus.Playing;
        public string CastlingRights { get; private set; } = "KQkq";
        public BoardCoord EnPassantTarget { get; private set; } = new BoardCoord(-1, -1);
        public int MoveNumber { get; private set; } = 1;
        public BoardCoord LastMoveFrom { get; private set; } = new BoardCoord(-1, -1);
        public BoardCoord LastMoveTo { get; private set; } = new BoardCoord(-1, -1);
        public string LastMoveNotation { get; private set; } = "";

        public ChessEngine()
        {
            ResetBoard();
        }

        public void ResetBoard()
        {
            LoadState(InitialBoardString, PieceColor.White, "KQkq", "--", 1, "--", "--", "");
        }

        public ChessPiece GetPiece(int file, int rank)
        {
            if (file < 0 || file > 7 || rank < 0 || rank > 7) return ChessPiece.Empty;
            return _board[file, rank];
        }

        public ChessPiece GetPiece(BoardCoord coord) => GetPiece(coord.file, coord.rank);

        public string SerializeBoard()
        {
            var sb = new StringBuilder(64);
            for (int r = 0; r < 8; r++)
            {
                for (int f = 0; f < 8; f++)
                {
                    sb.Append(_board[f, r].ToChar());
                }
            }
            return sb.ToString();
        }

        public void LoadState(
            string board64,
            PieceColor turn,
            string castling,
            string enPassantAlg,
            int moveNumber,
            string lastFromAlg,
            string lastToAlg,
            string lastNotation)
        {
            if (string.IsNullOrEmpty(board64) || board64.Length != 64)
            {
                board64 = InitialBoardString;
            }

            for (int r = 0; r < 8; r++)
            {
                for (int f = 0; f < 8; f++)
                {
                    _board[f, r] = ChessPiece.FromChar(board64[r * 8 + f]);
                }
            }

            CurrentTurn = turn == PieceColor.Black ? PieceColor.Black : PieceColor.White;
            CastlingRights = string.IsNullOrEmpty(castling) ? "-" : castling;
            EnPassantTarget = BoardCoord.FromAlgebraic(enPassantAlg);
            MoveNumber = Math.Max(1, moveNumber);
            LastMoveFrom = BoardCoord.FromAlgebraic(lastFromAlg);
            LastMoveTo = BoardCoord.FromAlgebraic(lastToAlg);
            LastMoveNotation = lastNotation ?? "";
            UpdateGameStatus();
        }

        public bool IsPromotionMove(BoardCoord from, BoardCoord to)
        {
            var p = GetPiece(from);
            if (p.type != PieceType.Pawn) return false;
            return (p.color == PieceColor.White && to.rank == 7) ||
                   (p.color == PieceColor.Black && to.rank == 0);
        }

        public List<ChessMove> GetLegalMovesForSquare(BoardCoord from)
        {
            var legal = new List<ChessMove>();
            var piece = GetPiece(from);
            if (piece.IsEmpty || piece.color != CurrentTurn) return legal;

            var pseudo = GeneratePseudoLegalMoves(from, piece);
            foreach (var m in pseudo)
            {
                if (!LeavesKingInCheck(m, piece.color))
                {
                    legal.Add(m);
                }
            }
            return legal;
        }

        public bool TryMakeMove(BoardCoord from, BoardCoord to, PieceType promotion, out ChessMove executedMove)
        {
            executedMove = default;
            if (Status == GameStatus.CheckmateWhiteWins ||
                Status == GameStatus.CheckmateBlackWins ||
                Status == GameStatus.Stalemate)
            {
                return false;
            }

            var legalMoves = GetLegalMovesForSquare(from);
            ChessMove? matched = null;
            foreach (var m in legalMoves)
            {
                if (m.to == to)
                {
                    if (m.promotion == PieceType.None ||
                        m.promotion == promotion ||
                        (promotion == PieceType.None && m.promotion == PieceType.Queen))
                    {
                        matched = m;
                        if (m.promotion == promotion) break;
                    }
                }
            }

            if (!matched.HasValue) return false;

            executedMove = matched.Value;
            ApplyMoveInternal(executedMove);
            LastMoveFrom = executedMove.from;
            LastMoveTo = executedMove.to;
            LastMoveNotation = executedMove.ToNotation();

            if (CurrentTurn == PieceColor.Black)
            {
                MoveNumber++;
            }
            CurrentTurn = Opponent(CurrentTurn);
            UpdateGameStatus();
            return true;
        }

        public BoardCoord FindKing(PieceColor color)
        {
            for (int r = 0; r < 8; r++)
            {
                for (int f = 0; f < 8; f++)
                {
                    var p = _board[f, r];
                    if (p.color == color && p.type == PieceType.King)
                        return new BoardCoord(f, r);
                }
            }
            return new BoardCoord(-1, -1);
        }

        public bool IsKingInCheck(PieceColor color)
        {
            var kingPos = FindKing(color);
            if (!kingPos.IsValid) return false;
            return IsSquareAttackedBy(kingPos, Opponent(color));
        }

        private void UpdateGameStatus()
        {
            bool inCheck = IsKingInCheck(CurrentTurn);
            bool hasAnyMove = HasAnyLegalMove(CurrentTurn);

            if (!hasAnyMove)
            {
                if (inCheck)
                {
                    Status = CurrentTurn == PieceColor.White
                        ? GameStatus.CheckmateBlackWins
                        : GameStatus.CheckmateWhiteWins;
                }
                else
                {
                    Status = GameStatus.Stalemate;
                }
            }
            else
            {
                Status = inCheck ? GameStatus.Check : GameStatus.Playing;
            }
        }

        private bool HasAnyLegalMove(PieceColor color)
        {
            for (int r = 0; r < 8; r++)
            {
                for (int f = 0; f < 8; f++)
                {
                    var p = _board[f, r];
                    if (p.color != color) continue;
                    var coord = new BoardCoord(f, r);
                    var pseudo = GeneratePseudoLegalMoves(coord, p);
                    foreach (var m in pseudo)
                    {
                        if (!LeavesKingInCheck(m, color)) return true;
                    }
                }
            }
            return false;
        }

        private void ApplyMoveInternal(ChessMove m)
        {
            var moving = _board[m.from.file, m.from.rank];
            var target = _board[m.to.file, m.to.rank];

            // En passant capture removes the passed pawn
            if (m.isEnPassant)
            {
                int capturedRank = moving.color == PieceColor.White ? m.to.rank - 1 : m.to.rank + 1;
                _board[m.to.file, capturedRank] = ChessPiece.Empty;
            }

            // Move piece
            _board[m.from.file, m.from.rank] = ChessPiece.Empty;
            if (m.promotion != PieceType.None)
            {
                _board[m.to.file, m.to.rank] = new ChessPiece(moving.color, m.promotion);
            }
            else
            {
                _board[m.to.file, m.to.rank] = moving;
            }

            // Castling rook move
            if (m.isCastleKingSide)
            {
                int r = moving.color == PieceColor.White ? 0 : 7;
                _board[5, r] = _board[7, r];
                _board[7, r] = ChessPiece.Empty;
            }
            else if (m.isCastleQueenSide)
            {
                int r = moving.color == PieceColor.White ? 0 : 7;
                _board[3, r] = _board[0, r];
                _board[0, r] = ChessPiece.Empty;
            }

            // Update En Passant square
            if (moving.type == PieceType.Pawn && Math.Abs(m.to.rank - m.from.rank) == 2)
            {
                int midRank = (m.from.rank + m.to.rank) / 2;
                EnPassantTarget = new BoardCoord(m.from.file, midRank);
            }
            else
            {
                EnPassantTarget = new BoardCoord(-1, -1);
            }

            // Update Castling Rights
            UpdateCastlingRights(moving, m.from, target, m.to);
        }

        private void UpdateCastlingRights(ChessPiece moving, BoardCoord from, ChessPiece captured, BoardCoord to)
        {
            string cr = CastlingRights;
            if (moving.type == PieceType.King)
            {
                if (moving.color == PieceColor.White) cr = cr.Replace("K", "").Replace("Q", "");
                else cr = cr.Replace("k", "").Replace("q", "");
            }
            if (from.file == 0 && from.rank == 0) cr = cr.Replace("Q", "");
            if (from.file == 7 && from.rank == 0) cr = cr.Replace("K", "");
            if (from.file == 0 && from.rank == 7) cr = cr.Replace("q", "");
            if (from.file == 7 && from.rank == 7) cr = cr.Replace("k", "");

            if (!captured.IsEmpty && captured.type == PieceType.Rook)
            {
                if (to.file == 0 && to.rank == 0) cr = cr.Replace("Q", "");
                if (to.file == 7 && to.rank == 0) cr = cr.Replace("K", "");
                if (to.file == 0 && to.rank == 7) cr = cr.Replace("q", "");
                if (to.file == 7 && to.rank == 7) cr = cr.Replace("k", "");
            }

            CastlingRights = string.IsNullOrEmpty(cr) ? "-" : cr;
        }

        private bool LeavesKingInCheck(ChessMove m, PieceColor moverColor)
        {
            // Snapshot minimal board state
            var backup = new ChessPiece[8, 8];
            Array.Copy(_board, backup, 64);
            string crBackup = CastlingRights;
            var epBackup = EnPassantTarget;

            ApplyMoveInternal(m);
            bool inCheck = IsKingInCheck(moverColor);

            Array.Copy(backup, _board, 64);
            CastlingRights = crBackup;
            EnPassantTarget = epBackup;
            return inCheck;
        }

        private List<ChessMove> GeneratePseudoLegalMoves(BoardCoord from, ChessPiece piece)
        {
            var moves = new List<ChessMove>();
            switch (piece.type)
            {
                case PieceType.Pawn:
                    GeneratePawnMoves(from, piece.color, moves);
                    break;
                case PieceType.Knight:
                    GenerateKnightMoves(from, piece.color, moves);
                    break;
                case PieceType.Bishop:
                    GenerateSlidingMoves(from, piece.color, moves, new[] { (1, 1), (1, -1), (-1, 1), (-1, -1) });
                    break;
                case PieceType.Rook:
                    GenerateSlidingMoves(from, piece.color, moves, new[] { (1, 0), (-1, 0), (0, 1), (0, -1) });
                    break;
                case PieceType.Queen:
                    GenerateSlidingMoves(from, piece.color, moves,
                        new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) });
                    break;
                case PieceType.King:
                    GenerateKingMoves(from, piece.color, moves);
                    break;
            }
            return moves;
        }

        private void GeneratePawnMoves(BoardCoord from, PieceColor color, List<ChessMove> moves)
        {
            int dir = color == PieceColor.White ? 1 : -1;
            int startRank = color == PieceColor.White ? 1 : 6;
            int promoRank = color == PieceColor.White ? 7 : 0;

            var oneStep = new BoardCoord(from.file, from.rank + dir);
            if (oneStep.IsValid && GetPiece(oneStep).IsEmpty)
            {
                AddPawnMoveWithPromotion(from, oneStep, false, false, promoRank, moves);
                var twoStep = new BoardCoord(from.file, from.rank + dir * 2);
                if (from.rank == startRank && twoStep.IsValid && GetPiece(twoStep).IsEmpty)
                {
                    moves.Add(new ChessMove { from = from, to = twoStep });
                }
            }

            foreach (int df in new[] { -1, 1 })
            {
                var capSq = new BoardCoord(from.file + df, from.rank + dir);
                if (!capSq.IsValid) continue;
                var target = GetPiece(capSq);
                if (!target.IsEmpty && target.color != color)
                {
                    AddPawnMoveWithPromotion(from, capSq, true, false, promoRank, moves);
                }
                else if (EnPassantTarget.IsValid && capSq == EnPassantTarget)
                {
                    moves.Add(new ChessMove { from = from, to = capSq, isCapture = true, isEnPassant = true });
                }
            }
        }

        private void AddPawnMoveWithPromotion(BoardCoord from, BoardCoord to, bool isCapture, bool isEp, int promoRank, List<ChessMove> moves)
        {
            if (to.rank == promoRank)
            {
                foreach (var pt in new[] { PieceType.Queen, PieceType.Rook, PieceType.Bishop, PieceType.Knight })
                {
                    moves.Add(new ChessMove { from = from, to = to, isCapture = isCapture, isEnPassant = isEp, promotion = pt });
                }
            }
            else
            {
                moves.Add(new ChessMove { from = from, to = to, isCapture = isCapture, isEnPassant = isEp });
            }
        }

        private void GenerateKnightMoves(BoardCoord from, PieceColor color, List<ChessMove> moves)
        {
            int[,] offsets = { { 1, 2 }, { 2, 1 }, { 2, -1 }, { 1, -2 }, { -1, -2 }, { -2, -1 }, { -2, 1 }, { -1, 2 } };
            for (int i = 0; i < 8; i++)
            {
                var to = new BoardCoord(from.file + offsets[i, 0], from.rank + offsets[i, 1]);
                if (!to.IsValid) continue;
                var target = GetPiece(to);
                if (target.IsEmpty || target.color != color)
                {
                    moves.Add(new ChessMove { from = from, to = to, isCapture = !target.IsEmpty });
                }
            }
        }

        private void GenerateSlidingMoves(BoardCoord from, PieceColor color, List<ChessMove> moves, (int df, int dr)[] dirs)
        {
            foreach (var (df, dr) in dirs)
            {
                int f = from.file + df;
                int r = from.rank + dr;
                while (f >= 0 && f < 8 && r >= 0 && r < 8)
                {
                    var to = new BoardCoord(f, r);
                    var target = GetPiece(to);
                    if (target.IsEmpty)
                    {
                        moves.Add(new ChessMove { from = from, to = to });
                    }
                    else
                    {
                        if (target.color != color)
                        {
                            moves.Add(new ChessMove { from = from, to = to, isCapture = true });
                        }
                        break;
                    }
                    f += df;
                    r += dr;
                }
            }
        }

        private void GenerateKingMoves(BoardCoord from, PieceColor color, List<ChessMove> moves)
        {
            for (int df = -1; df <= 1; df++)
            {
                for (int dr = -1; dr <= 1; dr++)
                {
                    if (df == 0 && dr == 0) continue;
                    var to = new BoardCoord(from.file + df, from.rank + dr);
                    if (!to.IsValid) continue;
                    var target = GetPiece(to);
                    if (target.IsEmpty || target.color != color)
                    {
                        moves.Add(new ChessMove { from = from, to = to, isCapture = !target.IsEmpty });
                    }
                }
            }

            // Castling
            int homeRank = color == PieceColor.White ? 0 : 7;
            if (from.file == 4 && from.rank == homeRank && !IsSquareAttackedBy(from, Opponent(color)))
            {
                char kChar = color == PieceColor.White ? 'K' : 'k';
                char qChar = color == PieceColor.White ? 'Q' : 'q';

                if (CastlingRights.Contains(kChar.ToString()) &&
                    GetPiece(5, homeRank).IsEmpty &&
                    GetPiece(6, homeRank).IsEmpty &&
                    GetPiece(7, homeRank).type == PieceType.Rook &&
                    GetPiece(7, homeRank).color == color &&
                    !IsSquareAttackedBy(new BoardCoord(5, homeRank), Opponent(color)) &&
                    !IsSquareAttackedBy(new BoardCoord(6, homeRank), Opponent(color)))
                {
                    moves.Add(new ChessMove { from = from, to = new BoardCoord(6, homeRank), isCastleKingSide = true });
                }

                if (CastlingRights.Contains(qChar.ToString()) &&
                    GetPiece(3, homeRank).IsEmpty &&
                    GetPiece(2, homeRank).IsEmpty &&
                    GetPiece(1, homeRank).IsEmpty &&
                    GetPiece(0, homeRank).type == PieceType.Rook &&
                    GetPiece(0, homeRank).color == color &&
                    !IsSquareAttackedBy(new BoardCoord(3, homeRank), Opponent(color)) &&
                    !IsSquareAttackedBy(new BoardCoord(2, homeRank), Opponent(color)))
                {
                    moves.Add(new ChessMove { from = from, to = new BoardCoord(2, homeRank), isCastleQueenSide = true });
                }
            }
        }

        public bool IsSquareAttackedBy(BoardCoord sq, PieceColor attacker)
        {
            // Pawn attacks
            int pawnDir = attacker == PieceColor.White ? -1 : 1; // look backwards from target
            foreach (int df in new[] { -1, 1 })
            {
                var p = GetPiece(sq.file + df, sq.rank + pawnDir);
                if (p.color == attacker && p.type == PieceType.Pawn) return true;
            }

            // Knight attacks
            int[,] kOff = { { 1, 2 }, { 2, 1 }, { 2, -1 }, { 1, -2 }, { -1, -2 }, { -2, -1 }, { -2, 1 }, { -1, 2 } };
            for (int i = 0; i < 8; i++)
            {
                var p = GetPiece(sq.file + kOff[i, 0], sq.rank + kOff[i, 1]);
                if (p.color == attacker && p.type == PieceType.Knight) return true;
            }

            // King attacks
            for (int df = -1; df <= 1; df++)
            {
                for (int dr = -1; dr <= 1; dr++)
                {
                    if (df == 0 && dr == 0) continue;
                    var p = GetPiece(sq.file + df, sq.rank + dr);
                    if (p.color == attacker && p.type == PieceType.King) return true;
                }
            }

            // Orthogonal rays (Rook / Queen)
            var ortho = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
            foreach (var (df, dr) in ortho)
            {
                int f = sq.file + df, r = sq.rank + dr;
                while (f >= 0 && f < 8 && r >= 0 && r < 8)
                {
                    var p = _board[f, r];
                    if (!p.IsEmpty)
                    {
                        if (p.color == attacker && (p.type == PieceType.Rook || p.type == PieceType.Queen)) return true;
                        break;
                    }
                    f += df; r += dr;
                }
            }

            // Diagonal rays (Bishop / Queen)
            var diag = new[] { (1, 1), (1, -1), (-1, 1), (-1, -1) };
            foreach (var (df, dr) in diag)
            {
                int f = sq.file + df, r = sq.rank + dr;
                while (f >= 0 && f < 8 && r >= 0 && r < 8)
                {
                    var p = _board[f, r];
                    if (!p.IsEmpty)
                    {
                        if (p.color == attacker && (p.type == PieceType.Bishop || p.type == PieceType.Queen)) return true;
                        break;
                    }
                    f += df; r += dr;
                }
            }

            return false;
        }

        public static PieceColor Opponent(PieceColor c) =>
            c == PieceColor.White ? PieceColor.Black : PieceColor.White;
    }
}
