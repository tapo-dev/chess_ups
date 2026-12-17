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

        int whiteKings = 0, blackKings = 0;
        foreach (char c in parsed) {
            if (c == 'K')
                whiteKings++;
            else if (c == 'k')
                blackKings++;
        }
        if (whiteKings != 1 || blackKings != 1) // InCheck needs exactly one king of each colour
            return false;

        System.Array.Copy(parsed, squares, 64);
        WhiteToMove = fields[1] == "w";
        return true;
    }

    // Moves a piece, e.g. "e2e4", without checking the rules
    public void Apply(string move) {
        MakeMove(Square.From(move), Square.To(move));
    }

    // Is a move like "e2e4" legal for the side to move
    public bool IsLegal(string move) {
        return IsLegal(Square.From(move), Square.To(move));
    }

    // Whatever stood on the target square is captured.
    // A pawn reaching the last rank becomes a queen (our variant has no choice).
    public void MakeMove(Square from, Square to) {
        char piece = squares[from.File, from.Rank];
        squares[from.File, from.Rank] = Empty;
        if (piece == 'P' && to.Rank == 7)
            piece = 'Q';
        else if (piece == 'p' && to.Rank == 0)
            piece = 'q';
        squares[to.File, to.Rank] = piece;
        WhiteToMove = !WhiteToMove;
    }

    // The rules below are the same as in the server's chess.cpp, so both sides accept the same moves

    // Are all squares strictly between from and to empty; they must lie on one line or diagonal
    bool PathClear(Square from, Square to) {
        int stepFile = System.Math.Sign(to.File - from.File);
        int stepRank = System.Math.Sign(to.Rank - from.Rank);
        int file = from.File + stepFile;
        int rank = from.Rank + stepRank;
        while (file != to.File || rank != to.Rank) {
            if (squares[file, rank] != Empty)
                return false;
            file += stepFile;
            rank += stepRank;
        }
        return true;
    }

    // Can the piece on from physically go to to; ignores whose turn it is and check
    public bool CanMove(Square from, Square to) {
        char piece = squares[from.File, from.Rank];
        char target = squares[to.File, to.Rank];
        if (piece == Empty || (from.File == to.File && from.Rank == to.Rank))
            return false;

        // colour comes from the piece, not WhiteToMove: InCheck asks about the opponent's pieces
        bool white = IsWhite(piece);
        if (white ? IsWhite(target) : IsBlack(target))
            return false;

        int df = to.File - from.File; // + towards the h file
        int dr = to.Rank - from.Rank; // + towards rank 8
        int absDf = System.Math.Abs(df);
        int absDr = System.Math.Abs(dr);

        switch (char.ToLower(piece)) {
            case 'n':
                return (absDf == 1 && absDr == 2) || (absDf == 2 && absDr == 1);
            case 'k':
                return absDf <= 1 && absDr <= 1;
            case 'r':
                return (df == 0 || dr == 0) && PathClear(from, to);
            case 'b':
                return absDf == absDr && PathClear(from, to);
            case 'q':
                return (df == 0 || dr == 0 || absDf == absDr) && PathClear(from, to);
            case 'p': {
                int dir = white ? 1 : -1;
                int startRank = white ? 1 : 6;
                if (df == 0 && dr == dir)
                    return target == Empty;
                if (df == 0 && dr == 2 * dir && from.Rank == startRank)
                    return target == Empty && squares[from.File, from.Rank + dir] == Empty;
                if (absDf == 1 && dr == dir)
                    return target != Empty; // only a capture; own pieces were ruled out above
                return false;
            }
        }
        return false;
    }

    // Is this side's king attacked
    public bool InCheck(bool white) {
        char kingChar = white ? 'K' : 'k';
        Square king = new Square(-1, -1);
        for (int file = 0; file < 8; file++)
            for (int rank = 0; rank < 8; rank++)
                if (squares[file, rank] == kingChar)
                    king = new Square(file, rank);
        if (king.File == -1) // no king, cannot happen in a real game
            return false;

        // CanMove already refuses a piece of the king's own colour, so every square can be asked
        for (int file = 0; file < 8; file++)
            for (int rank = 0; rank < 8; rank++)
                if (CanMove(new Square(file, rank), king))
                    return true;
        return false;
    }

    // Can the side to move play this: its own piece, moving by the rules, not leaving its king in check
    public bool IsLegal(Square from, Square to) {
        char piece = squares[from.File, from.Rank];
        bool white = WhiteToMove; // MakeMove flips it, so remember the mover now
        if (white ? !IsWhite(piece) : !IsBlack(piece))
            return false;
        if (!CanMove(from, to))
            return false;

        // play it on a copy: the move is legal only if it does not leave the mover's own king in check
        Board copy = Copy();
        copy.MakeMove(from, to);
        return !copy.InCheck(white);
    }

    Board Copy() {
        var copy = new Board();
        System.Array.Copy(squares, copy.squares, 64);
        copy.WhiteToMove = WhiteToMove;
        return copy;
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

public readonly struct Square {
    public readonly int File; // 0-7, a-h
    public readonly int Rank; // 0-7, 1-8

    public Square(int file, int rank) {
        File = file;
        Rank = rank;
    }

    // The two halves of a checked move like "e2e4"
    public static Square From(string move) => new Square(move[0] - 'a', move[1] - '1');
    public static Square To(string move) => new Square(move[2] - 'a', move[3] - '1');
}
