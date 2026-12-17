using UnityEngine;

public enum ClientState { Offline, Connecting, Login, Lobby, Waiting, MyTurn, OpponentTurn }

/// <summary>
/// Owns the connection and the client state: sends the requests, handles every line from the
/// server and tells the panels what to show. Keeps the connection alive with PING and gets
/// back in after an outage. Everything here runs on the main thread.
/// </summary>
public class Session : MonoBehaviour {
    const int MaxStrikes = 3;
    const float PingInterval = 3f;
    const float SilenceLimit = 6f;     // nothing from the server for this long: it is unreachable
    const float ReconnectWindow = 60f; // as long as the server keeps our seat in a game
    const float RetryDelay = 2f;       // pause after a failed reconnect attempt

    [SerializeField] LoginView loginView;
    [SerializeField] LobbyView lobbyView;
    [SerializeField] WaitingView waitingView;
    [SerializeField] GameView gameView;
    [SerializeField] ConnectionBanner banner;

    Connection connection;
    ClientState state = ClientState.Offline;
    string host;
    int port;
    string nick;
    string pendingRequest;  // opcode of the request waiting for its reply, null if none
    int requestedRoom;      // room of the last JOIN, to check JOIN_OK
    string colour;          // WHITE or BLACK in the current game
    string opponent;
    bool opponentOnline;
    Board board;
    string pendingMove;     // the move of the last MOVE, applied on MOVE_OK
    bool showingResult;     // game over, the final board stays until Back to lobby
    bool awaitingGameState; // LOGIN_OK GAME came, GAME_STATE follows
    int strikes;            // invalid messages from the server, like the server counts them for clients

    // times are Time.realtimeSinceStartup
    float lastReceived;
    float nextPing;
    int pingsInFlight;      // PINGs sent and not answered yet

    bool reconnecting;      // the connection was lost after login and we are trying to get back
    float reconnectUntil;
    float nextAttempt;
    ClientState stateBeforeOutage; // its panel stays on screen while reconnecting

    void Awake() {
        loginView.ConnectRequested += OnConnectRequested;
        lobbyView.JoinRequested += OnJoinRequested;
        lobbyView.LogoutRequested += OnLogoutRequested;
        waitingView.LeaveRequested += OnLeaveRequested;
        gameView.MoveRequested += OnMoveRequested;
        gameView.ResignRequested += OnResignRequested;
        gameView.BackRequested += OnBackRequested;
    }

    void Start() {
        banner.Hide();
        ShowPanel();
    }

    void OnDestroy() {
        connection?.Close();
    }

    void Update() {
        // connection != null: a disconnect in the middle of the loop drops it
        while (connection != null && connection.TryDequeue(out NetEvent ev))
            HandleEvent(ev);

        float now = Time.realtimeSinceStartup;
        if (IsConnected()) {
            if (now - lastReceived > SilenceLimit) {
                ConnectionLost("Server does not respond");
            } else if (now >= nextPing) {
                // PING may go while a request waits for its reply
                connection.Send("PING");
                pingsInFlight++;
                nextPing = now + PingInterval;
            }
        }
        if (reconnecting)
            UpdateReconnect(now);
    }

