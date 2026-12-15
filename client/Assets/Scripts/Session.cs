using UnityEngine;

public enum ClientState { Offline, Connecting, Login, Lobby, Waiting, MyTurn, OpponentTurn }

/// <summary>
/// Owns the connection and the client state: sends the requests, handles every line from the
/// server and tells the panels what to show. Everything here runs on the main thread.
/// </summary>
public class Session : MonoBehaviour {
    const int MaxStrikes = 3;

    [SerializeField] LoginView loginView;
    [SerializeField] LobbyView lobbyView;
    [SerializeField] WaitingView waitingView;

    Connection connection;
    ClientState state = ClientState.Offline;
    string nick;
    string pendingRequest; // opcode of the request waiting for its reply, null if none
    int requestedRoom;     // room of the last JOIN, to check JOIN_OK
    string colour;         // WHITE or BLACK in the current game
    string opponent;
    int strikes;           // invalid messages from the server, like the server counts them for clients

    void Awake() {
        loginView.ConnectRequested += OnConnectRequested;
        lobbyView.JoinRequested += OnJoinRequested;
        lobbyView.LogoutRequested += OnLogoutRequested;
        waitingView.LeaveRequested += OnLeaveRequested;
    }

    void Start() {
        ShowPanel();
    }

    void OnDestroy() {
        connection?.Close();
    }

    void Update() {
        // connection != null: Disconnect() in the middle of the loop drops it
        while (connection != null && connection.TryDequeue(out NetEvent ev))
            HandleEvent(ev);
    }

    void OnConnectRequested(string host, int port, string nickname) {
        if (state != ClientState.Offline)
            return;
        nick = nickname;
        strikes = 0;
        connection = new Connection();
        connection.Connect(host, port);
        SetState(ClientState.Connecting);
        loginView.SetInteractable(false);
        loginView.ShowStatus("Connecting to " + host + ":" + port + "...");
    }

    void OnJoinRequested(int room) {
        if (state != ClientState.Lobby || pendingRequest != null)
            return;
        requestedRoom = room;
        lobbyView.ShowStatus("Joining room " + room + "...");
        SendRequest("JOIN " + room);
    }

    void OnLeaveRequested() {
        if (state != ClientState.Waiting || pendingRequest != null)
            return;
        SendRequest("LEAVE");
    }

    void OnLogoutRequested() {
        if (state != ClientState.Lobby || pendingRequest != null)
            return;
        SendRequest("LOGOUT");
    }

    void HandleEvent(NetEvent ev) {
        switch (ev.Kind) {
            case NetEventKind.Connected:
                SetState(ClientState.Login);
                loginView.ShowStatus("Logging in...");
                SendRequest("LOGIN " + nick);
                break;
            case NetEventKind.ConnectFailed:
            case NetEventKind.Lost:
                Disconnect(ev.Text);
                break;
            case NetEventKind.Line:
                HandleLine(ev.Text);
                break;
        }
    }

    // Parses one line from the server and passes it to the handler of its opcode
    void HandleLine(string line) {
        Debug.Log("[net] <- " + Message.Printable(line));
        if (!Message.TryParse(line, out Message msg)) {
            Strike("not a valid message");
            return;
        }
        switch (msg.Opcode) {
            case "LOGIN_OK": OnLoginOk(msg); break;
            case "ROOMS": OnRooms(msg); break;
            case "JOIN_OK": OnJoinOk(msg); break;
            case "LEAVE_OK": OnLeaveOk(msg); break;
            case "LOGOUT_OK": OnLogoutOk(msg); break;
            case "GAME_START": OnGameStart(msg); break;
            case "GAME_END": OnGameEnd(msg); break;
            case "ERR": OnErr(msg); break;
            default: Strike("unknown or unexpected opcode " + msg.Opcode); break;
        }
    }

    // LOGIN_OK LOBBY or LOGIN_OK GAME, the reply to LOGIN
    void OnLoginOk(Message msg) {
        if (msg.Args.Length != 1 || (msg.Args[0] != "LOBBY" && msg.Args[0] != "GAME") || !IsReplyTo("LOGIN")) {
            Strike("unexpected LOGIN_OK");
            return;
        }
        if (msg.Args[0] == "GAME") {
            // TODO part 2: back in a running game after an outage, GAME_STATE follows
            Disconnect("Returning to a running game is not supported yet");
            return;
        }
        SetState(ClientState.Lobby);
        lobbyView.SetNick(nick);
        lobbyView.ShowRooms(new RoomInfo[0]);
        lobbyView.ShowStatus("");
        SendRequest("LIST");
    }

    // ROOMS count entry..., the reply to LIST, and also sent by itself whenever a room changes
    void OnRooms(Message msg) {
        if (state != ClientState.Lobby || !Message.TryParseRooms(msg, out RoomInfo[] rooms)) {
            Strike("unexpected ROOMS");
            return;
        }
        IsReplyTo("LIST"); // a ROOMS sent by itself answers nothing
        lobbyView.ShowRooms(rooms);
    }

    // JOIN_OK room, the reply to JOIN; GAME_START follows if someone was waiting
    void OnJoinOk(Message msg) {
        if (msg.Args.Length != 1 || !Message.TryParseNumber(msg.Args[0], 0, Message.MaxRooms - 1, out int room)
                || room != requestedRoom || !IsReplyTo("JOIN")) {
            Strike("unexpected JOIN_OK");
            return;
        }
        SetState(ClientState.Waiting);
        waitingView.ShowWaiting(room);
    }

