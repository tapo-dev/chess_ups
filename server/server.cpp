#include <cerrno>
#include <chrono>
#include <iostream>
#include <vector>
#include <unordered_map>
#include <cstdio>
#include <algorithm>
#include <string>

#include <sys/socket.h> // socket, bind, listen, accept, send, recv
#include <unistd.h>     // close
#include <poll.h>       // poll

#include "chess.h"
#include "network.h"
#include "server.h"
#include "message.h"

bool Server::accept_client() {
    // accept a connection from a client
    int client_skt = accept(listen_fd, NULL, NULL);
    if (client_skt < 0) {
        perror("accept");
        std::cerr << "Accepting client failed\n";
        return false;
    }

    printf("Client connected (socket %d)\n", client_skt);
    // the new client gets into the poll list at the next pass of run()
    Client client;
    client.fd = client_skt;
    client.last_heard = std::chrono::steady_clock::now();
    clients[client_skt] = client;
    return true;
}

void Server::read_from_client(Client &client) {
    std::vector<std::string> lines;
    // false = connection closed, broken, or a line too long
    if (!read_lines(client.fd, client.inbuf, lines)) {
        client.closing = true;
        return;
    }
    // any data counts, even an unfinished line
    client.last_heard = std::chrono::steady_clock::now();

    for (const std::string &line : lines) {
        std::string printable_line = printable(line);
        printf("Received from socket %d: [%s]\n", client.fd, printable_line.c_str());
        handle_line(client, line);
        // a client that is being disconnected gets no more answers
        if (client.closing) {
            return;
        }
    }
}

void Server::remove_closing_clients() {
    for (auto it = clients.begin(); it != clients.end(); ) {
        if (it->second.closing) {
            const std::string &nick = it->second.nick;
            std::cout << "Client disconnected (socket " << it->first
                      << ", nick " << (nick.empty() ? "-" : nick) << ")\n";
            remove_from_room(it->second);
            close(it->first);
            it = clients.erase(it);
        }
        else {
            it++;
        }
    }
}

void Server::send_to(Client &client, const std::string &text) {
    // a client that is being disconnected gets nothing more
    if (client.closing) {
        return;
    }
    // send_line fails when the connection is broken or the client does not read
    // what we send; either way the client cannot be used anymore
    if (!send_line(client.fd, text)) {
        std::cerr << "Sending to socket " << client.fd << " failed\n";
        client.closing = true;
    }
}

// Name of a state for the log
static const char *state_name(State state) {
    switch (state) {
        case State::LOGIN:   return "LOGIN";
        case State::LOBBY:   return "LOBBY";
        case State::WAITING: return "WAITING";
        case State::IN_GAME: return "IN_GAME";
    }
    return "?";
}

void Server::set_state(Client &client, State state) {
    std::cout << client.nick << " (fd " << client.fd << "): "
              << state_name(client.state) << " -> " << state_name(state) << "\n";
    client.state = state;
}

bool Server::is_server_full() {
    int logged_in = std::count_if(clients.begin(), clients.end(), [](const auto& entry) {
        return entry.second.state != State::LOGIN && !entry.second.closing;
    });
    return logged_in >= config.max_players;
}

Client* Server::find_client(const std::string &nick) {
    if (nick.empty()) {
        return nullptr;
    }
    for (auto &client : clients) {
        if (client.second.nick == nick && !client.second.closing) {
            return &client.second;
        }
    }
    return nullptr;
}

std::string Server::rooms_message() {
    std::string msg_to_send = "ROOMS " + std::to_string(config.room_count);
    for (int i = 0; i < config.room_count; i++) {
        std::string room_num = std::to_string(i);
        std::string room_white = rooms[i].white.empty() ? "-" : rooms[i].white;
        std::string room_black = rooms[i].black.empty() ? "-" : rooms[i].black;
        msg_to_send += " " + room_num + ":" + room_white + ":" + room_black;
    }
    return msg_to_send;
}

void Server::broadcast_rooms() {
    std::string rooms_msg = rooms_message();
    for (auto &[fd, client] : clients) {
        if (client.state == State::LOBBY) {
            send_to(client, rooms_msg);
        }
    }
}

