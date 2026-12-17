using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Game panel: the board, both nicknames, whose turn it is and Resign.
/// Clicking one of your pieces and then a target square raises MoveRequested, e.g. "e2e4".
/// </summary>
public class GameView : MonoBehaviour {
    const string PieceLetters = "KQRBNPkqrbnp";

    [SerializeField] RectTransform boardGrid; // GridLayoutGroup; the 64 squares are created in Awake
    [SerializeField] TMP_Text opponentText;
    [SerializeField] TMP_Text playerText;
    [SerializeField] TMP_Text turnText;
    [SerializeField] TMP_Text statusText;
    [SerializeField] Button resignButton;
    [SerializeField] Button backButton; // shown instead of Resign once the game is over
    [SerializeField] Sprite[] pieceSprites; // in the order of PieceLetters
    [SerializeField] Sprite dotSprite; // round marker on the squares the selected piece can go to

    [SerializeField] Color lightColor = new Color32(0xEE, 0xEE, 0xD2, 0xFF);
    [SerializeField] Color darkColor = new Color32(0x76, 0x96, 0x56, 0xFF);
    [SerializeField] Color selectedColor = new Color32(0xF6, 0xF6, 0x69, 0xFF);
    [SerializeField] Color lastMoveColor = new Color32(0xBA, 0xCA, 0x2B, 0xFF);
    [SerializeField] Color checkColor = new Color32(0xE0, 0x5A, 0x4F, 0xFF);
    [SerializeField] Color dotColor = new Color32(0x00, 0x00, 0x00, 0x40);
    [SerializeField] Color myTurnColor = new Color32(0x8F, 0xD1, 0x6A, 0xFF);
    [SerializeField] Color infoColor = new Color32(0xAE, 0xB4, 0xBE, 0xFF);
    [SerializeField] Color errorColor = new Color32(0xF2, 0x77, 0x7A, 0xFF);

    public event Action<string> MoveRequested;
    public event Action ResignRequested;
    public event Action BackRequested;

    // indexed by position in the grid (row by row from the top left), not by square
    readonly Image[] squareImages = new Image[64];
    readonly Image[] pieceImages = new Image[64];
    readonly Image[] dotImages = new Image[64];

    Board board;
    bool playWhite;
    bool myTurn;
    bool interactable = true;
    string opponent;
    Color opponentColor; // the label's colour from the scene, while the opponent is online
    int selected = -1; // square index file + 8 * rank, -1 if none
    string lastMove;

    void Awake() {
        opponentColor = opponentText.color;
        resignButton.onClick.AddListener(() => ResignRequested?.Invoke());
        backButton.onClick.AddListener(() => BackRequested?.Invoke());
        for (int i = 0; i < 64; i++) {
            var square = new GameObject("Square", typeof(RectTransform), typeof(Image), typeof(Button));
            square.transform.SetParent(boardGrid, false);
            squareImages[i] = square.GetComponent<Image>();
            var button = square.GetComponent<Button>();
            button.transition = Selectable.Transition.None; // the colours are set by Redraw
            int index = i;
            button.onClick.AddListener(() => OnSquareClicked(index));

            var piece = new GameObject("Piece", typeof(RectTransform), typeof(Image));
            piece.transform.SetParent(square.transform, false);
            var rt = (RectTransform)piece.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(6, 6);
            rt.offsetMax = new Vector2(-6, -6);
            pieceImages[i] = piece.GetComponent<Image>();
            pieceImages[i].preserveAspect = true; // the sprites are not square
            pieceImages[i].raycastTarget = false;

            var dot = new GameObject("Dot", typeof(RectTransform), typeof(Image));
            dot.transform.SetParent(square.transform, false);
            var dotRt = (RectTransform)dot.transform;
            dotRt.anchorMin = new Vector2(0.35f, 0.35f);
            dotRt.anchorMax = new Vector2(0.65f, 0.65f);
            dotRt.offsetMin = dotRt.offsetMax = Vector2.zero;
            dotImages[i] = dot.GetComponent<Image>();
            dotImages[i].sprite = dotSprite;
            dotImages[i].color = dotColor;
            dotImages[i].raycastTarget = false;
        }
    }

