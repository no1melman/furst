#include "emitter.h"
#include "backend.h"

#include <llvm/IR/DIBuilder.h>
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

#include <fstream>
#include <optional>
#include <sstream>
#include <unordered_map>
#include <vector>

namespace furst {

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

// Returns nullptr for an unknown user-defined type
static llvm::Type* resolve_type(llvm::LLVMContext& ctx, const StructRegistry& structs,
                                const ast::TypeRef& type_ref) {
    if (std::holds_alternative<ast::BuiltinKind>(type_ref)) {
        switch (std::get<ast::BuiltinKind>(type_ref)) {
        case ast::BuiltinKind::I32:
            return llvm::Type::getInt32Ty(ctx);
        case ast::BuiltinKind::I64:
            return llvm::Type::getInt64Ty(ctx);
        case ast::BuiltinKind::Float:
            return llvm::Type::getFloatTy(ctx);
        case ast::BuiltinKind::Double:
            return llvm::Type::getDoubleTy(ctx);
        case ast::BuiltinKind::Void:
            return llvm::Type::getInt32Ty(ctx); // functions return i32 by default
        case ast::BuiltinKind::String:
            return llvm::PointerType::getUnqual(llvm::Type::getInt8Ty(ctx));
        }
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
    if (type->isIntegerTy(32)) {
        return "i32";
    }
    if (type->isIntegerTy(64)) {
        return "i64";
    }
    if (type->isFloatTy()) {
        return "float";
    }
    if (type->isDoubleTy()) {
        return "double";
    }
    if (type->isPointerTy()) {
        return "string";
    }
    if (type->isVoidTy()) {
        return "void";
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

static llvm::Value* emit_operation(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                   NamedValues& names, const DebugCtx& dbg, const NameMap& name_map,
                                   const StructRegistry& structs, const ast::Operation& op,
                                   std::optional<CompileError>* err) {
    auto* lhs = emit_expression(builder, mod, names, dbg, name_map, structs, op.left, err);
    auto* rhs = emit_expression(builder, mod, names, dbg, name_map, structs, op.right, err);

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
    }

    return nullptr;
}

static llvm::Value* emit_let_binding(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                     NamedValues& names, const DebugCtx& dbg,
                                     const NameMap& name_map, const StructRegistry& structs,
                                     const ast::LetBinding& binding,
                                     std::optional<CompileError>* err) {
    auto* val = emit_expression(builder, mod, names, dbg, name_map, structs, binding.value, err);
    if (val == nullptr) {
        return nullptr;
    }

    auto* alloca = builder.CreateAlloca(val->getType(), nullptr, binding.name);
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

    auto* storage = builder.CreateAlloca(info.type, nullptr, "structtmp");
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

struct StructPointer {
    llvm::Value* ptr = nullptr;
    const StructInfo* info = nullptr;
};

// Address of a struct held in memory (let-bound, or a field of one), so field reads become a
// GEP + load instead of loading the whole aggregate. nullopt when the struct is only a value.
static std::optional<StructPointer> struct_pointer(llvm::IRBuilder<>& builder, NamedValues& names,
                                                   const StructRegistry& structs,
                                                   const ast::Expression& expr,
                                                   std::optional<CompileError>* err) {
    if (!expr.kind) {
        return std::nullopt;
    }
    if (const auto* name = std::get_if<std::string>(expr.kind.get())) {
        auto it = names.find(*name);
        if (it == names.end()) {
            return std::nullopt;
        }
        auto* alloca = llvm::dyn_cast<llvm::AllocaInst>(it->second);
        if (alloca == nullptr) {
            return std::nullopt;
        }
        const auto* info = struct_info_for(structs, alloca->getAllocatedType());
        if (info == nullptr) {
            return std::nullopt;
        }
        return StructPointer{.ptr = alloca, .info = info};
    }
    if (const auto* access = std::get_if<ast::FieldAccess>(expr.kind.get())) {
        auto base = struct_pointer(builder, names, structs, access->target, err);
        if (!base.has_value()) {
            return std::nullopt;
        }
        auto index = lookup_field(*base->info, access->field_name, expr.location, err);
        if (!index.has_value()) {
            return std::nullopt;
        }
        const auto* info = struct_info_for(structs, base->info->type->getElementType(*index));
        if (info == nullptr) {
            return std::nullopt;
        }
        auto* ptr = builder.CreateStructGEP(base->info->type, base->ptr, *index,
                                            access->field_name + ".ptr");
        return StructPointer{.ptr = ptr, .info = info};
    }
    return std::nullopt;
}

static llvm::Value* emit_field_access(llvm::IRBuilder<>& builder, llvm::Module& mod,
                                      NamedValues& names, const DebugCtx& dbg,
                                      const NameMap& name_map, const StructRegistry& structs,
                                      const ast::FieldAccess& access,
                                      const ast::SourceLocation& loc,
                                      std::optional<CompileError>* err) {
    if (auto base = struct_pointer(builder, names, structs, access.target, err)) {
        auto index = lookup_field(*base->info, access.field_name, loc, err);
        if (!index.has_value()) {
            return nullptr;
        }
        auto* field_ptr = builder.CreateStructGEP(base->info->type, base->ptr, *index,
                                                  access.field_name + ".ptr");
        return builder.CreateLoad(base->info->type->getElementType(*index), field_ptr,
                                  access.field_name);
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
        const auto& lit = std::get<ast::LiteralValue>(kind);
        if (std::holds_alternative<int32_t>(lit)) {
            return builder.getInt32(std::get<int32_t>(lit));
        }
        if (std::holds_alternative<double>(lit)) {
            return llvm::ConstantFP::get(builder.getDoubleTy(), std::get<double>(lit));
        }
    }

    // Identifier — look up in named values
    if (std::holds_alternative<std::string>(kind)) {
        const auto& name = std::get<std::string>(kind);
        auto it = names.find(name);
        if (it != names.end()) {
            auto* val = it->second;
            if (auto* alloca = llvm::dyn_cast<llvm::AllocaInst>(val)) {
                return builder.CreateLoad(alloca->getAllocatedType(), alloca, name);
            }
            return val;
        }
        return nullptr;
    }

    // Binary operation
    if (std::holds_alternative<ast::Operation>(kind)) {
        return emit_operation(builder, mod, names, dbg, name_map, structs,
                              std::get<ast::Operation>(kind), err);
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

    if (const auto* access = std::get_if<ast::FieldAccess>(&kind)) {
        return emit_field_access(builder, mod, names, dbg, name_map, structs, *access,
                                 expr.location, err);
    }

    // Function call
    if (std::holds_alternative<ast::FunctionCall>(kind)) {
        const auto& call = std::get<ast::FunctionCall>(kind);

        // Resolve mangled name via name map
        auto resolved_name = call.name;
        auto it_nm = name_map.find(call.name);
        if (it_nm != name_map.end()) {
            resolved_name = it_nm->second;
        }
        auto* callee = mod.getFunction(resolved_name);
        if (callee == nullptr) {
            return nullptr;
        }

        if (callee->arg_size() != call.arguments.size()) {
            *err = TypeMismatch{
                .context = call.name,
                .expected = std::to_string(callee->arg_size()) + " arguments",
                .actual = std::to_string(call.arguments.size()) + " arguments",
                .line = expr.location.start_line,
                .col = expr.location.start_col,
            };
            return nullptr;
        }

        auto args = std::vector<llvm::Value*>{};
        args.reserve(call.arguments.size());
        for (size_t i = 0; i < call.arguments.size(); ++i) {
            auto* val = emit_expression(builder, mod, names, dbg, name_map, structs,
                                        call.arguments[i], err);
            if (val == nullptr) {
                return nullptr;
            }
            auto* expected_type = callee->getFunctionType()->getParamType(i);
            if (val->getType() != expected_type) {
                *err = TypeMismatch{
                    .context = call.name + " argument " + std::to_string(i + 1),
                    .expected = llvm_type_name(expected_type),
                    .actual = llvm_type_name(val->getType()),
                    .line = call.arguments[i].location.start_line,
                    .col = call.arguments[i].location.start_col,
                };
                return nullptr;
            }
            args.push_back(val);
        }

        return builder.CreateCall(callee, args, "calltmp");
    }

    return nullptr;
}

// -- Public API --

static llvm::Type* type_from_string(llvm::LLVMContext& ctx, const std::string& s) {
    if (s == "i64") {
        return llvm::Type::getInt64Ty(ctx);
    }
    if (s == "float") {
        return llvm::Type::getFloatTy(ctx);
    }
    if (s == "double") {
        return llvm::Type::getDoubleTy(ctx);
    }
    if (s == "string") {
        return llvm::PointerType::getUnqual(llvm::Type::getInt8Ty(ctx));
    }
    return llvm::Type::getInt32Ty(ctx); // default: i32
}

static void declare_externals(llvm::LLVMContext& ctx, llvm::Module& mod,
                              const std::vector<std::string>& manifests) {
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

            // skip if already declared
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
                param_types.push_back((iss >> pt) ? type_from_string(ctx, pt)
                                                  : llvm::Type::getInt32Ty(ctx));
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
            if (field_type == nullptr) {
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

Result<EmittedModule, CompileError> emit_module(const ast::FurstModule& module,
                                                const std::vector<std::string>& manifests) {
    auto ctx = std::make_unique<llvm::LLVMContext>();
    auto llvm_mod = std::make_unique<llvm::Module>(module.source_file, *ctx);

    // Declare external functions from dependency manifests
    declare_externals(*ctx, *llvm_mod, manifests);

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

    // Build name map: original name -> mangled name
    auto name_map = NameMap{{entry_name, entry_symbol}};
    for (const auto& def : module.definitions) {
        if (!std::holds_alternative<ast::FunctionDef>(def)) {
            continue;
        }
        const auto& fn = std::get<ast::FunctionDef>(def);
        if (fn.name != entry_name && !fn.module_path.empty()) {
            auto mangled = std::string{};
            auto dotted = std::string{};
            for (const auto& part : fn.module_path) {
                mangled += part + "__";
                dotted += part + ".";
            }
            mangled += fn.name;
            dotted += fn.name;
            name_map[fn.name] = mangled;
            name_map[dotted] = mangled;
        }
    }

    for (const auto& def : module.definitions) {
        if (!std::holds_alternative<ast::FunctionDef>(def)) {
            continue;
        }
        const auto& fn = std::get<ast::FunctionDef>(def);

        // Mangle name with module path (e.g. Math__add); the entry point becomes furst_main
        auto mangled_name = fn.name == entry_name ? std::string(entry_symbol) : fn.name;
        if (fn.name != entry_name && !fn.module_path.empty()) {
            mangled_name = "";
            for (const auto& part : fn.module_path) {
                mangled_name += part + "__";
            }
            mangled_name += fn.name;
        }

        auto param_types = std::vector<llvm::Type*>{};
        param_types.reserve(fn.parameters.size());
        for (const auto& p : fn.parameters) {
            auto* param_type = resolve_type(*ctx, structs, p.type);
            if (param_type == nullptr) {
                return unknown_type_error(fn.name + " parameter " + p.name, p.type, fn.location);
            }
            param_types.push_back(param_type);
        }

        auto* ret_type = resolve_type(*ctx, structs, fn.return_type);
        if (ret_type == nullptr) {
            return unknown_type_error(fn.name + " return", fn.return_type, fn.location);
        }
        auto* fn_type = llvm::FunctionType::get(ret_type, param_types, false);
        auto linkage =
            fn.is_private ? llvm::Function::InternalLinkage : llvm::Function::ExternalLinkage;
        auto* llvm_fn = llvm::Function::Create(fn_type, linkage, mangled_name, *llvm_mod);

        // Create debug info for function
        auto line = static_cast<unsigned>(fn.location.start_line);
        auto* di_ret_type = [&]() -> llvm::DIType* {
            if (std::holds_alternative<ast::BuiltinKind>(fn.return_type)) {
                switch (std::get<ast::BuiltinKind>(fn.return_type)) {
                case ast::BuiltinKind::I64:
                    return dib.createBasicType("i64", 64, llvm::dwarf::DW_ATE_signed);
                case ast::BuiltinKind::Float:
                    return dib.createBasicType("float", 32, llvm::dwarf::DW_ATE_float);
                case ast::BuiltinKind::Double:
                    return dib.createBasicType("double", 64, llvm::dwarf::DW_ATE_float);
                default:
                    break;
                }
            }
            return dib.createBasicType("i32", 32, llvm::dwarf::DW_ATE_signed);
        }();
        auto* di_fn_type = dib.createSubroutineType(dib.getOrCreateTypeArray({di_ret_type}));
        auto* di_sp =
            dib.createFunction(di_file, fn.name, mangled_name, di_file, line, di_fn_type, line,
                               llvm::DINode::FlagPrototyped, llvm::DISubprogram::SPFlagDefinition);
        llvm_fn->setSubprogram(di_sp);

        auto dbg = DebugCtx{
            .dib = &dib,
            .cu = di_cu,
            .file = di_file,
            .scope = di_sp,
        };

        auto names = NamedValues{};
        auto param_idx = 0u;
        for (auto& arg : llvm_fn->args()) {
            arg.setName(fn.parameters[param_idx].name);
            names[fn.parameters[param_idx].name] = &arg;
            param_idx++;
        }

        auto* entry = llvm::BasicBlock::Create(*ctx, "entry", llvm_fn);
        auto builder = llvm::IRBuilder<>{entry};

        // Set initial debug location to function start
        set_debug_loc(builder, dbg, fn.location);

        auto err = std::optional<CompileError>{};

        llvm::Value* last_val = nullptr;
        for (const auto& expr : fn.body) {
            last_val =
                emit_expression(builder, *llvm_mod, names, dbg, name_map, structs, expr, &err);
            if (err.has_value()) {
                ice(err.value());
            }
        }

        if (last_val != nullptr) {
            if (last_val->getType() != ret_type) {
                ice(TypeMismatch{
                    .context = fn.name + " return",
                    .expected = llvm_type_name(ret_type),
                    .actual = llvm_type_name(last_val->getType()),
                    .line = fn.location.start_line,
                    .col = fn.location.start_col,
                });
            }
            builder.CreateRet(last_val);
        } else {
            builder.CreateRet(llvm::Constant::getNullValue(ret_type));
        }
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

Result<std::string, CompileError> emit_object(EmittedModule& emitted, const std::string& path,
                                              const std::string& target_triple_override) {
    llvm::InitializeNativeTarget();
    llvm::InitializeNativeTargetAsmPrinter();

    auto target_triple = target_triple_override.empty() ? llvm::sys::getDefaultTargetTriple()
                                                        : target_triple_override;
    emitted.module->setTargetTriple(target_triple);

    auto error = std::string{};
    auto* target = llvm::TargetRegistry::lookupTarget(target_triple, error);
    if (target == nullptr) {
        return CompileError(UnsupportedExpression{
            .context = "target lookup",
            .detail = error,
        });
    }

    auto* target_machine = target->createTargetMachine(target_triple, "generic", "",
                                                       llvm::TargetOptions{}, llvm::Reloc::PIC_);

    emitted.module->setDataLayout(target_machine->createDataLayout());

    auto ec = std::error_code{};
    auto dest = llvm::raw_fd_ostream{path, ec, llvm::sys::fs::OF_None};
    if (ec) {
        return CompileError(FileNotFound{.path = path});
    }

    auto pass = llvm::legacy::PassManager{};
    if (target_machine->addPassesToEmitFile(pass, dest, nullptr,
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
