/// <summary>
/// The position: 64 squares, each a FEN letter (uppercase white, lowercase black) or Empty.
/// Applies moves without checking the rules of chess.
/// </summary>
public class Board {
    public const char Empty = '.';
    public const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w - - 0 1";

    // [file, rank], 0-7 each: a1 is [0, 0], h8 is [7, 7]
    readonly char[,] squares = new char[8, 8];

    public bool WhiteToMove { get; private set; }

    public Board() {
        TryLoadFen(StartFen);
    }

    public char PieceAt(int file, int rank) => squares[file, rank];

    public static bool IsWhite(char piece) => piece >= 'A' && piece <= 'Z';
    public static bool IsBlack(char piece) => piece >= 'a' && piece <= 'z';

    // Loads all 6 FEN fields; castling and en passant are always "-" in our variant.
    // On false the board is unchanged.
    public bool TryLoadFen(string fen) {
        string[] fields = fen.Split(' ');
        if (fields.Length != 6 || (fields[1] != "w" && fields[1] != "b") || fields[2] != "-" || fields[3] != "-")
            return false;
        if (!Message.TryParseNumber(fields[4], 0, 9999, out _) || !Message.TryParseNumber(fields[5], 1, 9999, out _))
            return false;

        string[] ranks = fields[0].Split('/');
        if (ranks.Length != 8)
            return false;
        var parsed = new char[8, 8];
        for (int i = 0; i < 8; i++) {
            int rank = 7 - i; // FEN starts with rank 8
            int file = 0;
            foreach (char c in ranks[i]) {
                int count = c >= '1' && c <= '8' ? c - '0' : 1; // a digit is that many empty squares
                if (file + count > 8)
                    return false;
                if (c >= '1' && c <= '8') {
                    for (int n = 0; n < count; n++)
                        parsed[file++, rank] = Empty;
                } else if ("KQRBNPkqrbnp".IndexOf(c) >= 0) {
                    parsed[file++, rank] = c;
                } else {
                    return false;
                }
            }
            if (file != 8)
                return false;
        }

        System.Array.Copy(parsed, squares, 64);
        WhiteToMove = fields[1] == "w";
        return true;
    }

    // Moves a piece, e.g. "e2e4"; whatever stood on the target square is captured.
    // A pawn reaching the last rank becomes a queen (our variant has no choice).
    public void Apply(string move) {
        int fromFile = move[0] - 'a', fromRank = move[1] - '1';
        int toFile = move[2] - 'a', toRank = move[3] - '1';
        char piece = squares[fromFile, fromRank];
        squares[fromFile, fromRank] = Empty;
        if (piece == 'P' && toRank == 7)
            piece = 'Q';
        else if (piece == 'p' && toRank == 0)
            piece = 'q';
        squares[toFile, toRank] = piece;
        WhiteToMove = !WhiteToMove;
    }

    // The placement field of FEN, for tests and the log
    public string Placement() {
        var sb = new System.Text.StringBuilder();
        for (int rank = 7; rank >= 0; rank--) {
            int empty = 0;
            for (int file = 0; file < 8; file++) {
                char c = squares[file, rank];
                if (c == Empty) {
                    empty++;
                    continue;
                }
                if (empty > 0)
                    sb.Append(empty);
                empty = 0;
                sb.Append(c);
            }
            if (empty > 0)
                sb.Append(empty);
            if (rank > 0)
                sb.Append('/');
        }
        return sb.ToString();
    }
}
