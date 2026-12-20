using System;

namespace ARChess.Core
{
    public enum PieceColor
    {
        None = 0,
        White = 1,
        Black = 2
    }

    public enum PieceType
    {
        None = 0,
        Pawn = 1,
        Rook = 2,
        Knight = 3,
        Bishop = 4,
        Queen = 5,
        King = 6
    }

    public enum GameStatus
    {
        Playing = 0,
        Check = 1,
        CheckmateWhiteWins = 2,
        CheckmateBlackWins = 3,
        Stalemate = 4
    }

    [Serializable]
    public struct BoardCoord : IEquatable<BoardCoord>
    {
        public int file; // 0..7 (a..h)
        public int rank; // 0..7 (1..8)

        public BoardCoord(int file, int rank)
        {
            this.file = file;
            this.rank = rank;
        }

        public bool IsValid => file >= 0 && file < 8 && rank >= 0 && rank < 8;

        public string ToAlgebraic()
        {
            if (!IsValid) return "--";
            return $"{(char)('a' + file)}{rank + 1}";
        }

        public static BoardCoord FromAlgebraic(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length < 2) return new BoardCoord(-1, -1);
            int f = char.ToLowerInvariant(s[0]) - 'a';
            int r = s[1] - '1';
            return new BoardCoord(f, r);
        }

        public bool Equals(BoardCoord other) => file == other.file && rank == other.rank;
        public override bool Equals(object obj) => obj is BoardCoord other && Equals(other);
        public override int GetHashCode() => (rank * 8) + file;
        public static bool operator ==(BoardCoord a, BoardCoord b) => a.Equals(b);
        public static bool operator !=(BoardCoord a, BoardCoord b) => !a.Equals(b);
        public override string ToString() => ToAlgebraic();
    }

    [Serializable]
    public struct ChessPiece
    {
        public PieceColor color;
        public PieceType type;

        public bool IsEmpty => color == PieceColor.None || type == PieceType.None;

        public ChessPiece(PieceColor color, PieceType type)
        {
            this.color = color;
            this.type = type;
        }

        public static ChessPiece Empty => new ChessPiece(PieceColor.None, PieceType.None);

        public char ToChar()
        {
            if (IsEmpty) return '.';
            char c = type switch
            {
                PieceType.Pawn => 'p',
                PieceType.Rook => 'r',
                PieceType.Knight => 'n',
                PieceType.Bishop => 'b',
                PieceType.Queen => 'q',
                PieceType.King => 'k',
                _ => '.'
            };
            return color == PieceColor.White ? char.ToUpperInvariant(c) : c;
        }

        public static ChessPiece FromChar(char ch)
        {
            if (ch == '.' || ch == ' ') return Empty;
            PieceColor col = char.IsUpper(ch) ? PieceColor.White : PieceColor.Black;
            PieceType t = char.ToLowerInvariant(ch) switch
            {
                'p' => PieceType.Pawn,
                'r' => PieceType.Rook,
                'n' => PieceType.Knight,
                'b' => PieceType.Bishop,
                'q' => PieceType.Queen,
                'k' => PieceType.King,
                _ => PieceType.None
            };
            return t == PieceType.None ? Empty : new ChessPiece(col, t);
        }
    }

    [Serializable]
    public struct ChessMove
    {
        public BoardCoord from;
        public BoardCoord to;
        public PieceType promotion;
        public bool isCapture;
        public bool isCastleKingSide;
        public bool isCastleQueenSide;
        public bool isEnPassant;

        public string ToNotation()
        {
            string s = $"{from.ToAlgebraic()}-{to.ToAlgebraic()}";
            if (promotion != PieceType.None)
            {
                s += "=" + promotion.ToString()[0];
            }
            return s;
        }
    }
}
