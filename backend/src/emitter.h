#pragma once

#include "ast_types.h"
#include "backend.h"
#include "errors.h"
#include "result.h"

#include <llvm/IR/IRBuilder.h>
#include <llvm/IR/LLVMContext.h>
#include <llvm/IR/Module.h>

#include <memory>
#include <string>
#include <string_view>

namespace furst {

inline constexpr auto entry_symbol = "furst_main";

// Emits a call to the runtime's furst_panic followed by `unreachable`. The builder's block is
// terminated afterwards; callers must move to a new block before emitting more code.
void emit_panic(llvm::IRBuilder<>& builder, std::string_view message,
                const ast::SourceLocation& location);

struct EmittedModule {
    std::unique_ptr<llvm::LLVMContext> context;
    std::unique_ptr<llvm::Module> module;
};

Result<EmittedModule, CompileError> emit_module(const ast::FurstModule& ast_module,
                                                const std::vector<std::string>& manifests = {},
                                                OutputKind output_kind = OutputKind::Executable,
                                                const std::string& target_triple = {});

void optimize_module(llvm::Module& module, OptLevel level);

std::string print_ir(const llvm::Module& module);

Result<std::string, CompileError> emit_object(EmittedModule& emitted, const std::string& path);

} // namespace furst