void Server::start_game(Room &room) {
    std::cout << "Game started: " << room.white << " (white) vs " << room.black << " (black)\n";
    Client *white = find_client(room.white);
    Client *black = find_client(room.black);
    if (white != nullptr) {
        set_state(*white, State::IN_GAME);
        send_to(*white, "GAME_START WHITE " + room.black);
    }
    if (black != nullptr) {
        set_state(*black, State::IN_GAME);
        send_to(*black, "GAME_START BLACK " + room.white);
    }
    set_start_pos(room.board);
}

void Server::end_game(Room &room, const std::string &winner, const std::string &reason) {
    std::cout << "Game ended: " << room.white << " (white) vs " << room.black << " (black), winner "
              << winner << " (" << reason << ")\n";
    // find_client skips players marked closing (a player who is leaving), so either can be nullptr
    Client *white = find_client(room.white);
    Client *black = find_client(room.black);

    std::string game_end_msg = "GAME_END " + winner + " " + reason;
    if (white != nullptr) {
        send_to(*white, game_end_msg);
        white->room = -1;
        set_state(*white, State::LOBBY);
    }
    if (black != nullptr) {
        send_to(*black, game_end_msg);
        black->room = -1;
        set_state(*black, State::LOBBY);
    }

    room.white.clear();
    room.black.clear();

    broadcast_rooms(); // after the state change, so both players get the room list too
}

// Decides by the room's seats, not by client.state: a client marked closing keeps its state
// until the sweep, and other requests in the same poll pass may have changed the room meanwhile
// (the opponent resigned, someone joined, the opponent left too)
void Server::remove_from_room(Client &client) {
    if (client.room == -1) {
        return; // not in a room
    }
    Room &room = rooms[client.room];
    bool leaving_is_white = (room.white == client.nick);
    bool is_black = (room.black == client.nick);

    // the client leaves first, so after LEAVE the broadcast below reaches it too;
    // with room = -1, a second call (re-login, then the sweep) does nothing
    client.room = -1;
    if (client.state != State::LOBBY) {
        set_state(client, State::LOBBY);
    }

    if (leaving_is_white && room.black.empty()) {
        // alone in the room (a waiting player is always white): free the seat
        room.white.clear();
        broadcast_rooms();
        return;
    }
    if (leaving_is_white || is_black) {
        // in a game, or someone joined in this pass: the opponent wins
        end_game(room, leaving_is_white ? "BLACK" : "WHITE", "OPPONENT_LEFT");
        return;
    }
    // neither seat is this client's anymore: the game already ended in this pass
}

void Server::check_timeouts() {
    auto now = std::chrono::steady_clock::now();
    for (auto &[fd, client] : clients) {
        if (client.closing) {
            continue;
        }
        if (now - client.last_heard > CLIENT_TIMEOUT) {
            std::cout << "Timeout (socket " << fd << ", nick "
                      << (client.nick.empty() ? "-" : client.nick) << ")\n";
            client.closing = true;
        }
    }
}

bool Server::start() {
    listen_fd = create_listen_socket(config.address, config.port);
    if (listen_fd == -1) {
        return false;
    }
    return true;
}

bool Server::run() {
    std::vector<pollfd> fds;

    while (1) {
        // Clear fds and then refill
        fds.clear();
        fds.push_back({listen_fd, POLLIN, 0}); // listening socket
        for (auto &[fd, client] : clients) {
            fds.push_back({fd, POLLIN, 0});
        }

        int ret = poll(fds.data(), fds.size(), 1000);
        if (ret < 0) {
            if (errno == EINTR) {
                continue; // interrupted by a signal: start the pass again
            }
            perror("poll");
            return false;
        }

        // fds is not changed in this loop, and clients are only marked, never erased,
        // so every client socket in fds is still in clients
        for (const pollfd &entry : fds) {
            // nothing happened on this socket
            if (entry.revents == 0) {
                continue;
            }

            if (entry.fd == listen_fd) {
                if (entry.revents & POLLIN) {
                    accept_client();
                } else {
                    // the server cannot work without its listening socket
                    std::cerr << "Listening socket failed\n";
                    return false;
                }
                continue;
            }

            Client &client = clients.at(entry.fd);
            if (client.closing) {
                continue;
            }
            
            if (entry.revents & POLLIN) {
                read_from_client(client);
            } else if (entry.revents & (POLLHUP | POLLERR | POLLNVAL)) {
                client.closing = true;
            }
        }

        check_timeouts();

        remove_closing_clients();
    }
}