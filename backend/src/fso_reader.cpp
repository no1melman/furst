#include "fso_reader.h"
#include "furst_ast.pb.h"

#include <array>
#include <cstdint>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <iostream>

namespace furst {

static constexpr std::array<uint8_t, 4> FSO_MAGIC = {'F', 'S', 'O', 0};
static constexpr uint16_t FSO_VERSION = 1;
static constexpr size_t HEADER_SIZE = 8;

// -- Type mapping --

static ast::BuiltinKind map_builtin_kind(::furst::BuiltinType_Kind kind) {
    switch (kind) {
    case ::furst::BuiltinType_Kind_I32:
        return ast::BuiltinKind::I32;
    case ::furst::BuiltinType_Kind_I64:
        return ast::BuiltinKind::I64;
    case ::furst::BuiltinType_Kind_FLOAT:
        return ast::BuiltinKind::Float;
    case ::furst::BuiltinType_Kind_DOUBLE:
        return ast::BuiltinKind::Double;
    case ::furst::BuiltinType_Kind_STRING:
        return ast::BuiltinKind::String;
    case ::furst::BuiltinType_Kind_VOID:
        return ast::BuiltinKind::Void;
    case ::furst::BuiltinType_Kind_BOOL:
        return ast::BuiltinKind::Bool;
    case ::furst::BuiltinType_Kind_I8:
        return ast::BuiltinKind::I8;
    case ::furst::BuiltinType_Kind_I16:
        return ast::BuiltinKind::I16;
    case ::furst::BuiltinType_Kind_U8:
        return ast::BuiltinKind::U8;
    case ::furst::BuiltinType_Kind_U16:
        return ast::BuiltinKind::U16;
    case ::furst::BuiltinType_Kind_U32:
        return ast::BuiltinKind::U32;
    case ::furst::BuiltinType_Kind_U64:
        return ast::BuiltinKind::U64;
    case ::furst::BuiltinType_Kind_CHAR:
        return ast::BuiltinKind::Char;
    case ::furst::BuiltinType_Kind_RAW_PTR:
        return ast::BuiltinKind::RawPtr;
    case ::furst::BuiltinType_Kind_SLICE:
        return ast::BuiltinKind::Slice;
    default:
        std::cerr << "fatal: unknown builtin kind: " << kind << "\n";
        std::abort();
    }
}

static ast::TypeRef map_type_ref(const ::furst::TypeRef& proto) {
    if (proto.has_builtin()) {
        return map_builtin_kind(proto.builtin().kind());
    }
    if (proto.has_user_defined()) {
        return proto.user_defined();
    }
    if (proto.has_array()) {
        return std::make_shared<const ast::ArrayType>(ast::ArrayType{
            .element = map_type_ref(proto.array().element()),
            .size = static_cast<uint64_t>(proto.array().size()),
        });
    }
    return ast::BuiltinKind::Void;
}

static ast::SourceLocation map_source_location(const ::furst::SourceLocation& proto) {
    return ast::SourceLocation{
        .start_line = proto.start_line(),
        .start_col = proto.start_col(),
        .end_line = proto.end_line(),
        .end_col = proto.end_col(),
    };
}

// -- Expression mapping --

static ast::Operator map_operator(::furst::Operator op) {
    switch (op) {
    case ::furst::OP_ADD:
        return ast::Operator::Add;
    case ::furst::OP_SUBTRACT:
        return ast::Operator::Subtract;
    case ::furst::OP_MULTIPLY:
        return ast::Operator::Multiply;
    case ::furst::OP_DIVIDE:
        return ast::Operator::Divide;
    case ::furst::OP_REMAINDER:
        return ast::Operator::Remainder;
    case ::furst::OP_EQ:
        return ast::Operator::Eq;
    case ::furst::OP_NE:
        return ast::Operator::Ne;
    case ::furst::OP_LT:
        return ast::Operator::Lt;
    case ::furst::OP_GT:
        return ast::Operator::Gt;
    case ::furst::OP_LE:
        return ast::Operator::Le;
    case ::furst::OP_GE:
        return ast::Operator::Ge;
    case ::furst::OP_AND:
        return ast::Operator::And;
    case ::furst::OP_OR:
        return ast::Operator::Or;
    case ::furst::OP_BAND:
        return ast::Operator::BitAnd;
    case ::furst::OP_BOR:
        return ast::Operator::BitOr;
    case ::furst::OP_BXOR:
        return ast::Operator::BitXor;
    case ::furst::OP_SHL:
        return ast::Operator::Shl;
    case ::furst::OP_SHR:
        return ast::Operator::Shr;
    default:
        std::cerr << "fatal: unknown operator: " << op << "\n";
        std::abort();
    }
}

static ast::Expression map_expression(const ::furst::Expression& proto);

static ast::LetBinding map_let_binding(const ::furst::LetBinding& proto) {
    return ast::LetBinding{
        .name = proto.name(),
        .type = map_type_ref(proto.type()),
        .value = map_expression(proto.value()),
    };
}

static ast::FunctionCall map_function_call(const ::furst::FunctionCall& proto) {
    auto args = std::vector<ast::Expression>{};
    args.reserve(proto.arguments_size());
    for (const auto& arg : proto.arguments()) {
        args.push_back(map_expression(arg));
    }
    return ast::FunctionCall{
        .name = proto.name(),
        .arguments = std::move(args),
    };
}

static ast::Operation map_operation(const ::furst::Operation& proto) {
    return ast::Operation{
        .left = map_expression(proto.left()),
        .op = map_operator(proto.op()),
        .right = map_expression(proto.right()),
    };
}

static ast::UnaryOperator map_unary_operator(::furst::UnaryOperation_Kind kind) {
    switch (kind) {
    case ::furst::UnaryOperation_Kind_NEGATE:
        return ast::UnaryOperator::Negate;
    case ::furst::UnaryOperation_Kind_NOT:
        return ast::UnaryOperator::Not;
    case ::furst::UnaryOperation_Kind_BITWISE_NOT:
        return ast::UnaryOperator::BitwiseNot;
    default:
        std::cerr << "fatal: unknown unary operator: " << kind << "\n";
        std::abort();
    }
}

static ast::UnaryOperation map_unary(const ::furst::UnaryOperation& proto) {
    return ast::UnaryOperation{
        .op = map_unary_operator(proto.op()),
        .operand = map_expression(proto.operand()),
    };
}

static ast::Conversion map_conversion(const ::furst::Conversion& proto) {
    return ast::Conversion{
        .target = map_type_ref(proto.target()),
        .operand = map_expression(proto.operand()),
    };
}

static ast::PointerOperator map_pointer_operator(::furst::PointerOperation_Kind kind) {
    switch (kind) {
    case ::furst::PointerOperation_Kind_NULL_POINTER:
        return ast::PointerOperator::Null;
    case ::furst::PointerOperation_Kind_IS_NULL:
        return ast::PointerOperator::IsNull;
    case ::furst::PointerOperation_Kind_OFFSET:
        return ast::PointerOperator::Offset;
    case ::furst::PointerOperation_Kind_READ:
        return ast::PointerOperator::Read;
    case ::furst::PointerOperation_Kind_WRITE:
        return ast::PointerOperator::Write;
    case ::furst::PointerOperation_Kind_CAST:
        return ast::PointerOperator::Cast;
    case ::furst::PointerOperation_Kind_SIZE_OF:
        return ast::PointerOperator::SizeOf;
    default:
        std::cerr << "fatal: unknown pointer operation: " << kind << "\n";
        std::abort();
    }
}

static ast::SliceOperator map_slice_operator(::furst::SliceOperation_Kind kind) {
    switch (kind) {
    case ::furst::SliceOperation_Kind_LENGTH:
        return ast::SliceOperator::Length;
    case ::furst::SliceOperation_Kind_POINTER:
        return ast::SliceOperator::Pointer;
    case ::furst::SliceOperation_Kind_ITEM_OR:
        return ast::SliceOperator::ItemOr;
    case ::furst::SliceOperation_Kind_OF_ARRAY:
        return ast::SliceOperator::OfArray;
    case ::furst::SliceOperation_Kind_CLAMP:
        return ast::SliceOperator::Clamp;
    default:
        std::cerr << "fatal: unknown slice operation: " << kind << "\n";
        std::abort();
    }
}

static ast::StructConstruct map_struct_construct(const ::furst::StructConstruct& proto) {
    auto fields = std::vector<ast::StructFieldInit>{};
    fields.reserve(proto.fields_size());
    for (const auto& f : proto.fields()) {
        fields.push_back(ast::StructFieldInit{
            .name = f.name(),
            .value = map_expression(f.value()),
        });
    }
    return ast::StructConstruct{
        .struct_name = proto.struct_name(),
        .fields = std::move(fields),
    };
}

static ast::FieldAccess map_field_access(const ::furst::FieldAccess& proto) {
    return ast::FieldAccess{
        .target = map_expression(proto.target()),
        .field_name = proto.field_name(),
    };
}

static std::vector<ast::Expression>
map_body(const google::protobuf::RepeatedPtrField<::furst::Expression>& proto) {
    auto body = std::vector<ast::Expression>{};
    body.reserve(proto.size());
    for (const auto& e : proto) {
        body.push_back(map_expression(e));
    }
    return body;
}

static ast::PointerOperation map_pointer_operation(const ::furst::PointerOperation& proto) {
    return ast::PointerOperation{
        .op = map_pointer_operator(proto.op()),
        .pointee = map_type_ref(proto.pointee()),
        .arguments = map_body(proto.arguments()),
    };
}

static ast::SliceOperation map_slice_operation(const ::furst::SliceOperation& proto) {
    return ast::SliceOperation{
        .op = map_slice_operator(proto.op()),
        .element = map_type_ref(proto.element()),
        .arguments = map_body(proto.arguments()),
    };
}

static ast::IfExpression map_if(const ::furst::IfExpression& proto) {
    return ast::IfExpression{
        .condition = map_expression(proto.condition()),
        .then_body = map_body(proto.then_body()),
        .else_body = map_body(proto.else_body()),
    };
}

static ast::Expression map_expression(const ::furst::Expression& proto) {
    auto kind = std::make_unique<ast::ExpressionKind>();

    if (proto.has_let_binding()) {
        *kind = map_let_binding(proto.let_binding());
    } else if (proto.has_function_call()) {
        *kind = map_function_call(proto.function_call());
    } else if (proto.has_operation()) {
        *kind = map_operation(proto.operation());
    } else if (proto.has_struct_construct()) {
        *kind = map_struct_construct(proto.struct_construct());
    } else if (proto.has_array_construct()) {
        *kind = ast::ArrayConstruct{.elements = map_body(proto.array_construct().elements())};
    } else if (proto.has_array_fill()) {
        *kind = ast::ArrayFill{.value = map_expression(proto.array_fill().value())};
    } else if (proto.has_field_access()) {
        *kind = map_field_access(proto.field_access());
    } else if (proto.has_identifier()) {
        *kind = proto.identifier();
    } else if (proto.has_literal()) {
        const auto& lit = proto.literal();
        if (lit.has_int_literal()) {
            *kind = ast::LiteralValue{lit.int_literal()};
        } else if (lit.has_float_literal()) {
            *kind = ast::LiteralValue{lit.float_literal()};
        } else if (lit.has_string_literal()) {
            *kind = ast::LiteralValue{lit.string_literal()};
        } else if (lit.has_bool_literal()) {
            *kind = ast::LiteralValue{lit.bool_literal()};
        } else if (lit.has_int64_literal()) {
            *kind = ast::LiteralValue{static_cast<int64_t>(lit.int64_literal())};
        } else if (lit.has_uint64_literal()) {
            *kind = ast::LiteralValue{static_cast<uint64_t>(lit.uint64_literal())};
        } else if (lit.has_char_literal()) {
            *kind = ast::LiteralValue{static_cast<char32_t>(lit.char_literal())};
        } else if (lit.has_bytes_literal()) {
            const auto& bytes = lit.bytes_literal();
            *kind = ast::LiteralValue{std::vector<uint8_t>(bytes.begin(), bytes.end())};
        }
    } else if (proto.has_unary()) {
        *kind = map_unary(proto.unary());
    } else if (proto.has_if_expr()) {
        *kind = map_if(proto.if_expr());
    } else if (proto.has_unit()) {
        *kind = ast::Unit{};
    } else if (proto.has_conversion()) {
        *kind = map_conversion(proto.conversion());
    } else if (proto.has_pointer_operation()) {
        *kind = map_pointer_operation(proto.pointer_operation());
    } else if (proto.has_slice_operation()) {
        *kind = map_slice_operation(proto.slice_operation());
    }

    return ast::Expression{
        .kind = std::move(kind),
        .resolved_type = map_type_ref(proto.resolved_type()),
        .location = map_source_location(proto.location()),
    };
}

// -- Top-level mapping --

static ast::Parameter map_parameter(const ::furst::Parameter& proto) {
    return ast::Parameter{
        .name = proto.name(),
        .type = map_type_ref(proto.type()),
    };
}

static ast::FunctionDef map_function_def(const ::furst::FunctionDef& proto) {
    auto params = std::vector<ast::Parameter>{};
    params.reserve(proto.parameters_size());
    for (const auto& p : proto.parameters()) {
        params.push_back(map_parameter(p));
    }

    auto body = std::vector<ast::Expression>{};
    body.reserve(proto.body_size());
    for (const auto& e : proto.body()) {
        body.push_back(map_expression(e));
    }

    auto mod_path = std::vector<std::string>{};
    mod_path.reserve(proto.module_path_size());
    for (const auto& p : proto.module_path()) {
        mod_path.push_back(p);
    }

    return ast::FunctionDef{
        .name = proto.name(),
        .return_type = map_type_ref(proto.return_type()),
        .parameters = std::move(params),
        .body = std::move(body),
        .location = map_source_location(proto.location()),
        .module_path = std::move(mod_path),
        .is_private = proto.is_private(),
    };
}

static ast::StructDef map_struct_def(const ::furst::StructDef& proto) {
    auto fields = std::vector<ast::Parameter>{};
    fields.reserve(proto.fields_size());
    for (const auto& f : proto.fields()) {
        fields.push_back(map_parameter(f));
    }

    auto mod_path = std::vector<std::string>{};
    mod_path.reserve(proto.module_path_size());
    for (const auto& p : proto.module_path()) {
        mod_path.push_back(p);
    }

    return ast::StructDef{
        .name = proto.name(),
        .fields = std::move(fields),
        .location = map_source_location(proto.location()),
        .module_path = std::move(mod_path),
    };
}

static ast::ExternDef map_extern_def(const ::furst::ExternDef& proto) {
    auto params = std::vector<ast::Parameter>{};
    params.reserve(proto.parameters_size());
    for (const auto& p : proto.parameters()) {
        params.push_back(map_parameter(p));
    }

    return ast::ExternDef{
        .name = proto.name(),
        .symbol = proto.symbol(),
        .return_type = map_type_ref(proto.return_type()),
        .parameters = std::move(params),
        .location = map_source_location(proto.location()),
        .module_path = {proto.module_path().begin(), proto.module_path().end()},
    };
}

// -- Public API --

Result<ast::FurstModule, CompileError> read_fso(const std::string& path) {
    auto file = std::ifstream(path, std::ios::binary);
    if (!file.is_open()) {
        return CompileError(FileNotFound{.path = path});
    }

    // Read and validate header
    auto header = std::array<uint8_t, HEADER_SIZE>{};
    file.read(reinterpret_cast<char*>(header.data()), HEADER_SIZE);

    if (file.gcount() < static_cast<std::streamsize>(HEADER_SIZE)) {
        return CompileError(InvalidHeader{.path = path, .detail = "file too short"});
    }

    if (header[0] != FSO_MAGIC[0] || header[1] != FSO_MAGIC[1] || header[2] != FSO_MAGIC[2] ||
        header[3] != FSO_MAGIC[3]) {
        return CompileError(InvalidHeader{.path = path, .detail = "bad magic bytes"});
    }

    uint16_t version = 0;
    std::memcpy(&version, &header[4], sizeof(version));
    if (version != FSO_VERSION) {
        return CompileError(InvalidHeader{
            .path = path, .detail = "unsupported version " + std::to_string(version)});
    }

    // Read protobuf payload
    auto content = std::string(std::istreambuf_iterator<char>(file), {});

    auto proto_module = ::furst::FurstModule{};
    if (!proto_module.ParseFromString(content)) {
        return CompileError(MalformedProto{.path = path, .detail = "protobuf parse failed"});
    }

    // Map to internal types
    auto defs = std::vector<ast::TopLevel>{};
    defs.reserve(proto_module.definitions_size());
    for (const auto& tl : proto_module.definitions()) {
        if (tl.has_function()) {
            defs.push_back(map_function_def(tl.function()));
        } else if (tl.has_struct_def()) {
            defs.push_back(map_struct_def(tl.struct_def()));
        } else if (tl.has_extern_def()) {
            defs.push_back(map_extern_def(tl.extern_def()));
        }
    }

    return ast::FurstModule{
        .source_file = proto_module.source_file(),
        .definitions = std::move(defs),
    };
}

} // namespace furst
