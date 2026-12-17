using System;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// One line from the server split into opcode and arguments, plus checks of the values.
/// The client's version of the server's message module.
/// </summary>
public class Message {
    public const int MaxRooms = 20;

    static readonly string[] ErrorCodes = {
        "BAD_MESSAGE", "WRONG_STATE", "INVALID_NICK", "INVALID_ROOM", "ILLEGAL_MOVE", "ROOM_FULL", "SERVER_FULL"
    };
    // \z because $ also matches before a final '\n'
    static readonly Regex NickPattern = new Regex(@"^[A-Za-z0-9_]{3,16}\z");

    public readonly string Opcode;
    public readonly string[] Args;

    Message(string opcode, string[] args) {
        Opcode = opcode;
        Args = args;
    }

    // Splits a line at single spaces; false for an empty line, a bad character or a wrong space
    public static bool TryParse(string line, out Message msg) {
        msg = null;
        foreach (char c in line) {
            if (c < 32 || c > 126)
                return false;
        }
        string[] parts = line.Split(' ');
        foreach (string part in parts) {
            if (part.Length == 0)
                return false; // leading, trailing or double space (or an empty line)
        }
        string[] args = new string[parts.Length - 1];
        Array.Copy(parts, 1, args, 0, args.Length);
        msg = new Message(parts[0], args);
        return true;
    }

    // The line with unprintable characters replaced, for the log
    public static string Printable(string line) {
        var sb = new StringBuilder(line.Length);
        foreach (char c in line)
            sb.Append(c < 32 || c > 126 ? '?' : c);
        return sb.ToString();
    }

    public static bool IsValidNick(string nick) => NickPattern.IsMatch(nick);

    // Digits only (int.TryParse would also take "+5"), between min and max
    public static bool TryParseNumber(string s, int min, int max, out int value) {
        value = 0;
        if (s.Length == 0 || s.Length > 9)
            return false;
        foreach (char c in s) {
            if (c < '0' || c > '9')
                return false;
        }
        value = int.Parse(s);
        return value >= min && value <= max;
    }

    // 4 chars: a-h 1-8 a-h 1-8, from != to (does not check the rules of chess)
    public static bool IsValidMove(string move) {
        return move.Length == 4
            && move[0] >= 'a' && move[0] <= 'h' && move[1] >= '1' && move[1] <= '8'
            && move[2] >= 'a' && move[2] <= 'h' && move[3] >= '1' && move[3] <= '8'
            && (move[0] != move[2] || move[1] != move[3]);
    }

    public static bool IsColour(string s) => s == "WHITE" || s == "BLACK";
    public static bool IsWinner(string s) => IsColour(s) || s == "DRAW";
    public static bool IsReason(string s) => s == "CHECKMATE" || s == "STALEMATE" || s == "RESIGN" || s == "OPPONENT_LEFT";
    public static bool IsErrorCode(string s) => Array.IndexOf(ErrorCodes, s) >= 0;
    public static bool IsOnlineFlag(string s) => s == "ONLINE" || s == "OFFLINE";

    // ROOMS count entry...: exactly count entries, numbered 0 to count-1 in order
    public static bool TryParseRooms(Message msg, out RoomInfo[] rooms) {
        rooms = null;
        if (msg.Args.Length == 0 || !TryParseNumber(msg.Args[0], 1, MaxRooms, out int count))
            return false;
        if (msg.Args.Length != count + 1)
            return false;
        var result = new RoomInfo[count];
        for (int i = 0; i < count; i++) {
            if (!TryParseRoomEntry(msg.Args[i + 1], out result[i]) || result[i].Number != i)
                return false;
        }
        rooms = result;
        return true;
    }

    // room:white:black, '-' for an empty seat
    static bool TryParseRoomEntry(string s, out RoomInfo room) {
        room = default;
        string[] parts = s.Split(':');
        if (parts.Length != 3 || !TryParseNumber(parts[0], 0, MaxRooms - 1, out int number))
            return false;
        string white = parts[1] == "-" ? null : parts[1];
        string black = parts[2] == "-" ? null : parts[2];
        if ((white != null && !IsValidNick(white)) || (black != null && !IsValidNick(black)))
            return false;
        if (white == null && black != null)
            return false; // a waiting player always plays white
        if (white != null && white == black)
            return false;
        room = new RoomInfo(number, white, black);
        return true;
    }
}

/// <summary>One room from ROOMS; White and Black are null for an empty seat</summary>
public readonly struct RoomInfo {
    public readonly int Number;
    public readonly string White;
    public readonly string Black;

    public RoomInfo(int number, string white, string black) {
        Number = number;
        White = white;
        Black = black;
    }

    public bool IsFull => White != null && Black != null;
}
