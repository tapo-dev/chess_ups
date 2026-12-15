using UnityEngine;

public enum ClientState { Offline, Connecting, Login, Lobby, Waiting, MyTurn, OpponentTurn }

/// <summary>
/// Owns the connection and the client state: sends the requests, handles every line from the
/// server and tells the panels what to show. Everything here runs on the main thread.
/// </summary>
public class Session : MonoBehaviour {
    const int MaxStrikes = 3;

    [SerializeField] LoginView loginView;

    Connection connection;
    ClientState state = ClientState.Offline;
    string nick;
    string pendingRequest; // opcode of the request waiting for its reply, null if none
    int strikes;           // invalid messages from the server, like the server counts them for clients

    void Awake() {
        loginView.ConnectRequested += OnConnectRequested;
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
        if (msg.Args[0] == "LOBBY") {
            SetState(ClientState.Lobby);
            loginView.ShowStatus("Logged in as " + nick);
        } else {
            // TODO part 2: back in a running game after an outage, GAME_STATE follows
            Disconnect("Returning to a running game is not supported yet");
        }
    }

    // ERR <code>, the reply to any request
    void OnErr(Message msg) {
        if (msg.Args.Length != 1 || !Message.IsErrorCode(msg.Args[0]) || pendingRequest == null) {
            Strike("unexpected ERR");
            return;
        }
        string request = pendingRequest;
        string code = msg.Args[0];
        pendingRequest = null;
        Debug.LogWarning("[net] " + request + " refused: " + code);

        if (state == ClientState.Login) {
            // the player can fix the nick and connect again
            Disconnect(code == "SERVER_FULL" ? "The server is full"
                     : code == "INVALID_NICK" ? "The server refused the nickname"
                     : "Login failed: " + code);
        }
    }

    // Sends a request; the next one may go only after its reply
    void SendRequest(string line) {
        if (pendingRequest != null) {
            Debug.LogError("[net] " + line + " not sent, still waiting for the reply to " + pendingRequest);
            return;
        }
        pendingRequest = line.Split(' ')[0];
        Debug.Log("[net] -> " + line);
        connection.Send(line);
    }

    // True if the reply answers the request we are waiting for; that request is then done
    bool IsReplyTo(string request) {
        if (pendingRequest != request)
            return false;
        pendingRequest = null;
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
        connection?.Close();
        connection = null;
        pendingRequest = null;
        SetState(ClientState.Offline);
        loginView.SetInteractable(true);
        loginView.ShowError(reason);
    }

    void SetState(ClientState newState) {
        if (newState == state)
            return;
        Debug.Log("[state] " + state + " -> " + newState);
        state = newState;
    }
}
