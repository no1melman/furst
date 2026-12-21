#include "emitter.h"
#include "backend.h"

#include <llvm/IR/DIBuilder.h>
#include <llvm/IR/InstIterator.h>
#include <llvm/IR/IRBuilder.h>
#include <llvm/IR/LegacyPassManager.h>
#include <llvm/IR/Verifier.h>
#include <llvm/MC/TargetRegistry.h>
#include <llvm/Passes/PassBuilder.h>
#include <llvm/Support/FileSystem.h>
#include <llvm/Support/raw_ostream.h>
#include <llvm/Support/TargetSelect.h>
#include <llvm/Target/TargetMachine.h>
#include <llvm/Target/TargetOptions.h>
#include <llvm/TargetParser/Host.h>

#include <algorithm>
#include <fstream>
#include <optional>
#include <sstream>
#include <unordered_map>
#include <vector>

namespace furst {

// A unit name maps to nullptr
using NamedValues = std::unordered_map<std::string, llvm::Value*>;
using NameMap = std::unordered_map<std::string, std::string>;

static constexpr auto entry_name = "main";

struct StructInfo {
    llvm::StructType* type = nullptr;
    std::vector<std::string> field_names;
};

// Keyed by fully qualified struct name, which is also the LLVM struct type name
using StructRegistry = std::unordered_map<std::string, StructInfo>;

// Debug info context passed through emission functions
struct DebugCtx {
    llvm::DIBuilder* dib = nullptr;
    llvm::DICompileUnit* cu = nullptr;
    llvm::DIFile* file = nullptr;
    llvm::DIScope* scope = nullptr;
};

static void set_debug_loc(llvm::IRBuilder<>& builder, const DebugCtx& dbg,
                          const ast::SourceLocation& loc) {
    if (dbg.scope == nullptr || loc.start_line == 0) {
        return;
    }
    builder.SetCurrentDebugLocation(
        llvm::DILocation::get(builder.getContext(), static_cast<unsigned>(loc.start_line),
                              static_cast<unsigned>(loc.start_col), dbg.scope));
}

static std::optional<ast::BuiltinKind> builtin_of(const ast::TypeRef& type_ref) {
    if (std::holds_alternative<ast::BuiltinKind>(type_ref)) {
        return std::get<ast::BuiltinKind>(type_ref);
    }
    return std::nullopt;
}

// unit has no runtime value: unit parameters and arguments are dropped, unit functions return void
static bool is_unit(const ast::TypeRef& type_ref) {
    return builtin_of(type_ref) == ast::BuiltinKind::Void;
}

// Unsigned types pick udiv/urem/lshr/icmp u*/zext/uitofp; bool and char order as unsigned.
static bool is_unsigned(const ast::TypeRef& type_ref) {
    switch (builtin_of(type_ref).value_or(ast::BuiltinKind::I32)) {
    case ast::BuiltinKind::U8:
    case ast::BuiltinKind::U16:
    case ast::BuiltinKind::U32:
    case ast::BuiltinKind::U64:
    case ast::BuiltinKind::Char:
    case ast::BuiltinKind::Bool:
        return true;
    default:
        return false;
    }
}

// Returns nullptr for an unknown user-defined type
static llvm::Type* resolve_type(llvm::LLVMContext& ctx, const StructRegistry& structs,
                                const ast::TypeRef& type_ref) {
    if (std::holds_alternative<ast::BuiltinKind>(type_ref)) {
        switch (std::get<ast::BuiltinKind>(type_ref)) {
        case ast::BuiltinKind::I32:
        case ast::BuiltinKind::U32:
        case ast::BuiltinKind::Char:
            return llvm::Type::getInt32Ty(ctx);
        case ast::BuiltinKind::I64:
        case ast::BuiltinKind::U64:
            return llvm::Type::getInt64Ty(ctx);
        case ast::BuiltinKind::I8:
        case ast::BuiltinKind::U8:
            return llvm::Type::getInt8Ty(ctx);
        case ast::BuiltinKind::I16:
        case ast::BuiltinKind::U16:
            return llvm::Type::getInt16Ty(ctx);
        case ast::BuiltinKind::Bool:
            return llvm::Type::getInt1Ty(ctx);
        case ast::BuiltinKind::Float:
            return llvm::Type::getFloatTy(ctx);
        case ast::BuiltinKind::Double:
            return llvm::Type::getDoubleTy(ctx);
        case ast::BuiltinKind::Void:
            return llvm::Type::getVoidTy(ctx);
        case ast::BuiltinKind::String:
        case ast::BuiltinKind::RawPtr:
            return llvm::PointerType::getUnqual(ctx);
        case ast::BuiltinKind::Slice:
            return llvm::StructType::get(
                ctx, {llvm::PointerType::getUnqual(ctx), llvm::Type::getInt64Ty(ctx)});
        }
    }
    if (const auto* array = std::get_if<std::shared_ptr<const ast::ArrayType>>(&type_ref)) {
        auto* element = resolve_type(ctx, structs, (*array)->element);
        return element != nullptr && !element->isVoidTy()
                   ? llvm::ArrayType::get(element, (*array)->size)
                   : nullptr;
    }
    auto it = structs.find(std::get<std::string>(type_ref));
    return it != structs.end() ? it->second.type : nullptr;
}

static const StructInfo* struct_info_for(const StructRegistry& structs, llvm::Type* type) {
    auto* struct_type = llvm::dyn_cast<llvm::StructType>(type);
    if (struct_type == nullptr || !struct_type->hasName()) {
        return nullptr;
    }
    auto it = structs.find(struct_type->getName().str());
    return it != structs.end() ? &it->second : nullptr;
}

static std::optional<unsigned> field_index(const StructInfo& info, const std::string& field) {
    for (size_t i = 0; i < info.field_names.size(); ++i) {
        if (info.field_names[i] == field) {
            return static_cast<unsigned>(i);
        }
    }
    return std::nullopt;
}

static std::string llvm_type_name(const llvm::Type* type) {
    if (type->isIntegerTy(1)) {
        return "bool";
    }
    if (type->isIntegerTy()) {
        return "i" + std::to_string(type->getIntegerBitWidth());
    }
    if (type->isFloatTy()) {
        return "float";
    }
    if (type->isDoubleTy()) {
        return "double";
    }
    if (type->isPointerTy()) {
        return "pointer";
    }
    if (type->isVoidTy()) {
        return "void";
    }
    if (const auto* array_type = llvm::dyn_cast<llvm::ArrayType>(type)) {
        return llvm_type_name(array_type->getElementType()) + "[" +
               std::to_string(array_type->getNumElements()) + "]";
    }
    if (const auto* struct_type = llvm::dyn_cast<llvm::StructType>(type);
        struct_type != nullptr && struct_type->hasName()) {
        return struct_type->getName().str();
    }
    std::string raw;
    llvm::raw_string_ostream os(raw);
    type->print(os);
    return "unhandled<" + raw + ">";
}

// ICE — internal compiler error. Formats the error, prints to stderr, and aborts.
[[noreturn]] static void ice(const CompileError& error) {
    llvm::errs() << "ICE: " << format_error(error) << "\n";
    std::abort();
}

// Forward declaration — mutually recursive with emit_operation and emit_let_binding
static llvm::Value* emit_expression(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                    NamedValues& names, const DebugCtx& dbg,
                                    const NameMap& name_map, const StructRegistry& structs,
                                    const ast::Expression& expr, std::optional<CompileError>* err);

// CreateGlobalString adds the hidden NUL of ADR-0007.1p §3; the length leaves it out
static llvm::Value* emit_bytes(llvm::IRBuilder<>& builder, const std::vector<uint8_t>& bytes) {
    auto text = llvm::StringRef(reinterpret_cast<const char*>(bytes.data()), bytes.size());
    auto* data = builder.CreateGlobalString(text, "bytes");
    return llvm::ConstantStruct::getAnon({data, builder.getInt64(bytes.size())});
}

static llvm::Value* emit_literal(llvm::IRBuilder<>& builder, const StructRegistry& structs,
                                 const ast::LiteralValue& lit, const ast::TypeRef& resolved_type) {
    auto* type = resolve_type(builder.getContext(), structs, resolved_type);
    return std::visit(
        [&](const auto& value) -> llvm::Value* {
            using T = std::decay_t<decltype(value)>;
            if constexpr (std::is_same_v<T, std::string>) {
                return nullptr;
            } else if constexpr (std::is_same_v<T, std::vector<uint8_t>>) {
                return emit_bytes(builder, value);
            } else if constexpr (std::is_same_v<T, bool>) {
                return builder.getInt1(value);
            } else if constexpr (std::is_same_v<T, char32_t>) {
                return builder.getInt32(static_cast<uint32_t>(value));
            } else if constexpr (std::is_same_v<T, double>) {
                auto* fp_type = type->isFloatingPointTy() ? type : builder.getDoubleTy();
                return llvm::ConstantFP::get(fp_type, value);
            } else if constexpr (std::is_same_v<T, uint64_t>) {
                auto* int_type = type->isIntegerTy() ? type : builder.getInt64Ty();
                return llvm::ConstantInt::get(int_type, value, false);
            } else {
                auto* int_type = type->isIntegerTy() ? type : builder.getInt64Ty();
                if constexpr (std::is_same_v<T, int32_t>) {
                    if (type->isFloatingPointTy()) {
                        return llvm::ConstantFP::get(type, static_cast<double>(value));
                    }
                    int_type = type->isIntegerTy() ? type : builder.getInt32Ty();
                }
                return llvm::ConstantInt::getSigned(int_type, static_cast<int64_t>(value));
            }
        },
        lit);
}

// Expressions from the frontend may lack a location; fall back to the enclosing debug location.
static ast::SourceLocation panic_location(const llvm::IRBuilder<>& builder,
                                          const ast::SourceLocation& loc) {
    if (loc.start_line != 0) {
        return loc;
    }
    const auto& debug_loc = builder.getCurrentDebugLocation();
    if (!debug_loc) {
        return loc;
    }
    return ast::SourceLocation{
        .start_line = debug_loc.getLine(),
        .start_col = debug_loc.getCol(),
    };
}

static void emit_division_by_zero_check(llvm::IRBuilder<>& builder, llvm::Value* divisor,
                                        const ast::SourceLocation& loc) {
    auto& ctx = builder.getContext();
    auto* fn = builder.GetInsertBlock()->getParent();
    auto* is_zero =
        builder.CreateICmpEQ(divisor, llvm::ConstantInt::get(divisor->getType(), 0), "divzero");
    auto* panic_bb = llvm::BasicBlock::Create(ctx, "div.zero", fn);
    auto* ok_bb = llvm::BasicBlock::Create(ctx, "div.ok", fn);
    builder.CreateCondBr(is_zero, panic_bb, ok_bb);

    builder.SetInsertPoint(panic_bb);
    emit_panic(builder, "division by zero", panic_location(builder, loc));

    builder.SetInsertPoint(ok_bb);
}

static llvm::Value* emit_division(llvm::IRBuilder<>& builder, llvm::Value* lhs, llvm::Value* rhs,
                                  bool is_fp, bool is_unsigned_type, bool is_remainder,
                                  const ast::SourceLocation& loc) {
    if (is_fp) {
        return is_remainder ? builder.CreateFRem(lhs, rhs, "fremtmp")
                            : builder.CreateFDiv(lhs, rhs, "fdivtmp");
    }

    emit_division_by_zero_check(builder, rhs, loc);

    if (is_unsigned_type) {
        return is_remainder ? builder.CreateURem(lhs, rhs, "remtmp")
                            : builder.CreateUDiv(lhs, rhs, "divtmp");
    }

    // MIN / -1 overflows (UB in LLVM, SIGFPE on x86); wrap instead: MIN / -1 = MIN, MIN % -1 = 0
    auto* type = rhs->getType();
    auto* is_minus_one =
        builder.CreateICmpEQ(rhs, llvm::ConstantInt::getSigned(type, -1), "divminusone");
    auto* safe_rhs =
        builder.CreateSelect(is_minus_one, llvm::ConstantInt::get(type, 1), rhs, "safedivisor");
    if (is_remainder) {
        auto* rem = builder.CreateSRem(lhs, safe_rhs, "remtmp");
        return builder.CreateSelect(is_minus_one, llvm::ConstantInt::get(type, 0), rem, "remres");
    }
    auto* quotient = builder.CreateSDiv(lhs, safe_rhs, "divtmp");
    return builder.CreateSelect(is_minus_one, builder.CreateNeg(lhs, "negtmp"), quotient, "divres");
}

static llvm::Value* emit_comparison(llvm::IRBuilder<>& builder, ast::Operator op, llvm::Value* lhs,
                                    llvm::Value* rhs, bool is_fp, bool is_unsigned_type) {
    using P = llvm::CmpInst::Predicate;
    auto pick = [&](P fp, P unsigned_pred, P signed_pred) {
        if (is_fp) {
            return fp;
        }
        return is_unsigned_type ? unsigned_pred : signed_pred;
    };

    auto predicate = P::ICMP_EQ;
    switch (op) {
    case ast::Operator::Eq:
        predicate = pick(P::FCMP_OEQ, P::ICMP_EQ, P::ICMP_EQ);
        break;
    case ast::Operator::Ne:
        predicate = pick(P::FCMP_UNE, P::ICMP_NE, P::ICMP_NE);
        break;
    case ast::Operator::Lt:
        predicate = pick(P::FCMP_OLT, P::ICMP_ULT, P::ICMP_SLT);
        break;
    case ast::Operator::Gt:
        predicate = pick(P::FCMP_OGT, P::ICMP_UGT, P::ICMP_SGT);
        break;
    case ast::Operator::Le:
        predicate = pick(P::FCMP_OLE, P::ICMP_ULE, P::ICMP_SLE);
        break;
    case ast::Operator::Ge:
        predicate = pick(P::FCMP_OGE, P::ICMP_UGE, P::ICMP_SGE);
        break;
    default:
        break;
    }

    return is_fp ? builder.CreateFCmp(predicate, lhs, rhs, "fcmptmp")
                 : builder.CreateICmp(predicate, lhs, rhs, "cmptmp");
}

static llvm::Value* emit_shift(llvm::IRBuilder<>& builder, ast::Operator op, llvm::Value* lhs,
                               llvm::Value* rhs, bool is_unsigned_type) {
    auto bits = lhs->getType()->getIntegerBitWidth();
    auto* amount =
        builder.CreateAnd(rhs, llvm::ConstantInt::get(rhs->getType(), bits - 1), "shiftamt");
    if (op == ast::Operator::Shl) {
        return builder.CreateShl(lhs, amount, "shltmp");
    }
    return is_unsigned_type ? builder.CreateLShr(lhs, amount, "lshrtmp")
                            : builder.CreateAShr(lhs, amount, "ashrtmp");
}

static llvm::Value* emit_short_circuit(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                       NamedValues& names, const DebugCtx& dbg,
                                       const NameMap& name_map, const StructRegistry& structs,
                                       const ast::Operation& op, std::optional<CompileError>* err) {
    auto is_and = op.op == ast::Operator::And;
    auto* lhs = emit_expression(builder, mod, names, dbg, name_map, structs, op.left, err);
    if (lhs == nullptr) {
        return nullptr;
    }
    if (!lhs->getType()->isIntegerTy(1)) {
        *err = TypeMismatch{
            .context = is_and ? "&& operand" : "|| operand",
            .expected = "bool",
            .actual = llvm_type_name(lhs->getType()),
            .line = op.left.location.start_line,
            .col = op.left.location.start_col,
        };
        return nullptr;
    }

    auto& ctx = builder.getContext();
    auto* fn = builder.GetInsertBlock()->getParent();
    auto* lhs_end = builder.GetInsertBlock();
    auto* rhs_bb = llvm::BasicBlock::Create(ctx, is_and ? "and.rhs" : "or.rhs", fn);
    auto* merge_bb = llvm::BasicBlock::Create(ctx, is_and ? "and.end" : "or.end", fn);
    if (is_and) {
        builder.CreateCondBr(lhs, rhs_bb, merge_bb);
    } else {
        builder.CreateCondBr(lhs, merge_bb, rhs_bb);
    }

    builder.SetInsertPoint(rhs_bb);
    auto* rhs = emit_expression(builder, mod, names, dbg, name_map, structs, op.right, err);
    if (rhs == nullptr) {
        return nullptr;
    }
    if (rhs->getType() != lhs->getType()) {
        *err = TypeMismatch{
            .context = is_and ? "&& operand" : "|| operand",
            .expected = "bool",
            .actual = llvm_type_name(rhs->getType()),
            .line = op.right.location.start_line,
            .col = op.right.location.start_col,
        };
        return nullptr;
    }
    auto* rhs_end = builder.GetInsertBlock();
    builder.CreateBr(merge_bb);

    builder.SetInsertPoint(merge_bb);
    auto* phi = builder.CreatePHI(builder.getInt1Ty(), 2, is_and ? "andtmp" : "ortmp");
    phi->addIncoming(builder.getInt1(!is_and), lhs_end);
    phi->addIncoming(rhs, rhs_end);
    return phi;
}

static llvm::Value* emit_operation(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                   NamedValues& names, const DebugCtx& dbg, const NameMap& name_map,
                                   const StructRegistry& structs, const ast::Operation& op,
                                   const ast::SourceLocation& loc,
                                   std::optional<CompileError>* err) {
    if (op.op == ast::Operator::And || op.op == ast::Operator::Or) {
        return emit_short_circuit(builder, mod, names, dbg, name_map, structs, op, err);
    }

    auto* lhs = emit_expression(builder, mod, names, dbg, name_map, structs, op.left, err);
    auto* rhs = emit_expression(builder, mod, names, dbg, name_map, structs, op.right, err);
    // operands moved the debug location onto themselves
    set_debug_loc(builder, dbg, loc);

    if (lhs == nullptr || rhs == nullptr) {
        return nullptr;
    }

    if (lhs->getType() != rhs->getType()) {
        auto loc = op.left.location;
        *err = TypeMismatch{
            .context = "binary operation",
            .expected = llvm_type_name(lhs->getType()),
            .actual = llvm_type_name(rhs->getType()),
            .line = loc.start_line,
            .col = loc.start_col,
        };
        return nullptr;
    }

    auto is_fp = lhs->getType()->isFloatingPointTy();
    auto unsigned_operands = is_unsigned(op.left.resolved_type);

    switch (op.op) {
    case ast::Operator::Add:
        return is_fp ? builder.CreateFAdd(lhs, rhs, "faddtmp")
                     : builder.CreateAdd(lhs, rhs, "addtmp");
    case ast::Operator::Subtract:
        return is_fp ? builder.CreateFSub(lhs, rhs, "fsubtmp")
                     : builder.CreateSub(lhs, rhs, "subtmp");
    case ast::Operator::Multiply:
        return is_fp ? builder.CreateFMul(lhs, rhs, "fmultmp")
                     : builder.CreateMul(lhs, rhs, "multmp");
    case ast::Operator::Divide:
    case ast::Operator::Remainder:
        return emit_division(builder, lhs, rhs, is_fp, unsigned_operands,
                             op.op == ast::Operator::Remainder, loc);
    case ast::Operator::Eq:
    case ast::Operator::Ne:
    case ast::Operator::Lt:
    case ast::Operator::Gt:
    case ast::Operator::Le:
    case ast::Operator::Ge:
        return emit_comparison(builder, op.op, lhs, rhs, is_fp, unsigned_operands);
    case ast::Operator::BitAnd:
        return builder.CreateAnd(lhs, rhs, "andtmp");
    case ast::Operator::BitOr:
        return builder.CreateOr(lhs, rhs, "ortmp");
    case ast::Operator::BitXor:
        return builder.CreateXor(lhs, rhs, "xortmp");
    case ast::Operator::Shl:
    case ast::Operator::Shr:
        return emit_shift(builder, op.op, lhs, rhs, unsigned_operands);
    case ast::Operator::And:
    case ast::Operator::Or:
        break;
    }

    return nullptr;
}

static llvm::Value* emit_unary(llvm::IRBuilder<>& builder, llvm::Module& mod, NamedValues& names,
                               const DebugCtx& dbg, const NameMap& name_map,
                               const StructRegistry& structs, const ast::UnaryOperation& unary,
                               std::optional<CompileError>* err) {
    auto* operand =
        emit_expression(builder, mod, names, dbg, name_map, structs, unary.operand, err);
    if (operand == nullptr) {
        return nullptr;
    }

    switch (unary.op) {
    case ast::UnaryOperator::Negate:
        return operand->getType()->isFloatingPointTy() ? builder.CreateFNeg(operand, "fnegtmp")
                                                       : builder.CreateNeg(operand, "negtmp");
    case ast::UnaryOperator::Not:
    case ast::UnaryOperator::BitwiseNot:
        return builder.CreateNot(operand, "nottmp");
    }

    return nullptr;
}

// Integer casts extend by the source's signedness; float -> int saturates (fpto[su]i.sat).
static llvm::Value* emit_conversion(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                    NamedValues& names, const DebugCtx& dbg,
                                    const NameMap& name_map, const StructRegistry& structs,
                                    const ast::Conversion& conversion,
                                    std::optional<CompileError>* err) {
    auto* value =
        emit_expression(builder, mod, names, dbg, name_map, structs, conversion.operand, err);
    if (value == nullptr || is_unit(conversion.target)) {
        return nullptr;
    }

    auto* source = value->getType();
    auto* target = resolve_type(builder.getContext(), structs, conversion.target);
    auto source_unsigned = is_unsigned(conversion.operand.resolved_type);
    auto target_unsigned = is_unsigned(conversion.target);

    if (source->isIntegerTy() && target->isIntegerTy()) {
        return builder.CreateIntCast(value, target, !source_unsigned, "convtmp");
    }
    if (source->isIntegerTy() && target->isFloatingPointTy()) {
        return source_unsigned ? builder.CreateUIToFP(value, target, "convtmp")
                               : builder.CreateSIToFP(value, target, "convtmp");
    }
    if (source->isFloatingPointTy() && target->isIntegerTy()) {
        auto id = target_unsigned ? llvm::Intrinsic::fptoui_sat : llvm::Intrinsic::fptosi_sat;
        return builder.CreateIntrinsic(id, {target, source}, {value}, nullptr, "convtmp");
    }
    if (source->isFloatingPointTy() && target->isFloatingPointTy()) {
        return builder.CreateFPCast(value, target, "convtmp");
    }

    *err = TypeMismatch{
        .context = "conversion",
        .expected = llvm_type_name(target),
        .actual = llvm_type_name(source),
        .line = conversion.operand.location.start_line,
        .col = conversion.operand.location.start_col,
    };
    return nullptr;
}

static llvm::Type* sized_element(llvm::IRBuilder<>& builder, const StructRegistry& structs,
                                 const ast::TypeRef& element_ref, const std::string& context,
                                 const ast::SourceLocation& loc, std::optional<CompileError>* err) {
    auto* element = resolve_type(builder.getContext(), structs, element_ref);
    if (element != nullptr && element->isSized()) {
        return element;
    }
    *err = UnsupportedExpression{
        .context = context,
        .detail = "element has no size",
        .line = loc.start_line,
        .col = loc.start_col,
    };
    return nullptr;
}

static bool expect_type(std::string context, llvm::Type* expected, llvm::Value* actual,
                        const ast::SourceLocation& loc, std::optional<CompileError>* err) {
    if (actual != nullptr && actual->getType() == expected) {
        return true;
    }
    *err = TypeMismatch{
        .context = std::move(context),
        .expected = llvm_type_name(expected),
        .actual = actual == nullptr ? "void" : llvm_type_name(actual->getType()),
        .line = loc.start_line,
        .col = loc.start_col,
    };
    return false;
}

static llvm::Value* emit_slice_item_or(llvm::IRBuilder<>& builder, const StructRegistry& structs,
                                       const ast::TypeRef& element_ref, llvm::Value* fallback,
                                       llvm::Value* index, llvm::Value* slice,
                                       const ast::SourceLocation& loc,
                                       std::optional<CompileError>* err) {
    auto* element = sized_element(builder, structs, element_ref, "Slice.itemOr", loc, err);
    if (element == nullptr || !expect_type("Slice.itemOr fallback", element, fallback, loc, err) ||
        !expect_type("Slice.itemOr index", builder.getInt64Ty(), index, loc, err)) {
        return nullptr;
    }
    auto& ctx = builder.getContext();
    auto* fn = builder.GetInsertBlock()->getParent();
    auto* length = builder.CreateExtractValue(slice, 1, "length");
    auto* in_range = builder.CreateICmpULT(index, length, "inrange"); // unsigned: false when < 0
    auto* from_bb = builder.GetInsertBlock();
    auto* read_bb = llvm::BasicBlock::Create(ctx, "item.read", fn);
    auto* done_bb = llvm::BasicBlock::Create(ctx, "item.done", fn);
    builder.CreateCondBr(in_range, read_bb, done_bb);

    builder.SetInsertPoint(read_bb);
    auto* data = builder.CreateExtractValue(slice, 0, "ptr");
    auto* address = builder.CreateInBoundsGEP(element, data, index, "item.addr");
    auto* value = builder.CreateLoad(element, address, "element");
    builder.CreateBr(done_bb);

    builder.SetInsertPoint(done_bb);
    auto* item = builder.CreatePHI(element, 2, "item");
    item->addIncoming(value, read_bb);
    item->addIncoming(fallback, from_bb);
    return item;
}

static llvm::Value* emit_slice(llvm::IRBuilder<>& builder, const StructRegistry& structs,
                               llvm::Value* data, llvm::Value* length) {
    auto* slice_type = resolve_type(builder.getContext(), structs, ast::BuiltinKind::Slice);
    auto* view = builder.CreateInsertValue(llvm::PoisonValue::get(slice_type), data, 0, "view");
    return builder.CreateInsertValue(view, length, 1, "slice");
}

// `last + 1` wraps when `last` is the largest i64; the select drops it then.
static llvm::Value* emit_slice_clamp(llvm::IRBuilder<>& builder, const StructRegistry& structs,
                                     const ast::TypeRef& element_ref, llvm::Value* first,
                                     llvm::Value* last, llvm::Value* slice,
                                     const ast::SourceLocation& loc,
                                     std::optional<CompileError>* err) {
    auto* element = sized_element(builder, structs, element_ref, "Slice.clamp", loc, err);
    if (element == nullptr ||
        !expect_type("Slice.clamp first", builder.getInt64Ty(), first, loc, err) ||
        !expect_type("Slice.clamp last", builder.getInt64Ty(), last, loc, err)) {
        return nullptr;
    }
    auto* zero = builder.getInt64(0);
    auto* length = builder.CreateExtractValue(slice, 1, "length");
    auto* start =
        builder.CreateSelect(builder.CreateICmpSGT(first, zero), first, zero, "clamp.start");
    auto* after_last = builder.CreateAdd(last, builder.getInt64(1));
    auto* stop =
        builder.CreateSelect(builder.CreateICmpSLT(last, length), after_last, length, "clamp.stop");
    auto* some = builder.CreateICmpSLT(start, stop, "clamp.some");
    auto* offset = builder.CreateSelect(some, start, zero, "clamp.offset");
    auto* count = builder.CreateSelect(some, builder.CreateSub(stop, start), zero, "clamp.count");
    auto* data = builder.CreateExtractValue(slice, 0, "ptr");
    return emit_slice(builder, structs,
                      builder.CreateInBoundsGEP(element, data, offset, "clamp.ptr"), count);
}

static llvm::Value* emit_slice_of_array(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                        NamedValues& names, const DebugCtx& dbg,
                                        const NameMap& name_map, const StructRegistry& structs,
                                        const ast::Expression& array,
                                        std::optional<CompileError>* err);

static llvm::Value* emit_slice_operation(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                         NamedValues& names, const DebugCtx& dbg,
                                         const NameMap& name_map, const StructRegistry& structs,
                                         const ast::SliceOperation& operation,
                                         const ast::SourceLocation& loc,
                                         std::optional<CompileError>* err) {
    auto takes_three =
        operation.op == ast::SliceOperator::ItemOr || operation.op == ast::SliceOperator::Clamp;
    auto arity = takes_three ? 3U : 1U;
    if (operation.arguments.size() != arity) {
        *err = UnsupportedExpression{
            .context = "slice operation",
            .detail = "wrong arguments",
            .line = loc.start_line,
            .col = loc.start_col,
        };
        return nullptr;
    }
    if (operation.op == ast::SliceOperator::OfArray) {
        return emit_slice_of_array(builder, mod, names, dbg, name_map, structs,
                                   operation.arguments.front(), err);
    }
    auto args = std::vector<llvm::Value*>{};
    for (const auto& argument : operation.arguments) {
        args.push_back(emit_expression(builder, mod, names, dbg, name_map, structs, argument, err));
        if (err->has_value()) {
            return nullptr;
        }
    }
    auto* slice = args.back();
    auto* slice_type = resolve_type(builder.getContext(), structs, ast::BuiltinKind::Slice);
    if (slice == nullptr || slice->getType() != slice_type) {
        *err = TypeMismatch{
            .context = "slice operation",
            .expected = llvm_type_name(slice_type),
            .actual = slice == nullptr ? "void" : llvm_type_name(slice->getType()),
            .line = loc.start_line,
            .col = loc.start_col,
        };
        return nullptr;
    }
    set_debug_loc(builder, dbg, loc);
    switch (operation.op) {
    case ast::SliceOperator::Length:
        return builder.CreateExtractValue(slice, 1, "length");
    case ast::SliceOperator::Pointer:
        return builder.CreateExtractValue(slice, 0, "ptr");
    case ast::SliceOperator::ItemOr:
        return emit_slice_item_or(builder, structs, operation.element, args[0], args[1], slice, loc,
                                  err);
    case ast::SliceOperator::Clamp:
        return emit_slice_clamp(builder, structs, operation.element, args[0], args[1], slice, loc,
                                err);
    case ast::SliceOperator::OfArray:
        break;
    }
    return nullptr;
}

// Offsets carry no `inbounds`: RawPtr promises nothing about the memory around it.
static llvm::Value* emit_pointer_operation(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                           NamedValues& names, const DebugCtx& dbg,
                                           const NameMap& name_map, const StructRegistry& structs,
                                           const ast::PointerOperation& operation,
                                           const ast::SourceLocation& loc,
                                           std::optional<CompileError>* err) {
    auto args = std::vector<llvm::Value*>{};
    for (const auto& argument : operation.arguments) {
        auto* value = emit_expression(builder, mod, names, dbg, name_map, structs, argument, err);
        if (err->has_value()) {
            return nullptr;
        }
        if (value != nullptr) {
            args.push_back(value);
        }
    }
    set_debug_loc(builder, dbg, loc);

    auto invalid = [&](const std::string& detail) {
        *err = UnsupportedExpression{
            .context = "pointer operation",
            .detail = detail,
            .line = loc.start_line,
            .col = loc.start_col,
        };
        return nullptr;
    };
    auto* ptr_type = builder.getPtrTy();
    auto expected = std::vector<llvm::Type*>{};
    auto* pointee = resolve_type(builder.getContext(), structs, operation.pointee);
    switch (operation.op) {
    case ast::PointerOperator::Null:
        break;
    case ast::PointerOperator::IsNull:
    case ast::PointerOperator::Cast:
    case ast::PointerOperator::Read:
    case ast::PointerOperator::SizeOf:
        expected = {ptr_type};
        break;
    case ast::PointerOperator::Offset:
        expected = {ptr_type, builder.getInt64Ty()};
        break;
    case ast::PointerOperator::Write:
        expected = {ptr_type, pointee};
        break;
    }
    if (!std::ranges::equal(args, expected, {}, &llvm::Value::getType)) {
        return invalid("wrong arguments");
    }

    switch (operation.op) {
    case ast::PointerOperator::Null:
        return llvm::ConstantPointerNull::get(ptr_type);
    case ast::PointerOperator::IsNull:
        return builder.CreateIsNull(args[0], "isnull");
    case ast::PointerOperator::Cast:
        return args[0];
    default:
        break;
    }

    if (pointee == nullptr || !pointee->isSized()) {
        return invalid("pointee has no size");
    }
    switch (operation.op) {
    case ast::PointerOperator::Offset:
        return builder.CreateGEP(pointee, args[0], args[1], "offset");
    case ast::PointerOperator::Read:
        return builder.CreateLoad(pointee, args[0], "read");
    case ast::PointerOperator::Write:
        builder.CreateStore(args[1], args[0]);
        return nullptr;
    default:
        return builder.getInt64(mod.getDataLayout().getTypeAllocSize(pointee).getFixedValue());
    }
}

// Allocas live in the entry block so mem2reg can promote them even after branches, and so a
// self tail call's loop doesn't allocate a new slot per iteration.
static llvm::AllocaInst* create_entry_alloca(llvm::IRBuilder<>& builder, llvm::Type* type,
                                             const llvm::Twine& name) {
    auto& entry = builder.GetInsertBlock()->getParent()->getEntryBlock();
    auto entry_builder = llvm::IRBuilder<>{&entry, entry.begin()};
    return entry_builder.CreateAlloca(type, nullptr, name);
}

static llvm::Value* emit_let_binding(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                     NamedValues& names, const DebugCtx& dbg,
                                     const NameMap& name_map, const StructRegistry& structs,
                                     const ast::LetBinding& binding,
                                     std::optional<CompileError>* err) {
    auto* val = emit_expression(builder, mod, names, dbg, name_map, structs, binding.value, err);
    if (val == nullptr) {
        if (!err->has_value() && is_unit(binding.type)) {
            names[binding.name] = nullptr;
        }
        return nullptr;
    }

    auto* alloca = create_entry_alloca(builder, val->getType(), binding.name);
    builder.CreateStore(val, alloca);
    names[binding.name] = alloca;

    return nullptr;
}

static llvm::Value* emit_struct_construct(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                          NamedValues& names, const DebugCtx& dbg,
                                          const NameMap& name_map, const StructRegistry& structs,
                                          const ast::StructConstruct& construct,
                                          const ast::SourceLocation& loc,
                                          std::optional<CompileError>* err) {
    auto it = structs.find(construct.struct_name);
    if (it == structs.end()) {
        *err = UnsupportedExpression{
            .context = "struct construction",
            .detail = "unknown struct type " + construct.struct_name,
            .line = loc.start_line,
            .col = loc.start_col,
        };
        return nullptr;
    }
    const auto& info = it->second;
    if (construct.fields.size() != info.field_names.size()) {
        *err = TypeMismatch{
            .context = construct.struct_name + " construction",
            .expected = std::to_string(info.field_names.size()) + " fields",
            .actual = std::to_string(construct.fields.size()) + " fields",
            .line = loc.start_line,
            .col = loc.start_col,
        };
        return nullptr;
    }

    auto* storage = create_entry_alloca(builder, info.type, "structtmp");
    for (const auto& field : construct.fields) {
        auto index = field_index(info, field.name);
        if (!index.has_value()) {
            *err = UnsupportedExpression{
                .context = construct.struct_name + " construction",
                .detail = "unknown field " + field.name,
                .line = loc.start_line,
                .col = loc.start_col,
            };
            return nullptr;
        }
        auto* val = emit_expression(builder, mod, names, dbg, name_map, structs, field.value, err);
        if (val == nullptr) {
            return nullptr;
        }
        auto* field_type = info.type->getElementType(*index);
        if (val->getType() != field_type) {
            *err = TypeMismatch{
                .context = construct.struct_name + "." + field.name,
                .expected = llvm_type_name(field_type),
                .actual = llvm_type_name(val->getType()),
                .line = field.value.location.start_line,
                .col = field.value.location.start_col,
            };
            return nullptr;
        }
        auto* field_ptr = builder.CreateStructGEP(info.type, storage, *index, field.name + ".ptr");
        builder.CreateStore(val, field_ptr);
    }
    return builder.CreateLoad(info.type, storage, "structval");
}

static llvm::Value*
emit_array_construct(llvm::IRBuilder<>& builder, llvm::Module& mod, NamedValues& names,
                     const DebugCtx& dbg, const NameMap& name_map, const StructRegistry& structs,
                     const ast::ArrayConstruct& construct, const ast::TypeRef& resolved_type,
                     const ast::SourceLocation& loc, std::optional<CompileError>* err) {
    auto* array_type = llvm::dyn_cast_if_present<llvm::ArrayType>(
        resolve_type(builder.getContext(), structs, resolved_type));
    if (array_type == nullptr || array_type->getNumElements() != construct.elements.size()) {
        *err = TypeMismatch{
            .context = "array",
            .expected = "an array of " + std::to_string(construct.elements.size()),
            .actual = array_type == nullptr ? "another type" : llvm_type_name(array_type),
            .line = loc.start_line,
            .col = loc.start_col,
        };
        return nullptr;
    }

    auto* storage = create_entry_alloca(builder, array_type, "arraytmp");
    for (size_t i = 0; i < construct.elements.size(); ++i) {
        const auto& element = construct.elements[i];
        auto* val = emit_expression(builder, mod, names, dbg, name_map, structs, element, err);
        if (val == nullptr) {
            return nullptr;
        }
        if (val->getType() != array_type->getElementType()) {
            *err = TypeMismatch{
                .context = "array element " + std::to_string(i),
                .expected = llvm_type_name(array_type->getElementType()),
                .actual = llvm_type_name(val->getType()),
                .line = element.location.start_line,
                .col = element.location.start_col,
            };
            return nullptr;
        }
        builder.CreateStore(val, builder.CreateConstInBoundsGEP2_64(array_type, storage, 0, i));
    }
    return builder.CreateLoad(array_type, storage, "arrayval");
}

static llvm::Value* emit_array_fill(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                    NamedValues& names, const DebugCtx& dbg,
                                    const NameMap& name_map, const StructRegistry& structs,
                                    const ast::ArrayFill& fill, const ast::TypeRef& resolved_type,
                                    const ast::SourceLocation& loc,
                                    std::optional<CompileError>* err) {
    auto* value = emit_expression(builder, mod, names, dbg, name_map, structs, fill.value, err);
    if (err->has_value()) {
        return nullptr;
    }
    auto* array_type = llvm::dyn_cast_if_present<llvm::ArrayType>(
        resolve_type(builder.getContext(), structs, resolved_type));
    if (array_type == nullptr || value == nullptr ||
        value->getType() != array_type->getElementType()) {
        *err = TypeMismatch{
            .context = "Array.fill",
            .expected =
                array_type == nullptr ? "an array" : llvm_type_name(array_type->getElementType()),
            .actual = value == nullptr ? "void" : llvm_type_name(value->getType()),
            .line = loc.start_line,
            .col = loc.start_col,
        };
        return nullptr;
    }
    set_debug_loc(builder, dbg, loc);

    auto& ctx = builder.getContext();
    auto* fn = builder.GetInsertBlock()->getParent();
    auto* storage = create_entry_alloca(builder, array_type, "filltmp");
    auto* from_bb = builder.GetInsertBlock();
    auto* loop_bb = llvm::BasicBlock::Create(ctx, "fill.loop", fn);
    auto* done_bb = llvm::BasicBlock::Create(ctx, "fill.done", fn);
    builder.CreateBr(loop_bb);

    builder.SetInsertPoint(loop_bb);
    auto* index = builder.CreatePHI(builder.getInt64Ty(), 2, "fill.index");
    auto* address =
        builder.CreateInBoundsGEP(array_type, storage, {builder.getInt64(0), index}, "fill.addr");
    builder.CreateStore(value, address);
    auto* next = builder.CreateAdd(index, builder.getInt64(1), "fill.next");
    index->addIncoming(builder.getInt64(0), from_bb);
    index->addIncoming(next, loop_bb);
    auto* size = builder.getInt64(array_type->getNumElements());
    builder.CreateCondBr(builder.CreateICmpULT(next, size, "fill.more"), loop_bb, done_bb);

    builder.SetInsertPoint(done_bb);
    return builder.CreateLoad(array_type, storage, "arrayval");
}

static std::optional<unsigned> lookup_field(const StructInfo& info, const std::string& field,
                                            const ast::SourceLocation& loc,
                                            std::optional<CompileError>* err) {
    auto index = field_index(info, field);
    if (!index.has_value()) {
        *err = UnsupportedExpression{
            .context = "field access",
            .detail = info.type->getName().str() + " has no field " + field,
            .line = loc.start_line,
            .col = loc.start_col,
        };
    }
    return index;
}

struct Address {
    llvm::Value* ptr = nullptr;
    llvm::Type* type = nullptr;
};

static std::optional<Address> address_of(llvm::IRBuilder<>& builder, NamedValues& names,
                                         const StructRegistry& structs, const ast::Expression& expr,
                                         std::optional<CompileError>* err);

static std::optional<Address> field_address(llvm::IRBuilder<>& builder, NamedValues& names,
                                            const StructRegistry& structs,
                                            const ast::FieldAccess& access,
                                            const ast::SourceLocation& loc,
                                            std::optional<CompileError>* err) {
    auto base = address_of(builder, names, structs, access.target, err);
    if (!base.has_value()) {
        return std::nullopt;
    }
    const auto* info = struct_info_for(structs, base->type);
    if (info == nullptr) {
        return std::nullopt;
    }
    auto index = lookup_field(*info, access.field_name, loc, err);
    if (!index.has_value()) {
        return std::nullopt;
    }
    auto* ptr = builder.CreateStructGEP(info->type, base->ptr, *index, access.field_name + ".ptr");
    return Address{.ptr = ptr, .type = info->type->getElementType(*index)};
}

// Where a value held in memory lives (let-bound, or a field of one), so a read doesn't load the
// whole aggregate around it. nullopt when the expression is only a value.
static std::optional<Address> address_of(llvm::IRBuilder<>& builder, NamedValues& names,
                                         const StructRegistry& structs, const ast::Expression& expr,
                                         std::optional<CompileError>* err) {
    if (!expr.kind) {
        return std::nullopt;
    }
    if (const auto* name = std::get_if<std::string>(expr.kind.get())) {
        auto it = names.find(*name);
        auto* alloca =
            it == names.end() ? nullptr : llvm::dyn_cast_if_present<llvm::AllocaInst>(it->second);
        if (alloca == nullptr) {
            return std::nullopt;
        }
        return Address{.ptr = alloca, .type = alloca->getAllocatedType()};
    }
    if (const auto* access = std::get_if<ast::FieldAccess>(expr.kind.get())) {
        return field_address(builder, names, structs, *access, expr.location, err);
    }
    return std::nullopt;
}

static llvm::Value* emit_field_access(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                      NamedValues& names, const DebugCtx& dbg,
                                      const NameMap& name_map, const StructRegistry& structs,
                                      const ast::FieldAccess& access,
                                      const ast::SourceLocation& loc,
                                      std::optional<CompileError>* err) {
    if (auto field = field_address(builder, names, structs, access, loc, err)) {
        return builder.CreateLoad(field->type, field->ptr, access.field_name);
    }
    if (err->has_value()) {
        return nullptr;
    }

    auto* target = emit_expression(builder, mod, names, dbg, name_map, structs, access.target, err);
    if (target == nullptr) {
        return nullptr;
    }
    const auto* info = struct_info_for(structs, target->getType());
    if (info == nullptr) {
        *err = TypeMismatch{
            .context = "field access ." + access.field_name,
            .expected = "struct",
            .actual = llvm_type_name(target->getType()),
            .line = loc.start_line,
            .col = loc.start_col,
        };
        return nullptr;
    }
    auto index = lookup_field(*info, access.field_name, loc, err);
    if (!index.has_value()) {
        return nullptr;
    }
    return builder.CreateExtractValue(target, *index, access.field_name);
}

// Views the array where it lives; an array that is only a value gets a slot of its own.
static llvm::Value* emit_slice_of_array(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                        NamedValues& names, const DebugCtx& dbg,
                                        const NameMap& name_map, const StructRegistry& structs,
                                        const ast::Expression& array,
                                        std::optional<CompileError>* err) {
    auto address = address_of(builder, names, structs, array, err);
    if (!address.has_value() && !err->has_value()) {
        auto* value = emit_expression(builder, mod, names, dbg, name_map, structs, array, err);
        if (value != nullptr) {
            auto* slot = create_entry_alloca(builder, value->getType(), "slicedtmp");
            builder.CreateStore(value, slot);
            address = Address{.ptr = slot, .type = value->getType()};
        }
    }
    if (err->has_value()) {
        return nullptr;
    }
    auto* array_type =
        address.has_value() ? llvm::dyn_cast<llvm::ArrayType>(address->type) : nullptr;
    if (array_type == nullptr) {
        *err = TypeMismatch{
            .context = "Slice.ofArray",
            .expected = "an array",
            .actual = address.has_value() ? llvm_type_name(address->type) : "void",
            .line = array.location.start_line,
            .col = array.location.start_col,
        };
        return nullptr;
    }
    return emit_slice(builder, structs, address->ptr,
                      builder.getInt64(array_type->getNumElements()));
}

static std::string callee_symbol(const NameMap& name_map, const std::string& name) {
    auto it = name_map.find(name);
    return it != name_map.end() ? it->second : name;
}

// Unit arguments are evaluated for their effects but not passed (unit parameters are dropped).
static std::optional<std::vector<llvm::Value*>>
emit_arguments(llvm::IRBuilder<>& builder, llvm::Module& mod, NamedValues& names,
               const DebugCtx& dbg, const NameMap& name_map, const StructRegistry& structs,
               const ast::FunctionCall& call, llvm::Function* callee,
               const ast::SourceLocation& loc, std::optional<CompileError>* err) {
    auto passed = static_cast<size_t>(std::ranges::count_if(
        call.arguments, [](const auto& arg) { return !is_unit(arg.resolved_type); }));
    if (callee->arg_size() != passed) {
        *err = TypeMismatch{
            .context = call.name,
            .expected = std::to_string(callee->arg_size()) + " arguments",
            .actual = std::to_string(passed) + " arguments",
            .line = loc.start_line,
            .col = loc.start_col,
        };
        return std::nullopt;
    }

    auto args = std::vector<llvm::Value*>{};
    args.reserve(passed);
    for (size_t i = 0; i < call.arguments.size(); ++i) {
        const auto& arg = call.arguments[i];
        auto* val = emit_expression(builder, mod, names, dbg, name_map, structs, arg, err);
        if (err->has_value()) {
            return std::nullopt;
        }
        if (is_unit(arg.resolved_type)) {
            continue;
        }
        if (val == nullptr) {
            return std::nullopt;
        }
        auto* expected_type = callee->getFunctionType()->getParamType(args.size());
        if (val->getType() != expected_type) {
            *err = TypeMismatch{
                .context = call.name + " argument " + std::to_string(i + 1),
                .expected = llvm_type_name(expected_type),
                .actual = llvm_type_name(val->getType()),
                .line = arg.location.start_line,
                .col = arg.location.start_col,
            };
            return std::nullopt;
        }
        args.push_back(val);
    }
    return args;
}

// Returns the call instruction, which is void-typed for a unit function; nullptr for an unknown
// callee or an error.
static llvm::CallInst* emit_call(llvm::IRBuilder<>& builder, llvm::Module& mod, NamedValues& names,
                                 const DebugCtx& dbg, const NameMap& name_map,
                                 const StructRegistry& structs, const ast::FunctionCall& call,
                                 const ast::SourceLocation& loc, std::optional<CompileError>* err) {
    auto* callee = mod.getFunction(callee_symbol(name_map, call.name));
    if (callee == nullptr) {
        *err = UndefinedFunction{.name = call.name, .line = loc.start_line, .col = loc.start_col};
        return nullptr;
    }
    auto args = emit_arguments(builder, mod, names, dbg, name_map, structs, call, callee, loc, err);
    set_debug_loc(builder, dbg, loc);
    if (!args.has_value()) {
        return nullptr;
    }
    return builder.CreateCall(callee, *args, callee->getReturnType()->isVoidTy() ? "" : "calltmp");
}

// A top-level constant is a zero-parameter function; a reference to it calls it.
static llvm::Value* emit_constant_ref(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                      const NameMap& name_map, const std::string& name,
                                      const ast::SourceLocation& loc,
                                      std::optional<CompileError>* err) {
    auto* constant = mod.getFunction(callee_symbol(name_map, name));
    if (constant == nullptr) {
        *err = UndefinedFunction{.name = name, .line = loc.start_line, .col = loc.start_col};
        return nullptr;
    }
    if (constant->arg_size() != 0 || constant->getReturnType()->isVoidTy()) {
        return nullptr;
    }
    return builder.CreateCall(constant, {}, name);
}

static llvm::Value* emit_condition(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                   NamedValues& names, const DebugCtx& dbg, const NameMap& name_map,
                                   const StructRegistry& structs, const ast::Expression& condition,
                                   std::optional<CompileError>* err) {
    auto* value = emit_expression(builder, mod, names, dbg, name_map, structs, condition, err);
    if (value == nullptr || err->has_value()) {
        return nullptr;
    }
    if (!value->getType()->isIntegerTy(1)) {
        *err = TypeMismatch{
            .context = "if condition",
            .expected = "bool",
            .actual = llvm_type_name(value->getType()),
            .line = condition.location.start_line,
            .col = condition.location.start_col,
        };
        return nullptr;
    }
    return value;
}

// Let bindings inside a branch go out of scope when it ends
static llvm::Value* emit_scoped_body(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                     NamedValues& names, const DebugCtx& dbg,
                                     const NameMap& name_map, const StructRegistry& structs,
                                     const std::vector<ast::Expression>& body,
                                     std::optional<CompileError>* err) {
    auto saved = names;
    llvm::Value* last = nullptr;
    for (const auto& expr : body) {
        last = emit_expression(builder, mod, names, dbg, name_map, structs, expr, err);
    }
    names = std::move(saved);
    return last;
}

static llvm::Value* emit_if(llvm::IRBuilder<>& builder, llvm::Module& mod, NamedValues& names,
                            const DebugCtx& dbg, const NameMap& name_map,
                            const StructRegistry& structs, const ast::IfExpression& if_expr,
                            const ast::Expression& expr, std::optional<CompileError>* err) {
    auto* condition =
        emit_condition(builder, mod, names, dbg, name_map, structs, if_expr.condition, err);
    if (condition == nullptr) {
        return nullptr;
    }

    auto& ctx = builder.getContext();
    auto* fn = builder.GetInsertBlock()->getParent();
    auto* then_bb = llvm::BasicBlock::Create(ctx, "if.then", fn);
    auto* else_bb = llvm::BasicBlock::Create(ctx, "if.else", fn);
    auto* merge_bb = llvm::BasicBlock::Create(ctx, "if.end", fn);
    builder.CreateCondBr(condition, then_bb, else_bb);

    auto emit_branch = [&](llvm::BasicBlock* block, const std::vector<ast::Expression>& body) {
        builder.SetInsertPoint(block);
        auto* value = emit_scoped_body(builder, mod, names, dbg, name_map, structs, body, err);
        auto* end = builder.GetInsertBlock();
        builder.CreateBr(merge_bb);
        return std::pair{value, end};
    };
    auto [then_value, then_end] = emit_branch(then_bb, if_expr.then_body);
    auto [else_value, else_end] = emit_branch(else_bb, if_expr.else_body);
    builder.SetInsertPoint(merge_bb);

    if (err->has_value() || is_unit(expr.resolved_type)) {
        return nullptr;
    }
    if (then_value == nullptr || else_value == nullptr ||
        then_value->getType() != else_value->getType()) {
        *err = TypeMismatch{
            .context = "if branches",
            .expected = then_value != nullptr ? llvm_type_name(then_value->getType()) : "a value",
            .actual = else_value != nullptr ? llvm_type_name(else_value->getType()) : "no value",
            .line = expr.location.start_line,
            .col = expr.location.start_col,
        };
        return nullptr;
    }
    auto* phi = builder.CreatePHI(then_value->getType(), 2, "iftmp");
    phi->addIncoming(then_value, then_end);
    phi->addIncoming(else_value, else_end);
    return phi;
}

static llvm::Value* emit_expression(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                    NamedValues& names, const DebugCtx& dbg,
                                    const NameMap& name_map, const StructRegistry& structs,
                                    const ast::Expression& expr, std::optional<CompileError>* err) {
    if (!expr.kind || err->has_value()) {
        return nullptr;
    }

    // Set debug location for any instructions emitted from this expression
    set_debug_loc(builder, dbg, expr.location);

    const auto& kind = *expr.kind;

    // Literal
    if (std::holds_alternative<ast::LiteralValue>(kind)) {
        return emit_literal(builder, structs, std::get<ast::LiteralValue>(kind),
                            expr.resolved_type);
    }

    if (std::holds_alternative<ast::UnaryOperation>(kind)) {
        return emit_unary(builder, mod, names, dbg, name_map, structs,
                          std::get<ast::UnaryOperation>(kind), err);
    }

    if (std::holds_alternative<ast::Conversion>(kind)) {
        return emit_conversion(builder, mod, names, dbg, name_map, structs,
                               std::get<ast::Conversion>(kind), err);
    }

    if (const auto* operation = std::get_if<ast::PointerOperation>(&kind)) {
        return emit_pointer_operation(builder, mod, names, dbg, name_map, structs, *operation,
                                      expr.location, err);
    }

    if (const auto* operation = std::get_if<ast::SliceOperation>(&kind)) {
        return emit_slice_operation(builder, mod, names, dbg, name_map, structs, *operation,
                                    expr.location, err);
    }

    // Identifier — look up in named values
    if (std::holds_alternative<std::string>(kind)) {
        const auto& name = std::get<std::string>(kind);
        auto it = names.find(name);
        if (it == names.end()) {
            return emit_constant_ref(builder, mod, name_map, name, expr.location, err);
        }
        auto* val = it->second;
        if (auto* alloca = llvm::dyn_cast_if_present<llvm::AllocaInst>(val)) {
            return builder.CreateLoad(alloca->getAllocatedType(), alloca, name);
        }
        return val;
    }

    // Binary operation
    if (std::holds_alternative<ast::Operation>(kind)) {
        return emit_operation(builder, mod, names, dbg, name_map, structs,
                              std::get<ast::Operation>(kind), expr.location, err);
    }

    // Let binding
    if (std::holds_alternative<ast::LetBinding>(kind)) {
        return emit_let_binding(builder, mod, names, dbg, name_map, structs,
                                std::get<ast::LetBinding>(kind), err);
    }

    if (const auto* construct = std::get_if<ast::StructConstruct>(&kind)) {
        return emit_struct_construct(builder, mod, names, dbg, name_map, structs, *construct,
                                     expr.location, err);
    }

    if (const auto* construct = std::get_if<ast::ArrayConstruct>(&kind)) {
        return emit_array_construct(builder, mod, names, dbg, name_map, structs, *construct,
                                    expr.resolved_type, expr.location, err);
    }

    if (const auto* fill = std::get_if<ast::ArrayFill>(&kind)) {
        return emit_array_fill(builder, mod, names, dbg, name_map, structs, *fill,
                               expr.resolved_type, expr.location, err);
    }

    if (const auto* access = std::get_if<ast::FieldAccess>(&kind)) {
        return emit_field_access(builder, mod, names, dbg, name_map, structs, *access,
                                 expr.location, err);
    }

    if (const auto* if_expr = std::get_if<ast::IfExpression>(&kind)) {
        return emit_if(builder, mod, names, dbg, name_map, structs, *if_expr, expr, err);
    }

    if (const auto* call = std::get_if<ast::FunctionCall>(&kind)) {
        auto* inst =
            emit_call(builder, mod, names, dbg, name_map, structs, *call, expr.location, err);
        return inst != nullptr && !inst->getType()->isVoidTy() ? inst : nullptr;
    }

    return nullptr;
}

static bool holds_array(llvm::Type* type) {
    const auto* struct_type = llvm::dyn_cast<llvm::StructType>(type);
    return type->isArrayTy() ||
           (struct_type != nullptr && std::ranges::any_of(struct_type->elements(), holds_array));
}

// An array parameter gets storage, so every slice of it views the same memory.
static llvm::Value* store_parameter(llvm::IRBuilder<>& builder, llvm::Value* value,
                                    const std::string& name) {
    if (!holds_array(value->getType())) {
        return value;
    }
    auto* slot = create_entry_alloca(builder, value->getType(), name + ".addr");
    builder.CreateStore(value, slot);
    return slot;
}

// `tail` promises that the callee leaves this frame alone, which a slice of one of its arrays, or
// a pointer out of that slice, can break (ADR-0007.6p).
static void unmark_tail_calls_sharing_frame(llvm::Function& fn) {
    auto shares_frame = std::ranges::any_of(llvm::instructions(fn), [](llvm::Instruction& inst) {
        const auto* insert = llvm::dyn_cast<llvm::InsertValueInst>(&inst);
        return insert != nullptr && llvm::isa<llvm::AllocaInst>(
                                        insert->getInsertedValueOperand()->stripInBoundsOffsets());
    });
    if (!shares_frame) {
        return;
    }
    for (auto& inst : llvm::instructions(fn)) {
        if (auto* call = llvm::dyn_cast<llvm::CallInst>(&inst)) {
            call->setTailCall(false);
        }
    }
}

// -- Public API --

static llvm::Type* type_from_string(llvm::LLVMContext& ctx, const std::string& s) {
    static const auto kinds = std::unordered_map<std::string, ast::BuiltinKind>{
        {"i8", ast::BuiltinKind::I8},         {"i16", ast::BuiltinKind::I16},
        {"i32", ast::BuiltinKind::I32},       {"i64", ast::BuiltinKind::I64},
        {"u8", ast::BuiltinKind::U8},         {"u16", ast::BuiltinKind::U16},
        {"u32", ast::BuiltinKind::U32},       {"u64", ast::BuiltinKind::U64},
        {"float", ast::BuiltinKind::Float},   {"double", ast::BuiltinKind::Double},
        {"bool", ast::BuiltinKind::Bool},     {"char", ast::BuiltinKind::Char},
        {"string", ast::BuiltinKind::String}, {"unit", ast::BuiltinKind::Void},
    };
    if (auto open = s.rfind('['); s.ends_with(']') && open != std::string::npos) {
        return llvm::ArrayType::get(type_from_string(ctx, s.substr(0, open)),
                                    std::stoull(s.substr(open + 1)));
    }
    if (s.starts_with("RawPtr<")) {
        return resolve_type(ctx, StructRegistry{}, ast::BuiltinKind::RawPtr);
    }
    if (s.starts_with("Slice<")) {
        return resolve_type(ctx, StructRegistry{}, ast::BuiltinKind::Slice);
    }
    auto it = kinds.find(s);
    return resolve_type(ctx, StructRegistry{},
                        it != kinds.end() ? it->second : ast::BuiltinKind::I32);
}

static void declare_externals(llvm::LLVMContext& ctx, llvm::Module& mod,
                              const std::vector<std::string>& manifests, NameMap& name_map) {
    for (const auto& manifest_path : manifests) {
        auto file = std::ifstream(manifest_path);
        if (!file.is_open()) {
            continue;
        }
        auto line = std::string{};
        while (std::getline(file, line)) {
            // format: "qualified.path param_count ret_type [param_types...]"
            auto iss = std::istringstream{line};
            auto qualified_name = std::string{};
            auto param_count = 0;
            if (!(iss >> qualified_name >> param_count)) {
                continue;
            }

            // mangle dotted path to __ separators (e.g. Dep.Helpers.greet -> Dep__Helpers__greet)
            auto mangled = std::string{};
            for (size_t i = 0; i < qualified_name.size(); ++i) {
                if (qualified_name[i] == '.') {
                    mangled += "__";
                } else {
                    mangled += qualified_name[i];
                }
            }

            name_map[qualified_name] = mangled;
            if (mod.getFunction(mangled) != nullptr) {
                continue;
            }

            // parse return type (default i32 for backwards compat)
            auto ret_type_str = std::string{};
            auto* ret_type = (iss >> ret_type_str) ? type_from_string(ctx, ret_type_str)
                                                   : llvm::Type::getInt32Ty(ctx);

            // parse param types
            auto param_types = std::vector<llvm::Type*>{};
            param_types.reserve(static_cast<size_t>(param_count));
            for (auto i = 0; i < param_count; ++i) {
                auto pt = std::string{};
                auto* param_type =
                    (iss >> pt) ? type_from_string(ctx, pt) : llvm::Type::getInt32Ty(ctx);
                if (!param_type->isVoidTy()) {
                    param_types.push_back(param_type);
                }
            }

            auto* fn_type = llvm::FunctionType::get(ret_type, param_types, false);
            llvm::Function::Create(fn_type, llvm::Function::ExternalLinkage, mangled, mod);
        }
    }
}

static CompileError unknown_type_error(const std::string& context, const ast::TypeRef& type_ref,
                                       const ast::SourceLocation& loc) {
    auto name = std::holds_alternative<std::string>(type_ref) ? std::get<std::string>(type_ref)
                                                              : std::string{"<builtin>"};
    return UnsupportedExpression{
        .context = context,
        .detail = "unknown type " + name,
        .line = loc.start_line,
        .col = loc.start_col,
    };
}

// The function whose body is being emitted. When it calls itself in tail position the body runs
// in `loop_header`, whose phis hold the current arguments, and the call becomes a branch there.
struct FunctionContext {
    const ast::FunctionDef& def;
    std::string symbol;
    llvm::BasicBlock* loop_header = nullptr;
    std::vector<llvm::PHINode*> loop_params;
};

static bool has_self_tail_call(const std::vector<ast::Expression>& body, const NameMap& name_map,
                               const std::string& symbol) {
    if (body.empty() || !body.back().kind) {
        return false;
    }
    const auto& kind = *body.back().kind;
    if (const auto* if_expr = std::get_if<ast::IfExpression>(&kind)) {
        return has_self_tail_call(if_expr->then_body, name_map, symbol) ||
               has_self_tail_call(if_expr->else_body, name_map, symbol);
    }
    if (const auto* call = std::get_if<ast::FunctionCall>(&kind)) {
        return callee_symbol(name_map, call->name) == symbol;
    }
    return false;
}

static void emit_return(llvm::IRBuilder<>& builder, const FunctionContext& fn, llvm::Value* value,
                        std::optional<CompileError>* err) {
    if (err->has_value()) {
        return;
    }
    auto* ret_type = builder.GetInsertBlock()->getParent()->getReturnType();
    if (ret_type->isVoidTy()) {
        builder.CreateRetVoid();
        return;
    }
    if (value == nullptr) {
        builder.CreateRet(llvm::Constant::getNullValue(ret_type));
        return;
    }
    if (value->getType() != ret_type) {
        *err = TypeMismatch{
            .context = fn.def.name + " return",
            .expected = llvm_type_name(ret_type),
            .actual = llvm_type_name(value->getType()),
            .line = fn.def.location.start_line,
            .col = fn.def.location.start_col,
        };
        return;
    }
    builder.CreateRet(value);
}

static void emit_tail(llvm::IRBuilder<>& builder, llvm::Module& mod, NamedValues& names,
                      const DebugCtx& dbg, const NameMap& name_map, const StructRegistry& structs,
                      FunctionContext& fn, const ast::Expression& expr,
                      std::optional<CompileError>* err);

// Emits a body whose last expression is in tail position; every path ends in a terminator.
static void emit_tail_body(llvm::IRBuilder<>& builder, llvm::Module& mod, NamedValues& names,
                           const DebugCtx& dbg, const NameMap& name_map,
                           const StructRegistry& structs, FunctionContext& fn,
                           const std::vector<ast::Expression>& body,
                           std::optional<CompileError>* err) {
    if (body.empty()) {
        emit_return(builder, fn, nullptr, err);
        return;
    }
    for (size_t i = 0; i + 1 < body.size(); ++i) {
        emit_expression(builder, mod, names, dbg, name_map, structs, body[i], err);
    }
    emit_tail(builder, mod, names, dbg, name_map, structs, fn, body.back(), err);
}

static void emit_tail(llvm::IRBuilder<>& builder, llvm::Module& mod, NamedValues& names,
                      const DebugCtx& dbg, const NameMap& name_map, const StructRegistry& structs,
                      FunctionContext& fn, const ast::Expression& expr,
                      std::optional<CompileError>* err) {
    if (err->has_value()) {
        return;
    }
    set_debug_loc(builder, dbg, expr.location);
    const auto* kind = expr.kind.get();

    if (const auto* if_expr = kind != nullptr ? std::get_if<ast::IfExpression>(kind) : nullptr) {
        auto* condition =
            emit_condition(builder, mod, names, dbg, name_map, structs, if_expr->condition, err);
        if (condition == nullptr) {
            return;
        }
        auto& ctx = builder.getContext();
        auto* function = builder.GetInsertBlock()->getParent();
        auto* then_bb = llvm::BasicBlock::Create(ctx, "if.then", function);
        auto* else_bb = llvm::BasicBlock::Create(ctx, "if.else", function);
        builder.CreateCondBr(condition, then_bb, else_bb);
        for (auto [block, body] :
             {std::pair{then_bb, &if_expr->then_body}, std::pair{else_bb, &if_expr->else_body}}) {
            builder.SetInsertPoint(block);
            auto saved = names;
            emit_tail_body(builder, mod, names, dbg, name_map, structs, fn, *body, err);
            names = std::move(saved);
        }
        return;
    }

    if (const auto* call = kind != nullptr ? std::get_if<ast::FunctionCall>(kind) : nullptr) {
        if (fn.loop_header != nullptr && callee_symbol(name_map, call->name) == fn.symbol) {
            auto* self = builder.GetInsertBlock()->getParent();
            auto args = emit_arguments(builder, mod, names, dbg, name_map, structs, *call, self,
                                       expr.location, err);
            if (!args.has_value()) {
                return;
            }
            for (size_t i = 0; i < args->size(); ++i) {
                fn.loop_params[i]->addIncoming((*args)[i], builder.GetInsertBlock());
            }
            builder.CreateBr(fn.loop_header);
            return;
        }
        auto* inst =
            emit_call(builder, mod, names, dbg, name_map, structs, *call, expr.location, err);
        if (inst != nullptr) {
            inst->setTailCall();
        }
        emit_return(builder, fn, inst != nullptr && !inst->getType()->isVoidTy() ? inst : nullptr,
                    err);
        return;
    }

    emit_return(builder, fn,
                emit_expression(builder, mod, names, dbg, name_map, structs, expr, err), err);
}

static llvm::DIType* debug_type(llvm::DIBuilder& dib, const ast::TypeRef& type_ref) {
    if (const auto* array = std::get_if<std::shared_ptr<const ast::ArrayType>>(&type_ref)) {
        auto size = (*array)->size;
        auto* element = debug_type(dib, (*array)->element);
        auto* range = dib.getOrCreateSubrange(0, static_cast<int64_t>(size));
        return dib.createArrayType(element->getSizeInBits() * size, 0, element,
                                   dib.getOrCreateArray({range}));
    }
    switch (builtin_of(type_ref).value_or(ast::BuiltinKind::I32)) {
    case ast::BuiltinKind::I64:
        return dib.createBasicType("i64", 64, llvm::dwarf::DW_ATE_signed);
    case ast::BuiltinKind::I8:
        return dib.createBasicType("i8", 8, llvm::dwarf::DW_ATE_signed);
    case ast::BuiltinKind::I16:
        return dib.createBasicType("i16", 16, llvm::dwarf::DW_ATE_signed);
    case ast::BuiltinKind::U8:
        return dib.createBasicType("u8", 8, llvm::dwarf::DW_ATE_unsigned);
    case ast::BuiltinKind::U16:
        return dib.createBasicType("u16", 16, llvm::dwarf::DW_ATE_unsigned);
    case ast::BuiltinKind::U32:
        return dib.createBasicType("u32", 32, llvm::dwarf::DW_ATE_unsigned);
    case ast::BuiltinKind::U64:
        return dib.createBasicType("u64", 64, llvm::dwarf::DW_ATE_unsigned);
    case ast::BuiltinKind::Bool:
        return dib.createBasicType("bool", 8, llvm::dwarf::DW_ATE_boolean);
    case ast::BuiltinKind::Char:
        return dib.createBasicType("char", 32, llvm::dwarf::DW_ATE_UTF);
    case ast::BuiltinKind::Float:
        return dib.createBasicType("float", 32, llvm::dwarf::DW_ATE_float);
    case ast::BuiltinKind::Double:
        return dib.createBasicType("double", 64, llvm::dwarf::DW_ATE_float);
    case ast::BuiltinKind::RawPtr:
        return dib.createPointerType(nullptr, 64);
    case ast::BuiltinKind::Slice: {
        auto* pointer = dib.createPointerType(nullptr, 64);
        auto* length = dib.createBasicType("i64", 64, llvm::dwarf::DW_ATE_signed);
        auto fields = std::vector<llvm::Metadata*>{
            dib.createMemberType(nullptr, "ptr", nullptr, 0, 64, 64, 0, llvm::DINode::FlagZero,
                                 pointer),
            dib.createMemberType(nullptr, "length", nullptr, 0, 64, 64, 64, llvm::DINode::FlagZero,
                                 length),
        };
        return dib.createStructType(nullptr, "Slice", nullptr, 0, 128, 64, llvm::DINode::FlagZero,
                                    nullptr, dib.getOrCreateArray(fields));
    }
    case ast::BuiltinKind::Void:
        return nullptr;
    default:
        return dib.createBasicType("i32", 32, llvm::dwarf::DW_ATE_signed);
    }
}

// Two passes so a struct may hold another struct declared anywhere in the module
static std::optional<CompileError>
declare_structs(llvm::LLVMContext& ctx, const ast::FurstModule& module, StructRegistry& structs) {
    auto declared = std::vector<std::pair<const ast::StructDef*, StructInfo*>>{};
    for (const auto& def : module.definitions) {
        const auto* sd = std::get_if<ast::StructDef>(&def);
        if (sd == nullptr) {
            continue;
        }
        auto qualified = std::string{};
        for (const auto& part : sd->module_path) {
            qualified += part + ".";
        }
        qualified += sd->name;
        if (structs.contains(qualified)) {
            return UnsupportedExpression{
                .context = "struct " + qualified,
                .detail = "duplicate struct definition",
                .line = sd->location.start_line,
                .col = sd->location.start_col,
            };
        }
        auto field_names = std::vector<std::string>{};
        field_names.reserve(sd->fields.size());
        for (const auto& field : sd->fields) {
            field_names.push_back(field.name);
        }
        auto& info = structs[qualified];
        info = StructInfo{
            .type = llvm::StructType::create(ctx, qualified),
            .field_names = std::move(field_names),
        };
        declared.emplace_back(sd, &info);
    }

    for (auto& [sd, info] : declared) {
        auto element_types = std::vector<llvm::Type*>{};
        element_types.reserve(sd->fields.size());
        for (const auto& field : sd->fields) {
            auto* field_type = resolve_type(ctx, structs, field.type);
            if (field_type == nullptr || field_type->isVoidTy()) {
                return unknown_type_error("struct " + info->type->getName().str() + " field " +
                                              field.name,
                                          field.type, sd->location);
            }
            element_types.push_back(field_type);
        }
        info->type->setBody(element_types);
    }
    return std::nullopt;
}

static bool is_entry(const ast::FunctionDef& fn, OutputKind output_kind) {
    return output_kind == OutputKind::Executable && fn.name == entry_name;
}

// Lambda lifting names nested functions `outer$inner`; they are never visible outside the module.
static llvm::GlobalValue::LinkageTypes linkage_of(const ast::FunctionDef& fn,
                                                  OutputKind output_kind) {
    if (is_entry(fn, output_kind)) {
        return llvm::Function::ExternalLinkage;
    }
    if (fn.is_private || fn.name.contains('$')) {
        return llvm::Function::InternalLinkage;
    }
    return llvm::Function::ExternalLinkage;
}

// The x86-64 C ABI passes integers narrower than 32 bits extended. Returns are left unmarked: an
// attribute there would claim the callee extended them, which AArch64 doesn't promise.
static std::optional<llvm::Attribute::AttrKind> c_extension(const llvm::Type* type,
                                                            const ast::TypeRef& type_ref) {
    if (!type->isIntegerTy() || type->getIntegerBitWidth() >= 32) {
        return std::nullopt;
    }
    return is_unsigned(type_ref) ? llvm::Attribute::ZExt : llvm::Attribute::SExt;
}

static std::optional<CompileError> declare_extern(llvm::LLVMContext& ctx, llvm::Module& mod,
                                                  const StructRegistry& structs,
                                                  const ast::ExternDef& ext, NameMap& name_map) {
    auto param_types = std::vector<llvm::Type*>{};
    auto extensions = std::vector<std::optional<llvm::Attribute::AttrKind>>{};
    for (const auto& p : ext.parameters) {
        if (is_unit(p.type)) {
            continue;
        }
        auto* param_type = resolve_type(ctx, structs, p.type);
        if (param_type == nullptr) {
            return unknown_type_error(ext.name + " parameter " + p.name, p.type, ext.location);
        }
        param_types.push_back(param_type);
        extensions.push_back(c_extension(param_type, p.type));
    }
    auto* ret_type = resolve_type(ctx, structs, ext.return_type);
    if (ret_type == nullptr) {
        return unknown_type_error(ext.name + " return", ext.return_type, ext.location);
    }

    auto* fn_type = llvm::FunctionType::get(ret_type, param_types, false);
    auto* fn = mod.getFunction(ext.symbol);
    if (fn == nullptr) {
        fn = llvm::Function::Create(fn_type, llvm::Function::ExternalLinkage, ext.symbol, mod);
        for (size_t i = 0; i < extensions.size(); ++i) {
            if (extensions[i].has_value()) {
                fn->addParamAttr(static_cast<unsigned>(i), *extensions[i]);
            }
        }
    } else if (fn->getFunctionType() != fn_type) {
        return UnsupportedExpression{
            .context = "extern " + ext.name,
            .detail = "'" + ext.symbol + "' is already defined with different types",
            .line = ext.location.start_line,
            .col = ext.location.start_col,
        };
    }

    auto dotted = std::string{};
    for (const auto& part : ext.module_path) {
        dotted += part + ".";
    }
    name_map[dotted + ext.name] = ext.symbol;
    return std::nullopt;
}

static Result<std::unique_ptr<llvm::TargetMachine>, CompileError>
create_target_machine(const std::string& triple) {
    llvm::InitializeNativeTarget();
    llvm::InitializeNativeTargetAsmPrinter();

    auto error = std::string{};
    const auto* target = llvm::TargetRegistry::lookupTarget(triple, error);
    if (target == nullptr) {
        return CompileError(UnsupportedExpression{
            .context = "target lookup",
            .detail = error,
        });
    }
    return std::unique_ptr<llvm::TargetMachine>(target->createTargetMachine(
        triple, "generic", "", llvm::TargetOptions{}, llvm::Reloc::PIC_));
}

Result<EmittedModule, CompileError> emit_module(const ast::FurstModule& module,
                                                const std::vector<std::string>& manifests,
                                                OutputKind output_kind,
                                                const std::string& target_triple) {
    auto ctx = std::make_unique<llvm::LLVMContext>();
    auto llvm_mod = std::make_unique<llvm::Module>(module.source_file, *ctx);

    // Before any code: sizes and offsets are computed while emitting and optimising
    auto triple = target_triple.empty() ? llvm::sys::getDefaultTargetTriple() : target_triple;
    auto machine = create_target_machine(triple);
    if (machine.is_error()) {
        return machine.error();
    }
    llvm_mod->setTargetTriple(triple);
    llvm_mod->setDataLayout(machine.value()->createDataLayout());

    // Set up debug info
    auto dib = llvm::DIBuilder{*llvm_mod};
    auto* di_file = dib.createFile(module.source_file, ".");
    auto* di_cu = dib.createCompileUnit(llvm::dwarf::DW_LANG_C, di_file, "furstc", false, "", 0);

    llvm_mod->addModuleFlag(llvm::Module::Warning, "Debug Info Version",
                            llvm::DEBUG_METADATA_VERSION);
    llvm_mod->addModuleFlag(llvm::Module::Warning, "Dwarf Version", 4);

    auto structs = StructRegistry{};
    if (auto struct_error = declare_structs(*ctx, module, structs)) {
        return *struct_error;
    }

    // Build name map: full path -> mangled name
    auto name_map =
        output_kind == OutputKind::Executable ? NameMap{{entry_name, entry_symbol}} : NameMap{};
    declare_externals(*ctx, *llvm_mod, manifests, name_map);
    for (const auto& def : module.definitions) {
        if (!std::holds_alternative<ast::FunctionDef>(def)) {
            continue;
        }
        const auto& fn = std::get<ast::FunctionDef>(def);
        if (!is_entry(fn, output_kind) && !fn.module_path.empty()) {
            auto mangled = std::string{};
            auto dotted = std::string{};
            for (const auto& part : fn.module_path) {
                mangled += part + "__";
                dotted += part + ".";
            }
            mangled += fn.name;
            dotted += fn.name;
            name_map[dotted] = mangled;
        }
    }

    // Declare every function before emitting bodies so calls may refer to later definitions
    // (`let rec ... and ...` groups).
    struct Declared {
        const ast::FunctionDef* def;
        llvm::Function* function;
        std::vector<const ast::Parameter*> params; // one per LLVM argument; unit params dropped
    };
    auto declared = std::vector<Declared>{};
    for (const auto& def : module.definitions) {
        if (!std::holds_alternative<ast::FunctionDef>(def)) {
            continue;
        }
        const auto& fn = std::get<ast::FunctionDef>(def);

        // Mangle name with module path (e.g. Math__add); an executable's main becomes furst_main
        auto mangled_name = is_entry(fn, output_kind) ? std::string(entry_symbol) : fn.name;
        if (!is_entry(fn, output_kind) && !fn.module_path.empty()) {
            mangled_name = "";
            for (const auto& part : fn.module_path) {
                mangled_name += part + "__";
            }
            mangled_name += fn.name;
        }

        auto param_types = std::vector<llvm::Type*>{};
        auto params = std::vector<const ast::Parameter*>{};
        for (const auto& p : fn.parameters) {
            auto* param_type = resolve_type(*ctx, structs, p.type);
            if (param_type == nullptr) {
                return unknown_type_error(fn.name + " parameter " + p.name, p.type, fn.location);
            }
            if (param_type->isVoidTy()) {
                continue;
            }
            param_types.push_back(param_type);
            params.push_back(&p);
        }

        auto* ret_type = resolve_type(*ctx, structs, fn.return_type);
        if (ret_type == nullptr) {
            return unknown_type_error(fn.name + " return", fn.return_type, fn.location);
        }
        auto* fn_type = llvm::FunctionType::get(ret_type, param_types, false);
        auto* llvm_fn =
            llvm::Function::Create(fn_type, linkage_of(fn, output_kind), mangled_name, *llvm_mod);
        // LLVM renames a function whose name is taken
        if (llvm_fn->getName() != mangled_name) {
            return CompileError(DuplicateFunction{.name = mangled_name,
                                                  .line = fn.location.start_line,
                                                  .col = fn.location.start_col});
        }
        for (size_t i = 0; i < params.size(); ++i) {
            llvm_fn->getArg(static_cast<unsigned>(i))->setName(params[i]->name);
        }
        declared.push_back({.def = &fn, .function = llvm_fn, .params = std::move(params)});
    }

    for (const auto& def : module.definitions) {
        if (const auto* ext = std::get_if<ast::ExternDef>(&def)) {
            if (auto error = declare_extern(*ctx, *llvm_mod, structs, *ext, name_map)) {
                return *error;
            }
        }
    }

    for (const auto& [def, llvm_fn, params] : declared) {
        const auto& fn = *def;

        // Create debug info for function
        auto line = static_cast<unsigned>(fn.location.start_line);
        auto* di_fn_type =
            dib.createSubroutineType(dib.getOrCreateTypeArray({debug_type(dib, fn.return_type)}));
        auto* di_sp = dib.createFunction(di_file, fn.name, llvm_fn->getName(), di_file, line,
                                         di_fn_type, line, llvm::DINode::FlagPrototyped,
                                         llvm::DISubprogram::SPFlagDefinition);
        llvm_fn->setSubprogram(di_sp);

        auto dbg = DebugCtx{
            .dib = &dib,
            .cu = di_cu,
            .file = di_file,
            .scope = di_sp,
        };

        auto* entry = llvm::BasicBlock::Create(*ctx, "entry", llvm_fn);
        auto builder = llvm::IRBuilder<>{entry};

        // Set even without a source line: calls in a function with debug info need a location
        builder.SetCurrentDebugLocation(
            llvm::DILocation::get(*ctx, line, static_cast<unsigned>(fn.location.start_col), di_sp));

        auto context = FunctionContext{.def = fn,
                                       .symbol = llvm_fn->getName().str(),
                                       .loop_header = nullptr,
                                       .loop_params = {}};
        auto names = NamedValues{};
        for (const auto& p : fn.parameters) {
            if (is_unit(p.type)) {
                names[p.name] = nullptr;
            }
        }
        if (has_self_tail_call(fn.body, name_map, context.symbol)) {
            context.loop_header = llvm::BasicBlock::Create(*ctx, "tailrec", llvm_fn);
            builder.CreateBr(context.loop_header);
            builder.SetInsertPoint(context.loop_header);
            for (size_t i = 0; i < params.size(); ++i) {
                auto* arg = llvm_fn->getArg(static_cast<unsigned>(i));
                auto* phi = builder.CreatePHI(arg->getType(), 2, params[i]->name + ".tr");
                phi->addIncoming(arg, entry);
                context.loop_params.push_back(phi);
            }
            for (size_t i = 0; i < params.size(); ++i) {
                names[params[i]->name] =
                    store_parameter(builder, context.loop_params[i], params[i]->name);
            }
        } else {
            for (size_t i = 0; i < params.size(); ++i) {
                names[params[i]->name] = store_parameter(
                    builder, llvm_fn->getArg(static_cast<unsigned>(i)), params[i]->name);
            }
        }

        auto err = std::optional<CompileError>{};
        emit_tail_body(builder, *llvm_mod, names, dbg, name_map, structs, context, fn.body, &err);
        if (err.has_value()) {
            ice(err.value());
        }
        unmark_tail_calls_sharing_frame(*llvm_fn);
    }

    dib.finalize();

    // Verify module
    auto error_str = std::string{};
    auto error_stream = llvm::raw_string_ostream{error_str};
    if (llvm::verifyModule(*llvm_mod, &error_stream)) {
        return CompileError(UnsupportedExpression{
            .context = "module verification",
            .detail = error_str,
        });
    }

    return EmittedModule{
        .context = std::move(ctx),
        .module = std::move(llvm_mod),
    };
}

void optimize_module(llvm::Module& module, OptLevel level) {
    if (level == OptLevel::O0) {
        return;
    }

    auto opt = llvm::OptimizationLevel::O1;
    switch (level) {
    case OptLevel::O0:
        return;
    case OptLevel::O1:
        opt = llvm::OptimizationLevel::O1;
        break;
    case OptLevel::O2:
        opt = llvm::OptimizationLevel::O2;
        break;
    case OptLevel::O3:
        opt = llvm::OptimizationLevel::O3;
        break;
    }

    auto pb = llvm::PassBuilder{};
    auto lam = llvm::LoopAnalysisManager{};
    auto fam = llvm::FunctionAnalysisManager{};
    auto cgam = llvm::CGSCCAnalysisManager{};
    auto mam = llvm::ModuleAnalysisManager{};

    pb.registerModuleAnalyses(mam);
    pb.registerCGSCCAnalyses(cgam);
    pb.registerFunctionAnalyses(fam);
    pb.registerLoopAnalyses(lam);
    pb.crossRegisterProxies(lam, fam, cgam, mam);

    auto mpm = pb.buildPerModuleDefaultPipeline(opt);
    mpm.run(module, mam);
}

std::string print_ir(const llvm::Module& module) {
    auto ir_str = std::string{};
    auto ir_stream = llvm::raw_string_ostream{ir_str};
    module.print(ir_stream, nullptr);
    return ir_str;
}

Result<std::string, CompileError> emit_object(EmittedModule& emitted, const std::string& path) {
    auto target_machine = create_target_machine(emitted.module->getTargetTriple());
    if (target_machine.is_error()) {
        return target_machine.error();
    }

    auto ec = std::error_code{};
    auto dest = llvm::raw_fd_ostream{path, ec, llvm::sys::fs::OF_None};
    if (ec) {
        return CompileError(FileNotFound{.path = path});
    }

    auto pass = llvm::legacy::PassManager{};
    if (target_machine.value()->addPassesToEmitFile(pass, dest, nullptr,
                                                    llvm::CodeGenFileType::ObjectFile)) {
        return CompileError(UnsupportedExpression{
            .context = "object emission",
            .detail = "target machine cannot emit object files",
        });
    }

    pass.run(*emitted.module);
    dest.flush();

    return path;
}

void emit_panic(llvm::IRBuilder<>& builder, std::string_view message,
                const ast::SourceLocation& location) {
    auto& mod = *builder.GetInsertBlock()->getModule();
    auto* ptr_ty = builder.getPtrTy();
    auto* i64_ty = builder.getInt64Ty();
    auto callee = mod.getOrInsertFunction(
        "furst_panic",
        llvm::FunctionType::get(builder.getVoidTy(), {ptr_ty, ptr_ty, i64_ty, i64_ty}, false));
    auto* panic_fn = llvm::cast<llvm::Function>(callee.getCallee());
    panic_fn->setDoesNotReturn();
    panic_fn->setDoesNotThrow();

    llvm::Constant* file = mod.getNamedGlobal("furst.panic.file");
    if (file == nullptr) {
        file = builder.CreateGlobalString(mod.getSourceFileName(), "furst.panic.file");
    }
    auto* msg = builder.CreateGlobalString(message, "furst.panic.msg");

    auto* call = builder.CreateCall(callee, {msg, file, builder.getInt64(location.start_line),
                                             builder.getInt64(location.start_col)});
    call->setDoesNotReturn();
    builder.CreateUnreachable();
}

} // namespace furst