    void OnConnectRequested(string address, int portNumber, string nickname) {
        if (state != ClientState.Offline)
            return;
        host = address;
        port = portNumber;
        nick = nickname;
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

    void OnMoveRequested(string move) {
        if (state != ClientState.MyTurn || pendingRequest != null || !Message.IsValidMove(move) || !board.IsLegal(move))
            return;
        pendingMove = move;
        gameView.ShowStatus("");
        SendRequest("MOVE " + move);
    }

    void OnResignRequested() {
        if (!InGame(state) || pendingRequest != null)
            return;
        SendRequest("RESIGN");
    }

    void OnBackRequested() {
        showingResult = false;
        ShowPanel();
    }

    void HandleEvent(NetEvent ev) {
        switch (ev.Kind) {
            case NetEventKind.Connected:
                // the silence limit counts from now
                lastReceived = Time.realtimeSinceStartup;
                nextPing = lastReceived + PingInterval;
                pingsInFlight = 0;
                strikes = 0; // counted per connection, like on the server
                SetState(ClientState.Login);
                if (!reconnecting)
                    loginView.ShowStatus("Logging in...");
                SendRequest("LOGIN " + nick);
                break;
            case NetEventKind.ConnectFailed:
            case NetEventKind.Lost:
                ConnectionLost(ev.Text);
                break;
            case NetEventKind.Line:
                lastReceived = Time.realtimeSinceStartup; // any line shows the server is alive
                HandleLine(ev.Text);
                break;
        }
    }

    // Parses one line from the server and passes it to the handler of its opcode
    void HandleLine(string line) {
        if (line != "PONG") // one every 3 s would bury the rest of the log
            Log.Info("[net] <- " + Message.Printable(line));
        if (!Message.TryParse(line, out Message msg)) {
            Strike("not a valid message");
            return;
        }
        switch (msg.Opcode) {
            case "PONG": OnPong(msg); break;
            case "LOGIN_OK": OnLoginOk(msg); break;
            case "GAME_STATE": OnGameState(msg); break;
            case "ROOMS": OnRooms(msg); break;
            case "JOIN_OK": OnJoinOk(msg); break;
            case "LEAVE_OK": OnLeaveOk(msg); break;
            case "LOGOUT_OK": OnLogoutOk(msg); break;
            case "GAME_START": OnGameStart(msg); break;
            case "MOVE_OK": OnMoveOk(msg); break;
            case "OPPONENT_MOVED": OnOpponentMoved(msg); break;
            case "OPPONENT_OFFLINE": OnOpponentStatus(msg, false); break;
            case "OPPONENT_ONLINE": OnOpponentStatus(msg, true); break;
            case "RESIGN_OK": OnResignOk(msg); break;
            case "GAME_END": OnGameEnd(msg); break;
            case "ERR": OnErr(msg); break;
            default: Strike("unknown or unexpected opcode " + msg.Opcode); break;
        }
    }

    // PONG, the reply to PING
    void OnPong(Message msg) {
        if (msg.Args.Length != 0 || pingsInFlight == 0) {
            Strike("unexpected PONG");
            return;
        }
        pingsInFlight--;
    }

    // LOGIN_OK LOBBY or LOGIN_OK GAME, the reply to LOGIN
    void OnLoginOk(Message msg) {
        if (msg.Args.Length != 1 || (msg.Args[0] != "LOBBY" && msg.Args[0] != "GAME") || !IsReplyTo("LOGIN")) {
            Strike("unexpected LOGIN_OK");
            return;
        }
        if (msg.Args[0] == "GAME") {
            awaitingGameState = true; // we still have a seat in a running game
            return;
        }

        bool wasAway = reconnecting;
        StopReconnecting();
        SetState(ClientState.Lobby);
        lobbyView.SetNick(nick);
        lobbyView.ShowRooms(new RoomInfo[0]);
        // after an outage the server forgets a player who was not in a game
        if (!wasAway)
            lobbyView.ShowStatus("");
        else if (InGame(stateBeforeOutage))
            lobbyView.ShowError("The game ended while you were away");
        else if (stateBeforeOutage == ClientState.Waiting)
            lobbyView.ShowError("You lost your place in room " + requestedRoom);
        else if (!showingResult)
            lobbyView.ShowStatus("Reconnected");
        SendRequest("LIST");
    }

    // GAME_STATE colour opponent ONLINE|OFFLINE fen (6 fields), after LOGIN_OK GAME
    void OnGameState(Message msg) {
        if (!awaitingGameState) {
            Strike("unexpected GAME_STATE");
            return;
        }
        awaitingGameState = false;
        var restored = new Board();
        if (msg.Args.Length != 9 || !Message.IsColour(msg.Args[0]) || !Message.IsValidNick(msg.Args[1])
                || msg.Args[1] == nick || !Message.IsOnlineFlag(msg.Args[2])
                || !restored.TryLoadFen(string.Join(" ", msg.Args, 3, 6))) {
            // the server sends nothing else after LOGIN_OK GAME, so we cannot go on
            Disconnect("The server sent an invalid game state");
            return;
        }
        colour = msg.Args[0];
        opponent = msg.Args[1];
        opponentOnline = msg.Args[2] == "ONLINE";
        board = restored;
        showingResult = false;
        bool white = colour == "WHITE";
        bool myTurn = board.WhiteToMove == white;

        StopReconnecting();
        SetState(myTurn ? ClientState.MyTurn : ClientState.OpponentTurn); // first, so GameView.Awake has made the squares
        gameView.StartGame(board, nick, opponent, white);
        gameView.SetTurn(myTurn);
        if (opponentOnline)
            gameView.ShowStatus("Back in the game");
        else
            gameView.SetOpponentOnline(false);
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
        opponentOnline = true;
        bool white = colour == "WHITE";
        board = new Board();
        SetState(white ? ClientState.MyTurn : ClientState.OpponentTurn); // first, so GameView.Awake has made the squares
        gameView.StartGame(board, nick, opponent, white);
        gameView.SetTurn(white);
    }

    // MOVE_OK, the reply to MOVE; only now is the move played on our board
    void OnMoveOk(Message msg) {
        if (msg.Args.Length != 0 || state != ClientState.MyTurn || !IsReplyTo("MOVE")) {
            Strike("unexpected MOVE_OK");
            return;
        }
        board.Apply(pendingMove);
        gameView.ShowMove(pendingMove);
        gameView.SetTurn(false);
        SetState(ClientState.OpponentTurn);
    }

    // OPPONENT_MOVED move, while it is the opponent's turn
    void OnOpponentMoved(Message msg) {
        if (state != ClientState.OpponentTurn) {
            Strike("unexpected OPPONENT_MOVED");
            return;
        }
        // the server has already passed the turn to us, so a bad move cannot just be ignored
        if (msg.Args.Length != 1 || !Message.IsValidMove(msg.Args[0]) || !board.IsLegal(msg.Args[0])) {
            Log.Warning("[net] invalid move from server: " + Message.Printable(string.Join(" ", msg.Args)));
            Disconnect("The server sent an invalid move");
            return;
        }
        board.Apply(msg.Args[0]);
        gameView.ShowMove(msg.Args[0]);
        gameView.SetTurn(true);
        SetState(ClientState.MyTurn);
    }

    // OPPONENT_OFFLINE or OPPONENT_ONLINE, in a game when the opponent's connection is lost or back
    void OnOpponentStatus(Message msg, bool online) {
        if (!InGame(state) || msg.Args.Length != 0 || online == opponentOnline) {
            Strike("unexpected " + msg.Opcode);
            return;
        }
        opponentOnline = online;
        gameView.SetOpponentOnline(online);
    }

    // RESIGN_OK, the reply to RESIGN; GAME_END follows
    void OnResignOk(Message msg) {
        if (msg.Args.Length != 0 || !IsReplyTo("RESIGN"))
            Strike("unexpected RESIGN_OK");
    }

    // GAME_END winner reason; both players are back in the lobby and ROOMS follows
    void OnGameEnd(Message msg) {
        if (!InGame(state) || msg.Args.Length != 2 || !Message.IsWinner(msg.Args[0]) || !Message.IsReason(msg.Args[1])) {
            Strike("unexpected GAME_END");
            return;
        }
        string result = ResultText(msg.Args[0], msg.Args[1]);
        gameView.ShowResult(result);
        lobbyView.ShowStatus(result);
        showingResult = true;
        SetState(ClientState.Lobby);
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
        Log.Warning("[net] " + request + " refused: " + code);

        switch (request) {
            case "LOGIN":
                // also ends a reconnect: the player can fix the nick and connect again
                Disconnect(code == "SERVER_FULL" ? "The server is full"
                         : code == "INVALID_NICK" ? "The server refused the nickname"
                         : "Login failed: " + code);
                break;
            case "JOIN":
                lobbyView.ShowError(code == "ROOM_FULL" ? "Room " + requestedRoom + " is full" : "Could not join: " + code);
                break;
            case "MOVE":
                if (state == ClientState.MyTurn)
                    gameView.ShowError(code == "ILLEGAL_MOVE" ? "Illegal move" : "Move refused: " + code);
                break;
            // LEAVE gets WRONG_STATE when the game started meanwhile, and MOVE or RESIGN when it ended
            // meanwhile; GAME_START or GAME_END has moved us on already
        }
    }

    // Sends a request; the next one may go only after its reply
    void SendRequest(string line) {
        if (pendingRequest != null) {
            Log.Error("[net] " + line + " not sent, still waiting for the reply to " + pendingRequest);
            return;
        }
        SetPending(line.Split(' ')[0]);
        Log.Info("[net] -> " + line);
        connection.Send(line);
    }

    void SetPending(string request) {
        pendingRequest = request;
        UpdateInteractable();
    }

    // The buttons are locked while a request waits for its reply and while reconnecting
    void UpdateInteractable() {
        bool free = pendingRequest == null && !reconnecting;
        lobbyView.SetInteractable(free);
        waitingView.SetInteractable(free);
        gameView.SetInteractable(free);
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
        Log.Warning("[net] invalid message from server (" + strikes + "/" + MaxStrikes + "): " + reason);
        if (strikes >= MaxStrikes)
            Disconnect("The server sent invalid messages");
    }

    // The connection closed or the server went silent: after login we try to get back
    // (the server keeps a seat in a game for 60 s), before login it is an error
    void ConnectionLost(string reason) {
        if (reconnecting) {
            Log.Info("[net] reconnect attempt failed: " + reason);
            DropConnection();
            nextAttempt = Time.realtimeSinceStartup + RetryDelay;
            return;
        }
        if (!IsLoggedIn()) {
            Disconnect(reason);
            return;
        }
        Log.Warning("[net] server unreachable (" + reason + "), reconnecting");
        stateBeforeOutage = state;
        reconnecting = true; // before DropConnection, so its panel switch keeps the current panel
        reconnectUntil = Time.realtimeSinceStartup + ReconnectWindow;
        nextAttempt = Time.realtimeSinceStartup;
        DropConnection();
    }

    // Starts the next attempt when it is due, gives up after ReconnectWindow
    void UpdateReconnect(float now) {
        if (now >= reconnectUntil) {
            Disconnect("Lost connection to the server. Connect again when it is reachable.");
            return;
        }
        banner.Show("Server unreachable, reconnecting... " + Mathf.CeilToInt(reconnectUntil - now) + " s");
        if (connection == null && now >= nextAttempt) {
            Log.Info("[net] reconnecting to " + host + ":" + port);
            connection = new Connection();
            connection.Connect(host, port);
            SetState(ClientState.Connecting);
        }
    }

    void StopReconnecting() {
        reconnecting = false;
        banner.Hide();
        UpdateInteractable();
        ShowPanel(); // the state may not change (Offline between attempts), the panel does
    }

    // Closes the connection and goes back to the login panel with an error
    void Disconnect(string reason) {
        Log.Info("[net] disconnected: " + reason);
        CloseConnection();
        loginView.ShowError(reason);
    }

    void CloseConnection() {
        StopReconnecting();
        showingResult = false;
        DropConnection();
        loginView.SetInteractable(true);
    }

    // Closes the current connection; its events still in the queue are dropped with it
    void DropConnection() {
        connection?.Close();
        connection = null;
        pingsInFlight = 0;
        awaitingGameState = false;
        SetPending(null);
        SetState(ClientState.Offline);
    }

    bool IsConnected() => connection != null && state != ClientState.Offline && state != ClientState.Connecting;

    bool IsLoggedIn() => state == ClientState.Lobby || state == ClientState.Waiting || InGame(state);

    static bool InGame(ClientState s) => s == ClientState.MyTurn || s == ClientState.OpponentTurn;

    void SetState(ClientState newState) {
        if (newState == state)
            return;
        Log.Info("[state] " + state + " -> " + newState);
        state = newState;
        ShowPanel();
    }

    // One panel per state; after a game the board stays until Back to lobby,
    // and while reconnecting the panel from before the outage stays
    void ShowPanel() {
        ClientState shown = reconnecting ? stateBeforeOutage : state;
        loginView.gameObject.SetActive(shown == ClientState.Offline || shown == ClientState.Connecting || shown == ClientState.Login);
        lobbyView.gameObject.SetActive(shown == ClientState.Lobby && !showingResult);
        waitingView.gameObject.SetActive(shown == ClientState.Waiting);
        gameView.gameObject.SetActive(InGame(shown) || (shown == ClientState.Lobby && showingResult));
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
