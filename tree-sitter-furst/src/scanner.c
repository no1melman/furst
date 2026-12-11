// Layout tokens for Furst's offside rule, after tree-sitter-python's scanner.
// A row indented deeper than the one before it opens a block (INDENT); a shallower
// row closes blocks (one DEDENT per call); a row at the same depth ends the
// statement (NEWLINE). A row starting with a lone `|` continues a `then`.

#include "tree_sitter/array.h"
#include "tree_sitter/parser.h"

#include <stdint.h>
#include <string.h>

enum TokenType { NEWLINE, INDENT, DEDENT, COMMENT, ERROR_SENTINEL };

typedef struct {
    Array(uint16_t) indents;
} Scanner;

static void skip(TSLexer *lexer) { lexer->advance(lexer, true); }

void *tree_sitter_furst_external_scanner_create(void) {
    Scanner *scanner = ts_calloc(1, sizeof(Scanner));
    array_init(&scanner->indents);
    array_push(&scanner->indents, 0);
    return scanner;
}

void tree_sitter_furst_external_scanner_destroy(void *payload) {
    Scanner *scanner = (Scanner *)payload;
    array_delete(&scanner->indents);
    ts_free(scanner);
}

unsigned tree_sitter_furst_external_scanner_serialize(void *payload, char *buffer) {
    Scanner *scanner = (Scanner *)payload;
    unsigned size = 0;
    for (uint32_t i = 1; i < scanner->indents.size && size + sizeof(uint16_t) <= TREE_SITTER_SERIALIZATION_BUFFER_SIZE;
         i++) {
        memcpy(buffer + size, array_get(&scanner->indents, i), sizeof(uint16_t));
        size += sizeof(uint16_t);
    }
    return size;
}

void tree_sitter_furst_external_scanner_deserialize(void *payload, const char *buffer, unsigned length) {
    Scanner *scanner = (Scanner *)payload;
    array_clear(&scanner->indents);
    array_push(&scanner->indents, 0);
    for (unsigned i = 0; i + sizeof(uint16_t) <= length; i += sizeof(uint16_t)) {
        uint16_t indent;
        memcpy(&indent, buffer + i, sizeof(uint16_t));
        array_push(&scanner->indents, indent);
    }
}

bool tree_sitter_furst_external_scanner_scan(void *payload, TSLexer *lexer, const bool *valid_symbols) {
    Scanner *scanner = (Scanner *)payload;
    if (valid_symbols[ERROR_SENTINEL]) {
        return false;
    }

    lexer->mark_end(lexer);

    bool at_line_start = lexer->get_column(lexer) == 0;
    bool found_end_of_line = false;
    uint32_t indent = 0;
    for (;;) {
        if (lexer->lookahead == '\n') {
            found_end_of_line = true;
            indent = 0;
            skip(lexer);
        } else if (lexer->lookahead == ' ') {
            indent++;
            skip(lexer);
        } else if (lexer->lookahead == '\t') {
            indent += 8;
            skip(lexer);
        } else if (lexer->lookahead == '\r' || lexer->lookahead == '\f') {
            skip(lexer);
        } else if (lexer->eof(lexer)) {
            found_end_of_line = true;
            indent = 0;
            break;
        } else {
            break;
        }
    }

    if ((found_end_of_line || at_line_start) && lexer->lookahead == '/' && valid_symbols[COMMENT]) {
        lexer->advance(lexer, false);
        if (lexer->lookahead != '/') {
            return false;
        }
        while (lexer->lookahead != '\n' && !lexer->eof(lexer)) {
            lexer->advance(lexer, false);
        }
        lexer->mark_end(lexer);
        lexer->result_symbol = COMMENT;
        return true;
    }

    if (!found_end_of_line) {
        return false;
    }

    if (lexer->lookahead == '|' && !lexer->eof(lexer)) {
        skip(lexer);
        if (lexer->lookahead != '|') {
            return false;
        }
    }

    uint16_t current = *array_back(&scanner->indents);

    if (valid_symbols[INDENT] && indent > current) {
        array_push(&scanner->indents, (uint16_t)indent);
        lexer->result_symbol = INDENT;
        return true;
    }

    if (valid_symbols[DEDENT] && indent < current && scanner->indents.size > 1) {
        array_pop(&scanner->indents);
        lexer->result_symbol = DEDENT;
        return true;
    }

    if (valid_symbols[NEWLINE]) {
        lexer->result_symbol = NEWLINE;
        return true;
    }

    return false;
}
