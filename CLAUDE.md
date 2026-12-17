# chess_ups

KIV/UPS semester project: online chess for two players.

- **Server:** C++17, BSD sockets, single-threaded `poll()` loop
- **Client:** Unity (C#)
- **Protocol:** custom text protocol over TCP

The course assignment is in `docs/PozadavkyUPS.pdf` (Czech).

## How to help

**Server (C++):** the developer writes it personally, to learn C++, which is new to them.

- Do not write the implementation. Suggest the next small step and give hints.
- Review what was written and fix bugs in it, always explaining what was wrong and why.
- Write whole functions or files only when explicitly asked to.
- Snippets of a few lines are fine to illustrate a point.
- Explain the language and socket concepts involved.
- A question asked in the middle of unfinished work ("why does this not compile") gets an answer to that question only. List the other problems in the half-written code only when a review is asked for.

**Client (Unity):** the developer knows Unity well, so the client is less strict. Skip the Unity basics.

- Boilerplate and similar code is fine to write directly: scene and UI setup, wiring components together, prefabs, editor and project configuration, repetitive glue code.
- The developer writes the networking layer and the protocol handling, or at least goes through it in detail: it is examined at the defense just like the server. Review it and fix bugs the same way as on the server.

Everything else (Makefiles, devcontainer, docs) is normal work.

**Comments** in code you write follow the developer's style in `server/`: short and plain, added only where they are needed.

- One line above a function saying what it does, if the name does not already say it.
- Inline notes only for what the code cannot show: a reason, a protocol rule, a surprising API behaviour.
- Never restate the code, never section banners. In C#, `<summary>` only above classes, and kept short.

## Layout

| Path | Contents |
|---|---|
| `server/` | Chess server (C++, built with `make`) |
| `client/` | Unity client (Unity 6000.6, 2D URP template, new Input System only) |
| `docs/` | Course assignment, protocol description, final documentation |

The server's modules: `main.cpp` (arguments → `Config`), `network` (listening socket, `send_line`, `read_lines`), `message` (parsing a line, value checks), `server` (the `Server` class: `poll()` loop, clients, rooms, game start and end), `handlers.cpp` (one method per request) and `chess` (`Board` as `squares[file][rank]`, `can_move` per piece, `in_check`, `is_legal` by playing the move on a copy, `has_any_legal_move` by trying all 64×64 pairs). Every request in `docs/protocol.md` (state diagram `docs/state_diagram.drawio.png`) works, including chess rules with checkmate and stalemate. Part 2 (outages) is done on the server: a 10 s timeout (`poll` wakes every second, `check_timeouts`), a lost connection in a game keeps the seat offline for 60 s (`Client::lost`, offline flags in `Room`), and `LOGIN` with that nick returns to the game (`return_to_game`, `to_fen`).

`client/` has one scene, `Assets/Scenes/Main.unity`: uGUI with TextMeshPro, one panel per screen, switched by the client state. Panels: Login (`UI/LoginView.cs`), Lobby (`UI/LobbyView.cs`, rows from `Assets/Prefabs/RoomRow.prefab`), Waiting (`UI/WaitingView.cs`) and Game (`UI/GameView.cs`: 64 squares made in `Awake`, turned around for black, click a piece and then a target; after `GAME_END` the final board stays until Back to lobby). Views only raise events and show what `Session` tells them. `Chess/Board.cs` holds the position (FEN, moves, promotion to a queen) and the same rules as the server's `chess.cpp`, ported one to one (`CanMove`, `InCheck`, `IsLegal`); the game panel shows legal targets as dots and the king in check in red, and both your moves and `OPPONENT_MOVED` are checked with `IsLegal`. Piece sprites are in `Assets/Art/Pieces` (Cburnett, CC BY-SA 3.0, needs a credit in the docs). `Net/Connection.cs` (socket on a background thread, lines through a queue), `Net/Message.cs` (parsing and value checks) and `Session.cs` (state, panel switching, requests and replies, 3 strikes) handle the whole protocol. A move is applied only on `MOVE_OK`; an invalid `OPPONENT_MOVED` disconnects at once, because the server has already passed the turn. Part 2 is done: `PING` every 3 s, 6 s of silence or a lost connection after login starts a reconnect for up to 60 s (the last panel stays, locked, under `UI/ConnectionBanner.cs`), `LOGIN_OK GAME` + `GAME_STATE` reload the board from the FEN, and `OPPONENT_OFFLINE/ONLINE` mark the opponent's label. `Log.cs` writes everything except PING/PONG to `client.log` in `Application.persistentDataPath` (macOS `~/Library/Application Support/DefaultCompany/client`, Windows `%USERPROFILE%\AppData\LocalLow\DefaultCompany\client`, Linux `~/.config/unity3d/DefaultCompany/client`). Run In Background is on, so an unfocused window keeps pinging.

Documentation in `docs/` is written in English and kept short: about a classmate's one-page README, with one table rather than several and no design-rationale or scenario chapters. A long, polished spec would not look student-written. Explain the reasoning in chat instead, so the developer can defend it orally.

The state diagram's draw.io source is embedded in `docs/state_diagram.drawio.png` (an `mxfile` tEXt chunk), so it is edited by opening the PNG in draw.io.

## Build and run

Development happens in the devcontainer: Debian 13, g++ 14, make, gdb, valgrind, netcat, clangd, port 10000 forwarded. No Python in the container. The Unity Editor runs on the host, outside the container.

Do not rebuild the devcontainer without asking: `~/.claude` is not on a volume, so a rebuild deletes the Claude chat history. Install missing tools live (`sudo apt-get install`) and add them to the Dockerfile for later.

The editor uses clangd, not the C/C++ extension's IntelliSense. `server/compile_flags.txt` passes it the same flags as the Makefile, and `server/.clangd` turns on strict include checks: a file must include every header it uses itself, not get it through another header.

```sh
cd server
make                          # build ./server (-std=c++17 -Wall -Wextra -Wshadow -g)
./server 127.0.0.1 10000 3 10 # <listen address> <port> <rooms 1-20> <max players 2-100>
nc 127.0.0.1 10000            # talk to it by hand
make clean
```

Reachable from the university network: a school PC or `ares.fav.zcu.cz` (147.228.63.10), where students may use ports 10000-10010 and have little disk space. There, bind to `0.0.0.0`.

### Unity client

The Editor runs on the host and the `unity-cli` skill can drive it (Pipeline package is installed;
project path `client/`). This only works from a host session, not inside the devcontainer.
Use it to inspect and verify: compile errors, Console, scene hierarchy, play mode, tests, screenshots.
Do not create or modify scenes, GameObjects, prefabs or scripts through it unless asked.

## Server rules

- C++17. No C++20 features: the compiler version on the demo machines is unknown.
- Built with `make`. Never a shell script, a hand-typed `g++` command or an IDE build.
- BSD sockets only. No networking or serialization libraries, no C++ networking TS.
- One thread and one `poll()` loop. Nothing may block while waiting on a single client.
- TCP is a stream: one `recv()` can return half a message or several at once. Keep a receive buffer per client and split it on `\n`.
- Listen address, port, room limit and total player limit come from arguments or a config file, never hard-coded.
- No crashes and no hangs. Check every syscall result, survive a client vanishing at any moment, and never `exit()` because of one bad client.
- Invalid input disconnects the peer (a small strike counter, e.g. 3, is allowed). That covers random bytes, well-formed messages with nonsense values, messages in the wrong state and moves that break the rules of chess.
- Log player and game state changes and errors.
- Split code into modules/classes and comment it reasonably.
- Identifiers, comments and log messages are in English.

## Semester project requirements

Summary of `docs/PozadavkyUPS.pdf`.

**Protocol**
- Text, over TCP, no encryption.
- Every request gets a reply.
- Nothing is sent while nothing happens, except an occasional ping.

**Game flow**
- Basic chess is enough (confirmed with the instructor): no castling and no en passant. A pawn reaching the last rank always becomes a queen (our choice, no piece selection).
- A player is identified by nickname.
- After connecting, the player is in a lobby with rooms, picks one and joins it. When the game ends, players go back to the lobby.
- Rooms run in parallel and do not affect each other.
- Both apps keep running across many games without a restart.

**Outages**
- Short outage: the client reconnects by itself and the game state is restored.
- Long outage: the client tells the player and requires a manual reconnect. The server removes the player from the game, the room ends and the opponent returns to the lobby.
- The opponent is told about both kinds of outage.

**Client**
- GUI, with fields for server address (IP or hostname) and port.
- Built from the Unity editor. The instructor approved this as an exception to the build-tool rule.
- Networking through the standard library only (`System.Net.Sockets`), no networking or serialization packages.
- The UI never freezes on the network (connecting, sending, waiting for a reply).
- All user input is validated. Illegal moves are rejected on the client as well as on the server.
- Always shows the current state: board, nicknames, whose turn it is, whether the opponent is reachable.
- Visibly reports an unreachable server (at start, in lobby, in game) and an unreachable opponent (in game).
- Handles invalid messages from the server the same way the server handles them from the client, and keeps a log.

**Demo setup:** server on Linux, one client on Linux, one client on Windows.

**Documentation** must cover: the game variant, the protocol (message format, data types, meaning of codes, value limits, state diagram, error states), the implementation of both apps (modules, layers, libraries, parallelization method), build requirements and steps, and a conclusion.

## Test tricks from the assignment

```sh
cat /dev/urandom | nc 127.0.0.1 10000              # client that sends garbage
iptables -A INPUT -p tcp --dport 10000 -j DROP     # simulate an outage (remote connections only); also try REJECT
iptables -D INPUT -p tcp --dport 10000 -j DROP     # remove the rule
```
