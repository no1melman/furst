; Later patterns win in Neovim: general captures first, specific ones after.

(comment) @comment

(identifier) @variable

(type_identifier) @type

((type_identifier) @type.builtin
  (#any-of? @type.builtin
    "i8" "i16" "i32" "i64" "u8" "u16" "u32" "u64" "float" "double" "bool" "char" "string" "unit"))

((type_identifier) @type.parameter
  (#match? @type.parameter "^([A-Z]|T[A-Z0-9][A-Za-z0-9]*)$"))

(type_hole) @variable.builtin

; Keywords

[
  "let"
  "and"
  "mod"
  "open"
  "lib"
  "struct"
  "extern"
] @keyword

(rec_modifier) @keyword

(visibility_modifier) @keyword.modifier

"then" @keyword.conditional

"not" @keyword.operator

; Names

(qualified_name
  (identifier) @property .)

(field_identifier) @property

(module_declaration
  name: [
    (identifier) @module
    (qualified_name
      (identifier) @module)
  ])

(open_declaration
  name: [
    (identifier) @module
    (qualified_name
      (identifier) @module)
  ])

(library_declaration
  name: [
    (identifier) @module
    (qualified_name
      (identifier) @module)
  ])

(parameter) @variable.parameter

(wildcard) @variable.builtin

(application
  function: (identifier) @function.call)

(application
  function: (qualified_name
    (identifier) @function.call .))

((application
  function: (identifier) @function.builtin)
  (#any-of? @function.builtin
    "i8" "i16" "i32" "i64" "u8" "u16" "u32" "u64" "float" "double" "char" "ignore"))

(let_definition
  name: (identifier) @variable)

(let_definition
  name: (identifier) @function
  parameters: (parameters))

(let_definition
  name: (operator_name) @operator)

(extern_declaration
  name: (identifier) @function)

; Literals

(c_symbol) @string

(integer) @number

(float) @number.float

(char) @character
(byte_string) @string

(boolean) @boolean

(unit) @constant.builtin

; Operators and punctuation

(binary_expression
  operator: _ @operator)

(unary_expression
  [
    "-"
    "~~~"
  ] @operator)

(let_definition
  "=" @operator)

(field_initializer
  "=" @operator)

[
  ":"
  "|"
  ","
  ";"
  "."
] @punctuation.delimiter

[
  "("
  ")"
  "{"
  "}"
  "["
  "]"
] @punctuation.bracket

(type_parameters
  [
    "<"
    ">"
  ] @punctuation.bracket)

(generic_type
  "<" @punctuation.bracket)

(type_arguments
  ">" @punctuation.bracket)
