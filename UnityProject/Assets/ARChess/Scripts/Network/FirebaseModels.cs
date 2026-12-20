using System;
using ARChess.Core;

namespace ARChess.Network
{
    [Serializable]
    public class FirebaseConfigData
    {
        public string databaseUrl = "";
        public string roomId = "chess_match_1";
        public float pollIntervalSeconds = 0.65f;
    }

    [Serializable]
    public class FirebaseGameStateDto
    {
        public string board64 = ChessEngine.InitialBoardString;
        public string turn = "white";
        public string castling = "KQkq";
        public string enPassant = "--";
        public int moveNumber = 1;
        public string lastFrom = "--";
        public string lastTo = "--";
        public string lastNotation = "";
        public string whitePlayerId = "";
        public string blackPlayerId = "";
        public int version = 1;
        public long updatedAt = 0;

        public PieceColor GetTurnColor() =>
            string.Equals(turn, "black", StringComparison.OrdinalIgnoreCase)
                ? PieceColor.Black
                : PieceColor.White;

        public static FirebaseGameStateDto CreateInitial(string whiteId = "", string blackId = "")
        {
            return new FirebaseGameStateDto
            {
                board64 = ChessEngine.InitialBoardString,
                turn = "white",
                castling = "KQkq",
                enPassant = "--",
                moveNumber = 1,
                lastFrom = "--",
                lastTo = "--",
                lastNotation = "",
                whitePlayerId = whiteId ?? "",
                blackPlayerId = blackId ?? "",
                version = 1,
                updatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
        }

        public static FirebaseGameStateDto FromEngine(
            ChessEngine engine,
            string whiteId,
            string blackId,
            int nextVersion)
        {
            return new FirebaseGameStateDto
            {
                board64 = engine.SerializeBoard(),
                turn = engine.CurrentTurn == PieceColor.Black ? "black" : "white",
                castling = engine.CastlingRights,
                enPassant = engine.EnPassantTarget.IsValid ? engine.EnPassantTarget.ToAlgebraic() : "--",
                moveNumber = engine.MoveNumber,
                lastFrom = engine.LastMoveFrom.IsValid ? engine.LastMoveFrom.ToAlgebraic() : "--",
                lastTo = engine.LastMoveTo.IsValid ? engine.LastMoveTo.ToAlgebraic() : "--",
                lastNotation = engine.LastMoveNotation ?? "",
                whitePlayerId = whiteId ?? "",
                blackPlayerId = blackId ?? "",
                version = nextVersion,
                updatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
        }
    }
}
