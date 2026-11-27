#include "backend.h"
#include "emitter.h"

#include <gtest/gtest.h>
#include <llvm/IR/Verifier.h>
#include <llvm/Support/raw_ostream.h>

static llvm::Function* make_fn(llvm::Module& mod, const std::string& name) {
    auto* fn_type = llvm::FunctionType::get(llvm::Type::getInt32Ty(mod.getContext()), false);
    return llvm::Function::Create(fn_type, llvm::Function::ExternalLinkage, name, mod);
}

static size_t count(const std::string& haystack, const std::string& needle) {
    auto n = size_t{0};
    for (auto pos = haystack.find(needle); pos != std::string::npos;
         pos = haystack.find(needle, pos + 1)) {
        ++n;
    }
    return n;
}

TEST(PanicEmit, EmitsVerifiedCallToFurstPanic) {
    auto ctx = llvm::LLVMContext{};
    auto mod = llvm::Module{"src/main.fu", ctx};

    for (const auto* name : {"f", "g"}) {
        auto* fn = make_fn(mod, name);
        auto builder = llvm::IRBuilder<>{llvm::BasicBlock::Create(ctx, "entry", fn)};
        furst::emit_panic(builder, "division by zero", {.start_line = 3, .start_col = 7});
    }

    auto errors = std::string{};
    auto errors_stream = llvm::raw_string_ostream{errors};
    ASSERT_FALSE(llvm::verifyModule(mod, &errors_stream)) << errors;

    auto ir = furst::print_ir(mod);
    EXPECT_EQ(count(ir, "declare void @furst_panic(ptr, ptr, i64, i64)"), 1u) << ir;
    EXPECT_EQ(count(ir, "call void @furst_panic(ptr @furst.panic.msg"), 2u) << ir;
    EXPECT_EQ(count(ir, "i64 3, i64 7)"), 2u) << ir;
    EXPECT_EQ(count(ir, "unreachable"), 2u) << ir;
    EXPECT_EQ(count(ir, "c\"src/main.fu\\00\""), 1u) << ir;
    EXPECT_EQ(count(ir, "c\"division by zero\\00\""), 2u) << ir;
    EXPECT_TRUE(mod.getFunction("furst_panic")->doesNotReturn());
}

TEST(PanicEmit, EntryPointEmittedAsFurstMain) {
    auto result = furst::compile("tests/fixtures/return_42.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_NE(result.ir.find("define i32 @furst_main("), std::string::npos) << result.ir;
    EXPECT_EQ(result.ir.find("@main("), std::string::npos) << result.ir;
    EXPECT_NE(result.ir.find("name: \"main\", linkageName: \"furst_main\""), std::string::npos)
        << result.ir;
}
