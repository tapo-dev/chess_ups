#pragma once

#include <string>
#include <vector>
#include <cstddef>

const size_t MAX_LINE_LENGTH = 1024;

bool send_line(int fd, const std::string &text);

// What read_lines found on the socket
enum class ReadResult {
    OK,
    CLOSED,  // the connection was closed or broken
    TOO_LONG // a line longer than MAX_LINE_LENGTH
};

ReadResult read_lines(int skt, std::string &inbuf, std::vector<std::string> &lines);

int create_listen_socket(const std::string &address, int port);
