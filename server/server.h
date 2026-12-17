#pragma once

#include <chrono>
#include <string>
#include <unordered_map>
#include <vector>

#include "message.h"
#include "chess.h"


enum class State {
    LOGIN,
    LOBBY, 
    WAITING,
    IN_GAME
};

// Everything the server remembers about one connected client
struct Client {
    int fd = -1;          // the client's socket
    std::string inbuf;    // received bytes that do not form a complete line yet
    bool closing = false; // marked for disconnecting; remove_closing_clients closes it after the current pass
    bool lost = false;    // closing because of an outage, not by leaving; in a game the seat is kept
    int strikes = 0; // 3 strikes and client gets disconnected
    State state = State::LOGIN;
    std::string nick;
    int room = -1;
    std::chrono::steady_clock::time_point last_heard;
};

struct Room {
    std::string white, black;
    Board board;
    // a player who lost the connection during a game keeps the seat for a while
    bool white_offline = false;
    bool black_offline = false;
    std::chrono::steady_clock::time_point white_offline_since, black_offline_since;
};

struct Config {
    std::string address;
    int port;
    int room_count;
    int max_players;
};

class Server {
    private: 
        Config config;
        int listen_fd = -1; // start sets the socket
        std::unordered_map<int, Client> clients;
        std::vector<Room> rooms; // can never be resized
        // after accept fails for lack of descriptors, the listening socket is left out of poll until then
        std::chrono::steady_clock::time_point accept_paused_until;

        // Accept a connecting client
        bool accept_client();

        // Safely reads from client and sends it to the handlers
        void read_from_client(Client &client);

        // Close and erase all clients with the closing tag
        void remove_closing_clients();

        // Sends one line to the client; if that fails, marks the client closing
        void send_to(Client &client, const std::string &text);
        
        // Logs state change in a client
        void set_state(Client &client, State state);

        // Checks whether the server is currently full
        bool is_server_full();

        // Check if a player with a specified nick already exists
        Client* find_client(const std::string &nick);

        // Builds the response for LIST request
        std::string rooms_message();

        // Sends the room list to every client in the lobby; call it after every change of a room
        void broadcast_rooms();

        // Starts the game in a full room: GAME_START to both players
        void start_game(Room &room);

        // Send GAME_END msg to both players, move both to LOBBY, empty the room and call broadcast_rooms()
        void end_game(Room &room, const std::string &winner, const std::string &reason);

        // Cleanup after a player leaving a room
        // Can leave in many ways, such as LEAVE, LOGOUT, Ctrl+C / lost connection, 3rd strike
        // a line thats too long, a relogin
        // A lost client in a game keeps its seat, marked offline, and the opponent gets OPPONENT_OFFLINE
        void remove_from_room(Client &client);

        // Marks the client closing because its connection is gone
        void mark_lost(Client &client);

        // Marks clients that have sent nothing for CLIENT_TIMEOUT as lost,
        // and ends games where a seat has been offline for OFFLINE_SEAT_TIMEOUT
        void check_timeouts();

        // Room where nick has a seat in a running game, or -1
        int find_game_seat(const std::string &nick);

        // Puts a logged-in client back in its seat: LOGIN_OK GAME, GAME_STATE, OPPONENT_ONLINE to the opponent
        void return_to_game(Client &client, int room_num);

        // ALL HANDLERS

        // Reacts to one complete line from the client.
        // To disconnect the client, it marks it closing.
        void handle_line(Client &client, const std::string &line);

        // Handlers of the single requests (handlers.cpp)
        void handle_ping(Client &client, const Message &msg);
        void handle_login(Client &client, const Message &msg);
        void handle_list(Client &client, const Message &msg);
        void handle_join(Client &client, const Message &msg);
        void handle_leave(Client &client, const Message &msg);
        void handle_move(Client &client, const Message &msg);
        void handle_resign(Client &client, const Message &msg);
        void handle_logout(Client &client, const Message &msg);

        // Sends "ERR <code>"; with strike, counts it and marks the client closing at the 3rd one
        void send_error(Client &client, const std::string &code, bool strike);

    public: 
        // Constructor
        Server(const Config &cfg) : config(cfg), rooms(cfg.room_count) {}

        // Create the listening socket
        bool start();

        // Loop with poll
        bool run();
};