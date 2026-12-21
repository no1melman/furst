#pragma once

#include <cstdint>
#include <memory>
#include <string>
#include <variant>
#include <vector>

namespace furst::ast {

// -- Types --

enum class BuiltinKind {
    I32,
    I64,
    Float,
    Double,
    String,
    Void,
    Bool,
    I8,
    I16,
    U8,
    U16,
    U32,
    U64,
    Char,
    RawPtr, // the pointee type is on each PointerOperation
    Slice   // every slice is { pointer, i64 length }, whatever it holds
};

struct ArrayType;

// The string is a fully qualified struct name
using TypeRef = std::variant<BuiltinKind, std::string, std::shared_ptr<const ArrayType>>;

struct ArrayType {
    TypeRef element = BuiltinKind::Void;
    uint64_t size = 0;
};

// -- Operators --

enum class Operator {
    Add,
    Subtract,
    Multiply,
    Divide,
    Remainder,
    Eq,
    Ne,
    Lt,
    Gt,
    Le,
    Ge,
    And,
    Or,
    BitAnd,
    BitOr,
    BitXor,
    Shl,
    Shr,
};

enum class UnaryOperator { Negate, Not, BitwiseNot };

enum class PointerOperator { Null, IsNull, Offset, Read, Write, Cast, SizeOf };

enum class SliceOperator { Length, Pointer, ItemOr, OfArray, Clamp };

// -- Source locations --

struct SourceLocation {
    int64_t start_line = 0;
    int64_t start_col = 0;
    int64_t end_line = 0;
    int64_t end_col = 0;
};

// -- Literals --

// int64_t holds i8/i16/i64, uint64_t holds u8..u64; the width comes from resolved_type.
// The byte vector is a `Slice<u8>`.
using LiteralValue = std::variant<int32_t, double, std::string, bool, int64_t, uint64_t, char32_t,
                                  std::vector<uint8_t>>;

// -- Expressions --

struct LetBinding;
struct FunctionCall;
struct Operation;
struct UnaryOperation;
struct Conversion;
struct PointerOperation;
struct SliceOperation;
struct StructConstruct;
struct ArrayConstruct;
struct ArrayFill;
struct FieldAccess;
struct IfExpression;
struct Unit {};

using ExpressionKind =
    std::variant<LetBinding, FunctionCall, Operation, std::string, LiteralValue, UnaryOperation,
                 Conversion, PointerOperation, SliceOperation, StructConstruct, ArrayConstruct,
                 ArrayFill, FieldAccess, IfExpression, Unit>;

struct Expression {
    std::unique_ptr<ExpressionKind> kind;
    TypeRef resolved_type = BuiltinKind::Void;
    SourceLocation location;
};

struct LetBinding {
    std::string name;
    TypeRef type = BuiltinKind::Void;
    Expression value;
};

struct FunctionCall {
    std::string name;
    std::vector<Expression> arguments;
};

struct Operation {
    Expression left;
    Operator op = Operator::Add;
    Expression right;
};

struct UnaryOperation {
    UnaryOperator op = UnaryOperator::Negate;
    Expression operand;
};

struct Conversion {
    TypeRef target = BuiltinKind::Void;
    Expression operand;
};

struct PointerOperation {
    PointerOperator op = PointerOperator::Null;
    TypeRef pointee = BuiltinKind::Void;
    std::vector<Expression> arguments;
};

struct SliceOperation {
    SliceOperator op = SliceOperator::Length;
    TypeRef element = BuiltinKind::Void;
    std::vector<Expression> arguments;
};

struct StructFieldInit {
    std::string name;
    Expression value;
};

struct StructConstruct {
    std::string struct_name; // fully qualified
    std::vector<StructFieldInit> fields;
};

struct ArrayConstruct {
    std::vector<Expression> elements;
};

struct ArrayFill {
    Expression value;
};

struct FieldAccess {
    Expression target;
    std::string field_name;
};

// An empty else_body means there is no `else` and the expression is unit
struct IfExpression {
    Expression condition;
    std::vector<Expression> then_body;
    std::vector<Expression> else_body;
};

// -- Top-level definitions --

struct Parameter {
    std::string name;
    TypeRef type = BuiltinKind::Void;
};

struct FunctionDef {
    std::string name;
    TypeRef return_type = BuiltinKind::Void;
    std::vector<Parameter> parameters;
    std::vector<Expression> body;
    SourceLocation location;
    std::vector<std::string> module_path;
    bool is_private = false;
};

struct StructDef {
    std::string name;
    std::vector<Parameter> fields;
    SourceLocation location;
    std::vector<std::string> module_path;
};

struct ExternDef {
    std::string name;
    std::string symbol;
    TypeRef return_type = BuiltinKind::Void;
    std::vector<Parameter> parameters;
    SourceLocation location;
    std::vector<std::string> module_path;
};

using TopLevel = std::variant<FunctionDef, StructDef, ExternDef>;

struct FurstModule {
    std::string source_file;
    std::vector<TopLevel> definitions;
};

} // namespace furst::ast
