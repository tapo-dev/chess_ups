#include <cctype>
#include <string>
#include <cstdlib>

#include "chess.h"

void set_start_pos(Board &board) {
    for (int rank = 2; rank < 6; rank++) { // ranks 3-6
        for (int file = 0; file < 8; file++) {
            board.squares[file][rank] = '.';
        }
    }

    for (int file = 0; file < 8; file++) {
        board.squares[file][1] = 'P';
        board.squares[file][6] = 'p';
    }

    const char *back = "RNBQKBNR";
    for (int file = 0; file < 8; file++) {
        board.squares[file][0] = back[file];
        board.squares[file][7] = tolower(back[file]);
    }

    board.white_to_move = true;
    board.fullmove = 1;
}

bool is_white(char c) { return c >= 'A' && c <= 'Z'; }

bool is_black(char c) { return c >= 'a' && c <= 'z'; }

void make_move(Board &board, Square from, Square to) {
    char piece = board.squares[from.file][from.rank];
    char &target = board.squares[to.file][to.rank];

    board.squares[from.file][from.rank] = '.';

    // white pawn upgrading to queen
    if (piece == 'P' && to.rank == 7) {
        piece = 'Q';
    }
    // black pawn upgrading to queen
    if (piece == 'p' && to.rank == 0) {
        piece = 'q';
    }

    target = piece;

    if (!board.white_to_move) {
        board.fullmove++;
    }
    board.white_to_move = !board.white_to_move;
}

// -1, 0 or 1
static int sign(int x) {
    return (x > 0) - (x < 0);
}

// Are all squares strictly between from and to empty; they must lie on one line or diagonal
static bool path_clear(const Board &board, Square from, Square to) {
    int step_file = sign(to.file - from.file);
    int step_rank = sign(to.rank - from.rank);
    int file = from.file + step_file;
    int rank = from.rank + step_rank;
    while (file != to.file || rank != to.rank) {
        if (board.squares[file][rank] != '.') {
            return false;
        }
        file += step_file;
        rank += step_rank;
    }
    return true;
}

bool can_move(const Board &board, Square from, Square to) {
    char piece = board.squares[from.file][from.rank];
    char target = board.squares[to.file][to.rank];
    if (piece == '.' || (from.file == to.file && from.rank == to.rank)) {
        return false;
    }

    // colour comes from the piece, not white_to_move: in_check asks about the opponent's pieces
    bool white = is_white(piece);
    if (white ? is_white(target) : is_black(target)) {
        return false;
    }

    int df = to.file - from.file; // columns moved: + right, - left
    int dr = to.rank - from.rank; // rows moved: + up (towards black), - down
    int abs_df = std::abs(df);    // same without the direction
    int abs_dr = std::abs(dr);

    switch (tolower(piece)) {
        case 'n':
            return (abs_df == 1 && abs_dr == 2) || (abs_df == 2 && abs_dr == 1);
        case 'k':
            return abs_df <= 1 && abs_dr <= 1;
        case 'r':
            return (df == 0 || dr == 0) && path_clear(board, from, to);
        case 'b':
            return abs_df == abs_dr && path_clear(board, from, to);
        case 'q':
            return (df == 0 || dr == 0 || abs_df == abs_dr) && path_clear(board, from, to);
        case 'p': {
            int dir = white ? 1 : -1;
            int start_rank = white ? 1 : 6;
            if (df == 0 && dr == dir) {
                return target == '.';
            }
            if (df == 0 && dr == 2 * dir && from.rank == start_rank) {
                return target == '.' && board.squares[from.file][from.rank + dir] == '.';
            }
            if (abs_df == 1 && dr == dir) {
                return target != '.'; // only a capture; own pieces were ruled out above
            }
            return false;
        }
    }
    return false;
}

bool in_check(const Board &board, bool white) {
    char king_char = white ? 'K' : 'k';
    Square king{-1, -1};
    for (int file = 0; file < 8; file++) {
        for (int rank = 0; rank < 8; rank++) {
            if (board.squares[file][rank] == king_char) {
                king = Square{file, rank};
            }
        }
    }
    if (king.file == -1) { // no king, cannot happen in a real game
        return false;
    }

    // can_move already refuses a piece of the king's own colour, so every square can be asked
    for (int file = 0; file < 8; file++) {
        for (int rank = 0; rank < 8; rank++) {
            if (can_move(board, Square{file, rank}, king)) {
                return true;
            }
        }
    }
    return false;
}

bool is_legal(const Board &board, Square from, Square to) {
    char piece = board.squares[from.file][from.rank];
    bool white = board.white_to_move; // make_move flips it, so remember the mover now
    if (white ? !is_white(piece) : !is_black(piece)) {
        return false;
    }
    if (!can_move(board, from, to)) {
        return false;
    }

    // play it on a copy: the move is legal only if it does not leave the mover's own king in check
    Board copy = board;
    make_move(copy, from, to);
    return !in_check(copy, white);
}

// Tries every from/to pair, 64 * 64 calls of is_legal
bool has_any_legal_move(const Board &board) {
    for (int from_file = 0; from_file < 8; from_file++) {
        for (int from_rank = 0; from_rank < 8; from_rank++) {
            for (int to_file = 0; to_file < 8; to_file++) {
                for (int to_rank = 0; to_rank < 8; to_rank++) {
                    if (is_legal(board, Square{from_file, from_rank}, Square{to_file, to_rank})) {
                        return true;
                    }
                }
            }
        }
    }
    return false;
}

std::string to_fen(const Board &board) {
    std::string fen;
    for (int rank = 7; rank >= 0; rank--) { // FEN starts with rank 8
        int empty = 0;
        for (int file = 0; file < 8; file++) {
            char c = board.squares[file][rank];
            if (c == '.') {
                empty++;
                continue;
            }
            if (empty > 0) {
                fen += std::to_string(empty);
                empty = 0;
            }
            fen += c;
        }
        if (empty > 0) {
            fen += std::to_string(empty);
        }
        if (rank > 0) {
            fen += '/';
        }
    }
    // no castling, no en passant; the half-move clock is only for the 50-move rule, which we do not have
    fen += board.white_to_move ? " w" : " b";
    fen += " - - 0 " + std::to_string(board.fullmove);
    return fen;
}