    public void StartGame(Board gameBoard, string me, string opponentNick, bool white) {
        board = gameBoard;
        playWhite = white;
        opponent = opponentNick;
        playerText.text = me + (white ? " (white)" : " (black)");
        ShowOpponent(true);
        selected = -1;
        lastMove = null;
        resignButton.gameObject.SetActive(true);
        backButton.gameObject.SetActive(false);
        ShowStatus("");
        Redraw();
    }

    // The game is over: the final position stays on screen until Back to lobby
    public void ShowResult(string result) {
        myTurn = false;
        selected = -1;
        turnText.text = "Game over";
        turnText.color = infoColor;
        ShowStatus(result);
        resignButton.gameObject.SetActive(false);
        backButton.gameObject.SetActive(true);
        Redraw();
    }

    // The board was already changed; this only marks the move and redraws
    public void ShowMove(string move) {
        lastMove = move;
        Redraw();
    }

    public void SetTurn(bool mine) {
        myTurn = mine;
        turnText.text = mine ? (board.InCheck(playWhite) ? "Check! Your turn" : "Your turn") : opponent + "'s turn";
        turnText.color = mine ? myTurnColor : infoColor;
        if (!mine)
            selected = -1;
        Redraw();
    }

    // The server keeps an offline opponent's seat for 60 s and the game waits
    public void SetOpponentOnline(bool online) {
        ShowOpponent(online);
        if (online)
            ShowStatus(opponent + " is back");
        else
            ShowError(opponent + " is unreachable, waiting up to 60 s");
    }

    void ShowOpponent(bool online) {
        opponentText.text = opponent + (playWhite ? " (black)" : " (white)") + (online ? "" : " - offline");
        opponentText.color = online ? opponentColor : errorColor;
    }

    // false while waiting for a reply or reconnecting
    public void SetInteractable(bool value) {
        interactable = value;
        resignButton.interactable = value;
    }

    public void ShowStatus(string text) {
        statusText.color = infoColor;
        statusText.text = text;
    }

    public void ShowError(string text) {
        statusText.color = errorColor;
        statusText.text = text;
    }

    // White sees rank 8 at the top, black sees the board turned around
    int SquareAt(int gridIndex) {
        int row = gridIndex / 8, col = gridIndex % 8;
        return playWhite ? col + 8 * (7 - row) : (7 - col) + 8 * row;
    }

    static string SquareName(int square) => "" + (char)('a' + square % 8) + (char)('1' + square / 8);

    void OnSquareClicked(int gridIndex) {
        if (board == null || !myTurn || !interactable)
            return;
        int square = SquareAt(gridIndex);
        char piece = board.PieceAt(square % 8, square / 8);
        bool own = playWhite ? Board.IsWhite(piece) : Board.IsBlack(piece);
        if (own) {
            selected = selected == square ? -1 : square; // a second click on it unselects
            ShowStatus("");
            Redraw();
            return;
        }
        if (selected < 0)
            return;
        // the same rules as the server, so an illegal move is never sent
        if (!board.IsLegal(ToSquare(selected), ToSquare(square))) {
            ShowError("Illegal move");
            return;
        }
        string move = SquareName(selected) + SquareName(square);
        selected = -1;
        Redraw();
        MoveRequested?.Invoke(move);
    }

    static Square ToSquare(int square) => new Square(square % 8, square / 8);

    void Redraw() {
        if (board == null)
            return;
        char kingInCheck = board.InCheck(board.WhiteToMove) ? (board.WhiteToMove ? 'K' : 'k') : Board.Empty;
        for (int i = 0; i < 64; i++) {
            int square = SquareAt(i);
            int file = square % 8, rank = square / 8;
            Color colour = (file + rank) % 2 == 0 ? darkColor : lightColor; // a1 is dark
            string name = SquareName(square);
            if (lastMove != null && (lastMove.StartsWith(name) || lastMove.EndsWith(name)))
                colour = Color.Lerp(colour, lastMoveColor, 0.5f);
            if (kingInCheck != Board.Empty && board.PieceAt(file, rank) == kingInCheck)
                colour = checkColor;
            if (square == selected)
                colour = selectedColor;
            squareImages[i].color = colour;
            dotImages[i].enabled = selected >= 0 && board.IsLegal(ToSquare(selected), ToSquare(square));

            int sprite = PieceLetters.IndexOf(board.PieceAt(file, rank));
            pieceImages[i].enabled = sprite >= 0;
            if (sprite >= 0)
                pieceImages[i].sprite = pieceSprites[sprite];
        }
    }
}
