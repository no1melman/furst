/**
 * Tree-sitter grammar for Furst (.fu). Mirrors what the compiler accepts
 * (frontend/src/compiler/Tokenise, Parse); keep the two in step.
 */

const PREC = {
  then: 0,
  user_operator: 1,
  or: 2,
  and: 3,
  compare: 4,
  bit_or: 5,
  bit_and: 6,
  shift: 7,
  additive: 8,
  multiplicative: 9,
  unary: 10,
  application: 11,
  primary: 12,
};

const sep1 = (rule, separator) => seq(rule, repeat(seq(separator, rule)));

module.exports = grammar({
  name: 'furst',

  externals: $ => [$._newline, $._indent, $._dedent, $.comment, $._error_sentinel],

  extras: $ => [/[ \t\f\r\n]/, $.comment],

  word: $ => $.identifier,

  rules: {
    source_file: $ => repeat($._item),

    _item: $ => choice(
      $.module_declaration,
      $.library_declaration,
      $.open_declaration,
      $.struct_declaration,
      $.extern_declaration,
      $._statement,
    ),

    module_declaration: $ => seq(
      'mod',
      field('name', $._module_name),
      choice($._newline, field('body', alias($._module_block, $.block))),
    ),

    _module_block: $ => seq(
      $._indent,
      repeat1(choice($.open_declaration, $.struct_declaration, $.extern_declaration, $._statement)),
      $._dedent,
    ),

    library_declaration: $ => seq('lib', field('name', $._module_name), $._newline),

    open_declaration: $ => seq('open', field('name', $._module_name), $._newline),

    _module_name: $ => choice($.identifier, $.qualified_name),

    struct_declaration: $ => seq(
      'struct',
      field('name', alias($.identifier, $.type_identifier)),
      optional(field('type_parameters', $.type_parameters)),
      field('body', $.field_declaration_list),
      $._newline,
    ),

    field_declaration_list: $ => seq(
      '{',
      optional($._newline),
      repeat(seq($.field_declaration, optional(choice(';', $._newline)))),
      '}',
    ),

    field_declaration: $ => seq(
      field('name', alias($.identifier, $.field_identifier)),
      ':',
      field('type', $._type),
    ),

    extern_declaration: $ => seq(
      optional($.visibility_modifier),
      'extern',
      optional(field('symbol', $.c_symbol)),
      field('name', $.identifier),
      field('parameters', alias($._extern_parameters, $.parameters)),
      ':',
      field('return_type', $._type),
      $._newline,
    ),

    c_symbol: _ => token(seq('"', /[a-zA-Z_][a-zA-Z0-9_]*/, '"')),

    _extern_parameters: $ => choice($.unit, repeat1($.typed_parameter)),

    _statement: $ => choice(
      $.let_definition,
      $.expression_statement,
    ),

    expression_statement: $ => seq($._expression, $._newline),

    let_definition: $ => seq(
      choice(
        seq(optional($.visibility_modifier), 'let', optional($.rec_modifier)),
        'and',
      ),
      field('name', choice($.identifier, $.operator_name)),
      optional(field('type_parameters', $.type_parameters)),
      optional(field('parameters', $.parameters)),
      optional(seq(':', field('return_type', $._type))),
      '=',
      choice(
        seq(field('value', $._expression), $._newline),
        field('body', $.block),
      ),
    ),

    visibility_modifier: _ => 'private',
    rec_modifier: _ => 'rec',

    operator_name: _ => token(seq('(', /[|<>+\-*\/]{1,5}/, ')')),

    type_parameters: $ => seq(
      token.immediate('<'),
      sep1(alias($.identifier, $.type_identifier), ','),
      '>',
    ),

    parameters: $ => repeat1($._parameter),

    _parameter: $ => choice(
      alias($.identifier, $.parameter),
      $.wildcard,
      $.unit,
      $.typed_parameter,
    ),

    typed_parameter: $ => seq(
      '(',
      field('name', choice(alias($.identifier, $.parameter), $.wildcard)),
      ':',
      field('type', $._type),
      ')',
    ),

    block: $ => seq($._indent, repeat1($._statement), $._dedent),

    // -- Types --

    _type: $ => choice($.type_identifier, $.generic_type, $.array_type, $.type_hole),

    type_identifier: $ => /[a-zA-Z][a-zA-Z0-9_]*(\.[a-zA-Z][a-zA-Z0-9_]*)*/,

    generic_type: $ => seq(
      field('name', $.type_identifier),
      token.immediate('<'),
      field('arguments', $.type_arguments),
    ),

    type_arguments: $ => seq(sep1($._type, ','), '>'),

    array_type: $ => seq(
      field('element', $._type),
      token.immediate('['),
      field('size', $.integer),
      ']',
    ),

    type_hole: _ => '_',

    // -- Expressions --

    _expression: $ => choice(
      $.then_expression,
      $._simple_expression,
    ),

    then_expression: $ => prec.right(PREC.then, seq(
      field('condition', $._simple_expression),
      'then',
      field('consequence', $._expression),
      optional(seq('|', field('alternative', $._expression))),
    )),

    _simple_expression: $ => choice(
      $.binary_expression,
      $.unary_expression,
      $.application,
      $._primary,
    ),

    binary_expression: $ => {
      const table = [
        [PREC.user_operator, $.user_operator],
        [PREC.or, '||'],
        [PREC.and, '&&'],
        [PREC.compare, choice('=', '<>', '<', '>', '<=', '>=')],
        [PREC.bit_or, choice('|||', '^^^')],
        [PREC.bit_and, '&&&'],
        [PREC.shift, choice('<<<', '>>>')],
        [PREC.additive, choice('+', '-')],
        [PREC.multiplicative, choice('*', '/', '%')],
      ];
      return choice(...table.map(([precedence, operator]) => prec.left(precedence, seq(
        field('left', $._simple_expression),
        field('operator', operator),
        field('right', $._simple_expression),
      ))));
    },

    user_operator: _ => /[|<>+\-*\/]{2,5}/,

    unary_expression: $ => prec(PREC.unary, seq(
      field('operator', choice('-', 'not', '~~~')),
      field('operand', $._simple_expression),
    )),

    application: $ => prec.left(PREC.application, seq(
      field('function', $._primary),
      repeat1(field('argument', $._primary)),
    )),

    _primary: $ => choice(
      $.identifier,
      $.qualified_name,
      $.parenthesized_expression,
      $.field_access,
      $.struct_expression,
      $.array_expression,
      $.integer,
      $.float,
      $.char,
      $.byte_string,
      $.boolean,
      $.unit,
    ),

    qualified_name: $ => seq(
      $.identifier,
      repeat1(seq(token.immediate('.'), alias(token.immediate(/[a-zA-Z_][a-zA-Z0-9_]*/), $.identifier))),
    ),

    parenthesized_expression: $ => seq('(', $._expression, ')'),

    field_access: $ => seq(
      field('object', $.parenthesized_expression),
      repeat1(seq(token.immediate('.'), field('field', alias(token.immediate(/[a-zA-Z_][a-zA-Z0-9_]*/), $.field_identifier)))),
    ),

    struct_expression: $ => prec(PREC.primary, seq(
      field('type', alias(choice($.identifier, $.qualified_name), $.type_identifier)),
      '{',
      optional($._newline),
      repeat(seq($.field_initializer, optional(choice(';', $._newline)))),
      '}',
    )),

    field_initializer: $ => seq(
      field('name', alias($.identifier, $.field_identifier)),
      '=',
      field('value', $._expression),
    ),

    array_expression: $ => seq(
      '[',
      optional($._newline),
      sep1($._expression, $._item_separator),
      optional($._item_separator),
      ']',
    ),

    _item_separator: $ => choice($._newline, seq(';', optional($._newline))),

    // -- Literals and names --

    integer: _ => token(choice(
      /0[xX][0-9a-fA-F][0-9a-fA-F_]*[a-zA-Z]*/,
      /0[bB][01][01_]*[a-zA-Z]*/,
      /[0-9][0-9_]*(y|s|uy|us|u|L|UL|uL)?/,
    )),

    float: _ => token(/[0-9][0-9_]*(\.[0-9][0-9_]*([eE][+-]?[0-9]+)?|[eE][+-]?[0-9]+)[fF]?/),

    char: _ => token(seq("'", choice(/[^'\\\n]/, /\\[ntr0\\'"]/, /\\u\{[0-9a-fA-F]+\}/), "'")),

    byte_string: _ => token(seq('b"', repeat(choice(/[\x00-\x09\x0B\x0C\x0E-\x21\x23-\x5B\x5D-\x7F]/, /\\[nrt0\\"]/, /\\x[0-9a-fA-F]{2}/)), '"')),

    boolean: _ => choice('true', 'false'),

    unit: _ => seq('(', ')'),

    wildcard: _ => '_',

    identifier: _ => /[a-zA-Z_][a-zA-Z0-9_]*/,
  },
});