    // LEAVE_OK, the reply to LEAVE; ROOMS follows
    void OnLeaveOk(Message msg) {
        if (msg.Args.Length != 0 || !IsReplyTo("LEAVE")) {
            Strike("unexpected LEAVE_OK");
            return;
        }
        SetState(ClientState.Lobby);
        lobbyView.ShowStatus("");
    }

    // LOGOUT_OK, the reply to LOGOUT; the server then closes the connection
    void OnLogoutOk(Message msg) {
        if (msg.Args.Length != 0 || !IsReplyTo("LOGOUT")) {
            Strike("unexpected LOGOUT_OK");
            return;
        }
        CloseConnection();
        loginView.ShowStatus("Logged out");
    }

    // GAME_START colour opponent, while waiting in a room
    void OnGameStart(Message msg) {
        if (state != ClientState.Waiting || msg.Args.Length != 2 || !Message.IsColour(msg.Args[0])
                || !Message.IsValidNick(msg.Args[1]) || msg.Args[1] == nick) {
            Strike("unexpected GAME_START");
            return;
        }
        colour = msg.Args[0];
        opponent = msg.Args[1];
        SetState(colour == "WHITE" ? ClientState.MyTurn : ClientState.OpponentTurn);
        waitingView.ShowGameStarted(opponent, colour);
    }

    // GAME_END winner reason; both players are back in the lobby and ROOMS follows
    void OnGameEnd(Message msg) {
        bool inGame = state == ClientState.MyTurn || state == ClientState.OpponentTurn;
        if (!inGame || msg.Args.Length != 2 || !Message.IsWinner(msg.Args[0]) || !Message.IsReason(msg.Args[1])) {
            Strike("unexpected GAME_END");
            return;
        }
        SetState(ClientState.Lobby);
        lobbyView.ShowStatus(ResultText(msg.Args[0], msg.Args[1]));
    }

    // ERR <code>, the reply to any request
    void OnErr(Message msg) {
        if (msg.Args.Length != 1 || !Message.IsErrorCode(msg.Args[0]) || pendingRequest == null) {
            Strike("unexpected ERR");
            return;
        }
        string request = pendingRequest;
        string code = msg.Args[0];
        SetPending(null);
        Debug.LogWarning("[net] " + request + " refused: " + code);

        switch (request) {
            case "LOGIN":
                // the player can fix the nick and connect again
                Disconnect(code == "SERVER_FULL" ? "The server is full"
                         : code == "INVALID_NICK" ? "The server refused the nickname"
                         : "Login failed: " + code);
                break;
            case "JOIN":
                lobbyView.ShowError(code == "ROOM_FULL" ? "Room " + requestedRoom + " is full" : "Could not join: " + code);
                break;
            // LEAVE gets WRONG_STATE when the game started meanwhile; GAME_START has moved us on already
        }
    }

    // Sends a request; the next one may go only after its reply
    void SendRequest(string line) {
        if (pendingRequest != null) {
            Debug.LogError("[net] " + line + " not sent, still waiting for the reply to " + pendingRequest);
            return;
        }
        SetPending(line.Split(' ')[0]);
        Debug.Log("[net] -> " + line);
        connection.Send(line);
    }

    // The buttons are locked while a request waits for its reply
    void SetPending(string request) {
        pendingRequest = request;
        lobbyView.SetInteractable(request == null);
        waitingView.SetInteractable(request == null);
    }

    // True if the reply answers the request we are waiting for; that request is then done
    bool IsReplyTo(string request) {
        if (pendingRequest != request)
            return false;
        SetPending(null);
        return true;
    }

    // Same rule as the server: an invalid message is a strike, the 3rd one disconnects
    void Strike(string reason) {
        strikes++;
        Debug.LogWarning("[net] invalid message from server (" + strikes + "/" + MaxStrikes + "): " + reason);
        if (strikes >= MaxStrikes)
            Disconnect("The server sent invalid messages");
    }

    // Closes the connection and goes back to the login panel with an error
    void Disconnect(string reason) {
        Debug.Log("[net] disconnected: " + reason);
        CloseConnection();
        loginView.ShowError(reason);
    }

    void CloseConnection() {
        connection?.Close();
        connection = null;
        SetPending(null);
        SetState(ClientState.Offline);
        loginView.SetInteractable(true);
    }

    void SetState(ClientState newState) {
        if (newState == state)
            return;
        Debug.Log("[state] " + state + " -> " + newState);
        state = newState;
        ShowPanel();
    }

    // One panel per state; the game panel comes with the game slice
    void ShowPanel() {
        bool inGame = state == ClientState.MyTurn || state == ClientState.OpponentTurn;
        loginView.gameObject.SetActive(state == ClientState.Offline || state == ClientState.Connecting || state == ClientState.Login);
        lobbyView.gameObject.SetActive(state == ClientState.Lobby);
        waitingView.gameObject.SetActive(state == ClientState.Waiting || inGame);
    }

    string ResultText(string winner, string reason) {
        string result = winner == "DRAW" ? "Draw" : winner == colour ? "You won" : "You lost";
        switch (reason) {
            case "CHECKMATE": return result + " by checkmate";
            case "STALEMATE": return result + ", stalemate";
            case "RESIGN": return result + (winner == colour ? ", " + opponent + " resigned" : ", you resigned");
            default: return result + ", " + opponent + " left the game"; // OPPONENT_LEFT
        }
    }
}
