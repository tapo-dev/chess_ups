#pragma once

#include <string>

struct Board {
    char squares[8][8] = {}; // [file][rank], 0-7 each: a1 is [0][0], h8 is [7][7]
    bool white_to_move = true;
    int fullmove = 1; // FEN move number: starts at 1, goes up after every black move
};

struct Square {
    int file;
    int rank;
};

// Sets the board to default starting position
void set_start_pos(Board &board);

// Piece color; '.' is neither
bool is_white(char c);
bool is_black(char c);

// Moves the piece from a square to another
void make_move(Board &board, Square from, Square to);

// Can the piece on from physically go to to; ignores whose turn it is and check
bool can_move(const Board &board, Square from, Square to);

// Is this side's king attacked
bool in_check(const Board &board, bool white);

// Can the side to move play this: its own piece, moving by the rules, not leaving its king in check
bool is_legal(const Board &board, Square from, Square to);

// False means the game is over: checkmate if the side to move is in check, stalemate otherwise
bool has_any_legal_move(const Board &board);

// The position as FEN
std::string to_fen(const Board &board);
