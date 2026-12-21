#include "backend.h"
#include <cstdlib>
#include <fstream>
#include <gtest/gtest.h>
#include <sstream>
#include <unistd.h>

// -- Integer literals --

TEST(Emitter, LiteralIntEmitsConstant) {
    auto result = furst::compile("tests/fixtures/literal_int.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    // let x = 42 → function returns i32 42
    EXPECT_TRUE(result.ir.find("ret i32 42") != std::string::npos) << result.ir;
}

// -- Arithmetic --

TEST(Emitter, SimpleAddEmitsAddInstruction) {
    auto result = furst::compile("tests/fixtures/simple_add.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    // let add x y = x + y → should have an add instruction
    EXPECT_TRUE(result.ir.find("add i32") != std::string::npos) << result.ir;
}

TEST(Emitter, ChainedOpsEmitsMultipleOps) {
    auto result = furst::compile("tests/fixtures/chained_ops.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    // let f a b c = a + b + c → two add instructions
    auto first = result.ir.find("add i32");
    ASSERT_TRUE(first != std::string::npos) << result.ir;
    auto second = result.ir.find("add i32", first + 1);
    EXPECT_TRUE(second != std::string::npos) << "expected two add instructions\n" << result.ir;
}

// -- Let bindings --

TEST(Emitter, LetBindingEmitsAllocaStoreLoad) {
    auto result = furst::compile("tests/fixtures/let_binding.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    // let f x = let y = x + 1 in y → should have alloca, store, load
    EXPECT_TRUE(result.ir.find("alloca i32") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("store i32") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("load i32") != std::string::npos) << result.ir;
}

// -- Function definitions --

TEST(Emitter, SimpleAddHasCorrectSignature) {
    auto result = furst::compile("tests/fixtures/simple_add.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("define i32 @add(i32 %x, i32 %y)") != std::string::npos)
        << result.ir;
}

TEST(Emitter, SimpleAddReturnsAddResult) {
    auto result = furst::compile("tests/fixtures/simple_add.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    // Function should return the result of the add, not a hardcoded 0
    EXPECT_TRUE(result.ir.find("ret i32 %addtmp") != std::string::npos) << result.ir;
}

TEST(Emitter, MultiFunctionEmitsBothFunctions) {
    auto result = furst::compile("tests/fixtures/multi_function.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("@foo") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("@bar") != std::string::npos) << result.ir;
}

// -- Function calls --

TEST(Emitter, FunctionCallEmitsCallInstruction) {
    auto result = furst::compile("tests/fixtures/big_script.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    // main calls compute(n)
    EXPECT_TRUE(result.ir.find("call i32 @compute") != std::string::npos) << result.ir;
}

TEST(Emitter, NestedFunctionCallUsesMangledName) {
    auto result = furst::compile("tests/fixtures/nested_function.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    // outer calls outer$inner(5) — frontend rewrites call name
    EXPECT_TRUE(result.ir.find("call i32 @\"outer$inner\"") != std::string::npos) << result.ir;
}

TEST(Emitter, CapturedParamPassedAsExtraArg) {
    auto result = furst::compile("tests/fixtures/captured_param.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    // outer$inner(x, y) — x is captured, y is own param
    // call should pass both: call i32 @"outer$inner"(i32 %x, i32 5)
    EXPECT_TRUE(result.ir.find("call i32 @\"outer$inner\"") != std::string::npos) << result.ir;
}

// -- File output --

TEST(Emitter, WritesLlFileWhenOutputPathSet) {
    char tmp[] = "/tmp/furst_test_XXXXXX";
    int fd = mkstemp(tmp);
    close(fd);
    std::string path = std::string(tmp) + ".ll";

    auto result = furst::compile(
        "tests/fixtures/simple_add.fso",
        {.output_path = path, .target_triple = {}, .link_libs = {}, .manifests = {}});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_EQ(result.output_path, path);

    // Read the file and check contents
    auto file = std::ifstream(path);
    auto contents = std::string(std::istreambuf_iterator<char>(file), {});
    EXPECT_TRUE(contents.find("define i32 @add") != std::string::npos) << contents;

    unlink(tmp);
    unlink(path.c_str());
}

TEST(Emitter, WritesObjectFileWhenOutputPathIsO) {
    char tmp[] = "/tmp/furst_test_XXXXXX";
    int fd = mkstemp(tmp);
    close(fd);
    std::string path = std::string(tmp) + ".o";

    auto result = furst::compile(
        "tests/fixtures/simple_add.fso",
        {.output_path = path, .target_triple = {}, .link_libs = {}, .manifests = {}});
    ASSERT_TRUE(result.success) << result.error_message;

    // Check file exists and has content (ELF magic: 0x7f ELF)
    auto file = std::ifstream(path, std::ios::binary);
    ASSERT_TRUE(file.is_open());
    char magic[4] = {};
    file.read(magic, 4);
    EXPECT_EQ(magic[0], 0x7f);
    EXPECT_EQ(magic[1], 'E');
    EXPECT_EQ(magic[2], 'L');
    EXPECT_EQ(magic[3], 'F');

    unlink(tmp);
    unlink(path.c_str());
}

// -- Optimization --

TEST(Emitter, O2RemovesAllocas) {
    auto result =
        furst::compile("tests/fixtures/let_binding.fso", {.output_path = {},
                                                          .target_triple = {},
                                                          .opt_level = furst::OptLevel::O2,
                                                          .link_libs = {},
                                                          .manifests = {}});
    ASSERT_TRUE(result.success) << result.error_message;
    // mem2reg should eliminate alloca/store/load
    EXPECT_TRUE(result.ir.find("alloca") == std::string::npos) << "O2 should eliminate allocas\n"
                                                               << result.ir;
}

// -- Debug info --

TEST(Emitter, IrContainsDebugMetadata) {
    auto result = furst::compile("tests/fixtures/simple_add.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("!DICompileUnit") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("!DISubprogram") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("furstc") != std::string::npos) << result.ir;
}

TEST(Emitter, NoFileWrittenWhenOutputPathEmpty) {
    auto result = furst::compile("tests/fixtures/simple_add.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.output_path.empty());
    // IR is still available in memory
    EXPECT_TRUE(result.ir.find("define i32 @add") != std::string::npos);
}

TEST(Emitter, ZeroParamFunctionHasNoArgs) {
    auto result = furst::compile("tests/fixtures/literal_int.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    // let x = 42 → lowered to zero-param function
    EXPECT_TRUE(result.ir.find("define i32 @x()") != std::string::npos) << result.ir;
}

// -- Module path mangling --

TEST(Emitter, ModulePathManglesName) {
    auto result = furst::compile("tests/fixtures/module_path.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    // Math.add → Math__add in LLVM IR
    EXPECT_TRUE(result.ir.find("define i32 @Math__add") != std::string::npos)
        << "expected mangled name Math__add\n"
        << result.ir;
}

TEST(Emitter, PrivateFunctionHasInternalLinkage) {
    auto result = furst::compile("tests/fixtures/module_path.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    // private let helper → internal linkage
    EXPECT_TRUE(result.ir.find("define internal i32 @Math__helper") != std::string::npos)
        << "expected internal linkage for private function\n"
        << result.ir;
}

TEST(Emitter, PublicFunctionHasExternalLinkage) {
    auto result = furst::compile("tests/fixtures/module_path.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    // public add → external linkage (no 'internal' keyword)
    auto pos = result.ir.find("define i32 @Math__add");
    ASSERT_TRUE(pos != std::string::npos) << result.ir;
    // 'define i32' not 'define internal i32' means external linkage
    auto line_start = result.ir.rfind('\n', pos);
    auto line = result.ir.substr(line_start + 1, pos - line_start - 1);
    EXPECT_TRUE(line.find("internal") == std::string::npos)
        << "public function should not have internal linkage\n"
        << result.ir;
}

TEST(Emitter, LiftedNestedFunctionHasInternalLinkage) {
    auto result = furst::compile("tests/fixtures/nested_function.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("define internal i32 @\"outer$inner\"") != std::string::npos)
        << result.ir;
    EXPECT_TRUE(result.ir.find("define i32 @outer") != std::string::npos) << result.ir;
}

// -- Entry point --

TEST(Emitter, LibraryMainKeepsModuleQualifiedName) {
    auto result = furst::compile("tests/fixtures/library_main.fso",
                                 {.output_path = {},
                                  .target_triple = {},
                                  .output_kind = furst::OutputKind::Library,
                                  .link_libs = {},
                                  .manifests = {}});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("define i32 @Lib__main") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("call i32 @Lib__main") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("furst_main") == std::string::npos) << result.ir;
}

TEST(Emitter, ExecutableMainBecomesEntrySymbol) {
    auto result = furst::compile("tests/fixtures/executable_main.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("define i32 @furst_main") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("App__main") == std::string::npos) << result.ir;
}

// -- Float arithmetic --

TEST(Emitter, FloatAddEmitsFAdd) {
    auto result = furst::compile("tests/fixtures/float_add.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("fadd double") != std::string::npos)
        << "expected fadd double instruction\n"
        << result.ir;
}

TEST(Emitter, FloatFunctionHasDoubleSignature) {
    auto result = furst::compile("tests/fixtures/float_add.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("define double @addFloats(double %x, double %y)") !=
                std::string::npos)
        << "expected double params and return type\n"
        << result.ir;
}

TEST(Emitter, FloatFunctionCallUsesDouble) {
    auto result = furst::compile("tests/fixtures/float_add.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("call double @addFloats") != std::string::npos)
        << "expected call with double return\n"
        << result.ir;
}

// -- Return value --

TEST(Emitter, FunctionBodyReturnsLastExpression) {
    auto result = furst::compile("tests/fixtures/let_binding.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    // let f x = let y = x + 1; y → should load y and return it
    EXPECT_TRUE(result.ir.find("load i32") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("ret i32 %y") != std::string::npos) << result.ir;
}

// -- Core expressions (ADR-0012) --

static std::string compile_ir(const std::string& fixture) {
    auto result = furst::compile(fixture, {});
    EXPECT_TRUE(result.success) << result.error_message;
    return result.ir;
}

static bool contains(const std::string& haystack, const std::string& needle) {
    return haystack.find(needle) != std::string::npos;
}

TEST(Emitter, BoolLiteralsAreI1Constants) {
    auto ir = compile_ir("tests/fixtures/bool_literal.fso");
    EXPECT_TRUE(contains(ir, "define i1 @yes()")) << ir;
    EXPECT_TRUE(contains(ir, "ret i1 true")) << ir;
    EXPECT_TRUE(contains(ir, "ret i1 false")) << ir;
}

TEST(Emitter, ComparisonsPickPredicateBySignedness) {
    auto ir = compile_ir("tests/fixtures/compare_ops.fso");
    EXPECT_TRUE(contains(ir, "icmp slt i32 %a, %b")) << ir;
    EXPECT_TRUE(contains(ir, "icmp ult i32 %a, %b")) << ir;
    EXPECT_TRUE(contains(ir, "fcmp olt double %a, %b")) << ir;
    EXPECT_TRUE(contains(ir, "icmp uge i8 %a, %b")) << ir;
    EXPECT_TRUE(contains(ir, "icmp eq i64 %a, %b")) << ir;
    EXPECT_TRUE(contains(ir, "icmp ne i32 %a, %b")) << ir;
}

TEST(Emitter, LogicalAndShortCircuitsWithPhi) {
    auto ir = compile_ir("tests/fixtures/logical_ops.fso");
    EXPECT_TRUE(contains(ir, "br i1 %a, label %and.rhs, label %and.end")) << ir;
    EXPECT_TRUE(contains(ir, "phi i1 [ false, %entry ], [ %b, %and.rhs ]")) << ir;
}

TEST(Emitter, LogicalOrShortCircuitsWithPhi) {
    auto ir = compile_ir("tests/fixtures/logical_ops.fso");
    EXPECT_TRUE(contains(ir, "br i1 %a, label %or.end, label %or.rhs")) << ir;
    EXPECT_TRUE(contains(ir, "phi i1 [ true, %entry ], [ %b, %or.rhs ]")) << ir;
}

TEST(Emitter, NotFlipsI1) {
    auto ir = compile_ir("tests/fixtures/logical_ops.fso");
    EXPECT_TRUE(contains(ir, "xor i1 %a, true")) << ir;
}

TEST(Emitter, IntegerDivisionChecksForZeroAndPanics) {
    auto ir = compile_ir("tests/fixtures/div_ops.fso");
    EXPECT_TRUE(contains(ir, "icmp eq i32 %b, 0")) << ir;
    EXPECT_TRUE(contains(ir, "call void @furst_panic(ptr @furst.panic.msg")) << ir;
    EXPECT_TRUE(contains(ir, "c\"division by zero\\00\"")) << ir;
    EXPECT_TRUE(contains(ir, "sdiv i32 %a, %safedivisor")) << ir;
    EXPECT_TRUE(contains(ir, "srem i64 %a, %safedivisor")) << ir;
    EXPECT_TRUE(contains(ir, "udiv i16 %a, %b")) << ir;
    EXPECT_TRUE(contains(ir, "urem i64 %a, %b")) << ir;
}

TEST(Emitter, SignedDivisionByMinusOneWraps) {
    auto ir = compile_ir("tests/fixtures/div_ops.fso");
    EXPECT_TRUE(contains(ir, "icmp eq i32 %b, -1")) << ir;
    EXPECT_TRUE(contains(ir, "select i1 %divminusone, i32 1, i32 %b")) << ir;
}

TEST(Emitter, FloatDivisionHasNoZeroCheck) {
    auto ir = compile_ir("tests/fixtures/div_ops.fso");
    auto fn = ir.substr(ir.find("define double @divFloat"));
    EXPECT_TRUE(contains(fn, "fdiv double %a, %b")) << fn;
    EXPECT_FALSE(contains(fn.substr(0, fn.find('}')), "furst_panic")) << fn;
}

TEST(Emitter, SizedLiteralsUseTheirWidth) {
    auto ir = compile_ir("tests/fixtures/int_widths.fso");
    EXPECT_TRUE(contains(ir, "define i8 @byte()")) << ir;
    EXPECT_TRUE(contains(ir, "ret i8 -56")) << ir; // 200uy
    EXPECT_TRUE(contains(ir, "ret i8 -128")) << ir;
    EXPECT_TRUE(contains(ir, "ret i16 -300")) << ir;
    EXPECT_TRUE(contains(ir, "ret i16 -1")) << ir;         // 65535us
    EXPECT_TRUE(contains(ir, "ret i32 -294967296")) << ir; // 4000000000u
    EXPECT_TRUE(contains(ir, "ret i64 9000000000")) << ir;
    EXPECT_TRUE(contains(ir, "define i64 @ulong()")) << ir;
    EXPECT_TRUE(contains(ir, "ret float 1.500000e+00")) << ir;
    EXPECT_TRUE(contains(ir, "ret i8 -91")) << ir; // 0b1010_0101uy
}

TEST(Emitter, BitwiseOpsEmitAndOrXorNot) {
    auto ir = compile_ir("tests/fixtures/bitwise_ops.fso");
    EXPECT_TRUE(contains(ir, "and i8 %a, %b")) << ir;
    EXPECT_TRUE(contains(ir, "or i32 %a, %b")) << ir;
    EXPECT_TRUE(contains(ir, "xor i16 %a, %b")) << ir;
    EXPECT_TRUE(contains(ir, "xor i32 %a, -1")) << ir;
}

TEST(Emitter, ShiftsMaskAmountAndPickShiftBySignedness) {
    auto ir = compile_ir("tests/fixtures/bitwise_ops.fso");
    EXPECT_TRUE(contains(ir, "and i8 %n, 7")) << ir;
    EXPECT_TRUE(contains(ir, "shl i8 %a, %shiftamt")) << ir;
    EXPECT_TRUE(contains(ir, "lshr i8 %a, %shiftamt")) << ir;
    EXPECT_TRUE(contains(ir, "ashr i8 %a, %shiftamt")) << ir;
}

TEST(Emitter, IntegerConversionsTruncateOrExtendBySourceSignedness) {
    auto ir = compile_ir("tests/fixtures/conversions.fso");
    EXPECT_TRUE(contains(ir, "trunc i32 %a to i8")) << ir;
    EXPECT_TRUE(contains(ir, "sext i8 %a to i64")) << ir;
    EXPECT_TRUE(contains(ir, "zext i8 %a to i64")) << ir;
    EXPECT_TRUE(contains(ir, "zext i1 %a to i32")) << ir;
}

TEST(Emitter, FloatConversionsUseSaturatingIntrinsics) {
    auto ir = compile_ir("tests/fixtures/conversions.fso");
    EXPECT_TRUE(contains(ir, "sitofp i32 %a to double")) << ir;
    EXPECT_TRUE(contains(ir, "uitofp i32 %a to float")) << ir;
    EXPECT_TRUE(contains(ir, "@llvm.fptosi.sat.i32.f64(double %a)")) << ir;
    EXPECT_TRUE(contains(ir, "@llvm.fptoui.sat.i16.f64(double %a)")) << ir;
    EXPECT_TRUE(contains(ir, "fpext float %a to double")) << ir;
}

TEST(Emitter, CharLiteralsAreI32ScalarValues) {
    auto ir = compile_ir("tests/fixtures/char_literal.fso");
    EXPECT_TRUE(contains(ir, "ret i32 97")) << ir;
    EXPECT_TRUE(contains(ir, "ret i32 128512")) << ir;
    EXPECT_TRUE(contains(ir, "ret i32 10")) << ir;
}

// -- Structs --

TEST(Emitter, StructDefinitionEmitsNamedType) {
    auto result = furst::compile("tests/fixtures/struct_basic.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("%Point = type { i32, i32 }") != std::string::npos) << result.ir;
}

TEST(Emitter, StructTypeNameIsModuleQualified) {
    auto result = furst::compile("tests/fixtures/struct_module.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("%Geo.Point = type { i32, i32 }") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("define %Geo.Point @Geo__origin(i32 %n)") != std::string::npos)
        << result.ir;
}

TEST(Emitter, StructConstructionAllocasAndStoresViaGep) {
    auto result = furst::compile("tests/fixtures/struct_basic.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("alloca %Point") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("getelementptr inbounds nuw %Point, ptr %structtmp, i32 0, i32 1") !=
                std::string::npos)
        << result.ir;
    EXPECT_TRUE(result.ir.find("store i32 %b, ptr %y.ptr") != std::string::npos) << result.ir;
}

TEST(Emitter, StructReturnedByValue) {
    auto result = furst::compile("tests/fixtures/struct_basic.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("define %Point @make(i32 %a, i32 %b)") != std::string::npos)
        << result.ir;
    EXPECT_TRUE(result.ir.find("ret %Point %structval") != std::string::npos) << result.ir;
}

TEST(Emitter, StructParamFieldAccessUsesExtractValue) {
    auto result = furst::compile("tests/fixtures/struct_basic.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("define i32 @sum(%Point %p)") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("extractvalue %Point %p, 1") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("call i32 @sum(%Point") != std::string::npos) << result.ir;
}

TEST(Emitter, NestedStructFieldAccessChainsGeps) {
    auto result = furst::compile("tests/fixtures/struct_nested.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("%Segment = type { %Point, %Point }") != std::string::npos)
        << result.ir;
    EXPECT_TRUE(result.ir.find("getelementptr inbounds nuw %Point, ptr %start.ptr") !=
                std::string::npos)
        << result.ir;
}

// -- Control flow (ADR-0012 §6-8) --

TEST(Emitter, IfValueMergesBranchesWithPhi) {
    auto ir = compile_ir("tests/fixtures/if_else.fso");
    EXPECT_TRUE(contains(ir, "br i1 %c, label %if.then, label %if.else")) << ir;
    EXPECT_TRUE(contains(ir, "phi i32 [ %a, %if.then ], [ %b, %if.else ]")) << ir;
}

TEST(Emitter, IfInTailPositionReturnsFromEachBranch) {
    auto ir = compile_ir("tests/fixtures/if_else.fso");
    auto choose = ir.substr(ir.find("define i32 @choose"));
    EXPECT_TRUE(contains(choose, "ret i32 1")) << ir;
    EXPECT_TRUE(contains(choose, "ret i32 2")) << ir;
    EXPECT_FALSE(contains(choose.substr(0, choose.find("\n}")), "phi")) << ir;
}

TEST(Emitter, SelfTailCallBecomesLoopAtO0) {
    auto ir = compile_ir("tests/fixtures/tail_loop.fso");
    EXPECT_TRUE(contains(ir, "br label %tailrec")) << ir;
    EXPECT_TRUE(contains(ir, "%acc.tr = phi i32 [ %acc, %entry ]")) << ir;
    EXPECT_FALSE(contains(ir, "call i32 @sumTo")) << ir;
}

TEST(Emitter, LetSlotsInTailLoopStayInEntryBlock) {
    auto ir = compile_ir("tests/fixtures/tail_loop.fso");
    auto alloca = ir.find("alloca i32");
    ASSERT_NE(alloca, std::string::npos) << ir;
    EXPECT_LT(alloca, ir.find("tailrec:")) << ir;
}

TEST(Emitter, MutualRecursionCallsAreMarkedTail) {
    auto ir = compile_ir("tests/fixtures/mutual_recursion.fso");
    EXPECT_TRUE(contains(ir, "tail call i1 @isOdd(i32 %subtmp)")) << ir;
    EXPECT_TRUE(contains(ir, "tail call i1 @isEven(i32 %subtmp)")) << ir;
}

TEST(Emitter, UnitFunctionsReturnVoid) {
    auto ir = compile_ir("tests/fixtures/unit_function.fso");
    EXPECT_TRUE(contains(ir, "define void @noop(i32 %x)")) << ir;
    EXPECT_TRUE(contains(ir, "ret void")) << ir;
    EXPECT_TRUE(contains(ir, "call void @noop(i32 %x)")) << ir;
}

TEST(Emitter, EntryPointTakesNoArguments) {
    auto ir = compile_ir("tests/fixtures/unit_function.fso");
    EXPECT_TRUE(contains(ir, "define i32 @furst_main()")) << ir;
    EXPECT_TRUE(contains(ir, "call void @twice(i32 1)")) << ir;
}

// -- Extern functions --

TEST(Emitter, ExternIsDeclaredUnderItsCSymbolAndCalledDirectly) {
    auto result = furst::compile("tests/fixtures/extern_call.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("declare i32 @abs(i32)") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("declare i32 @getpid()") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("declare void @exit(i32)") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("call i32 @abs(i32") != std::string::npos) << result.ir;
    EXPECT_TRUE(result.ir.find("@distance") == std::string::npos) << result.ir;
}

TEST(Emitter, ExternExtendsNarrowIntegerParameters) {
    auto result = furst::compile("tests/fixtures/extern_narrow.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("declare i1 @narrow(i8 signext, i16 zeroext, i1 zeroext, i32)") !=
                std::string::npos)
        << result.ir;
}

// -- Raw pointers --

TEST(Emitter, PointerOperationsEmitSingleInstructions) {
    auto result = furst::compile("tests/fixtures/raw_pointer.fso", {});
    ASSERT_TRUE(result.success) << result.error_message;
    for (const auto* expected :
         {"define i64 @pairSize(ptr %p)", "getelementptr %Pair, ptr %p, i64 1",
          "store %Pair %structval, ptr %offset", "load %Pair, ptr %offset", "ret ptr null",
          "icmp eq ptr %calltmp"}) {
        EXPECT_TRUE(result.ir.find(expected) != std::string::npos) << expected << "\n" << result.ir;
    }
}

TEST(Emitter, SizeOfUsesTheTargetsLayoutAtEveryLevel) {
    for (auto level : {furst::OptLevel::O0, furst::OptLevel::O2}) {
        auto result = furst::compile("tests/fixtures/raw_pointer.fso", {.output_path = {},
                                                                        .target_triple = {},
                                                                        .opt_level = level,
                                                                        .link_libs = {},
                                                                        .manifests = {}});
        ASSERT_TRUE(result.success) << result.error_message;
        EXPECT_TRUE(result.ir.find("ret i64 16") != std::string::npos) << result.ir;
    }
}

TEST(Emitter, ManifestPointersAreDeclaredAsPointers) {
    char path[] = "/tmp/furst_manifest_XXXXXX";
    int fd = mkstemp(path);
    close(fd);
    std::ofstream(path) << "Dep.Cell.get 2 RawPtr<RawPtr<u8>> i64 RawPtr<Dep.Cell.Box>\n";
    auto result = furst::compile(
        "tests/fixtures/simple_add.fso",
        {.output_path = {}, .target_triple = {}, .link_libs = {}, .manifests = {path}});
    unlink(path);
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("declare ptr @Dep__Cell__get(i64, ptr)") != std::string::npos)
        << result.ir;
}

// -- Byte strings (ADR-0007.1p) --

TEST(Emitter, ByteStringIsAReadOnlyGlobalWithAHiddenNul) {
    auto ir = compile_ir("tests/fixtures/byte_string.fso");
    EXPECT_TRUE(contains(ir, R"(private unnamed_addr constant [4 x i8] c"hi\0A\00")")) << ir;
    EXPECT_TRUE(contains(ir, R"(private unnamed_addr constant [1 x i8] zeroinitializer)")) << ir;
}

TEST(Emitter, ByteStringIsAPointerAndLength) {
    auto ir = compile_ir("tests/fixtures/byte_string.fso");
    EXPECT_TRUE(contains(ir, "define { ptr, i64 } @greeting()")) << ir;
    EXPECT_TRUE(contains(ir, "ret { ptr, i64 } { ptr @bytes, i64 3 }")) << ir;
    EXPECT_TRUE(contains(ir, "i64 0 }")) << ir;
    EXPECT_TRUE(contains(ir, "define { ptr, i64 } @pass({ ptr, i64 } %s)")) << ir;
}

TEST(Emitter, ManifestSlicesAreDeclaredAsSlices) {
    char path[] = "/tmp/furst_manifest_XXXXXX";
    int fd = mkstemp(path);
    close(fd);
    std::ofstream(path) << "Dep.Text.trim 1 Slice<u8> Slice<u8>\n";
    auto result = furst::compile(
        "tests/fixtures/simple_add.fso",
        {.output_path = {}, .target_triple = {}, .link_libs = {}, .manifests = {path}});
    unlink(path);
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(result.ir.find("declare { ptr, i64 } @Dep__Text__trim({ ptr, i64 })") !=
                std::string::npos)
        << result.ir;
}

TEST(Emitter, ManifestArraysKeepTheirSizes) {
    char path[] = "/tmp/furst_manifest_XXXXXX";
    int fd = mkstemp(path);
    close(fd);
    std::ofstream(path) << "Dep.Tables.pick 2 i32[2][3] u8[4] Slice<i32[2]>\n";
    auto result = furst::compile(
        "tests/fixtures/simple_add.fso",
        {.output_path = {}, .target_triple = {}, .link_libs = {}, .manifests = {path}});
    unlink(path);
    ASSERT_TRUE(result.success) << result.error_message;
    EXPECT_TRUE(
        contains(result.ir, "declare [3 x [2 x i32]] @Dep__Tables__pick([4 x i8], { ptr, i64 })"))
        << result.ir;
}

TEST(Emitter, ArrayLiteralsStoreEachElement) {
    auto ir = compile_ir("tests/fixtures/arrays.fso");
    EXPECT_TRUE(contains(ir, "define [3 x i32] @build(i32 %n)")) << ir;
    EXPECT_TRUE(contains(ir, "%arraytmp = alloca [3 x i32]")) << ir;
    EXPECT_TRUE(contains(ir, "store i32 %n, ptr %0")) << ir;
    EXPECT_TRUE(contains(ir, "getelementptr inbounds [3 x i32], ptr %arraytmp, i64 0, i64 2"))
        << ir;
    EXPECT_TRUE(contains(ir, "store i32 3, ptr %2")) << ir;
}

TEST(Emitter, ArraysNestAndSitInStructs) {
    auto ir = compile_ir("tests/fixtures/arrays.fso");
    EXPECT_TRUE(contains(ir, "%Row = type { [2 x i32] }")) << ir;
    EXPECT_TRUE(contains(ir, "define [3 x i32] @pass([3 x i32] %xs)")) << ir;
    EXPECT_TRUE(contains(ir, "define [3 x [2 x i8]] @rows()")) << ir;
    EXPECT_TRUE(contains(ir, "define [2 x i32] @kept()")) << ir;
}

TEST(Emitter, ArrayFillLoopsOverEveryElement) {
    auto ir = compile_ir("tests/fixtures/array_fill.fso");
    EXPECT_TRUE(contains(ir, "define [4096 x i8] @filled(i8 %n)")) << ir;
    EXPECT_TRUE(contains(ir, "%filltmp = alloca [4096 x i8]")) << ir;
    EXPECT_TRUE(contains(ir, "%fill.index = phi i64 [ 0, %entry ], [ %fill.next, %fill.loop ]"))
        << ir;
    EXPECT_TRUE(contains(ir, "store i8 %n, ptr %fill.addr")) << ir;
    EXPECT_TRUE(contains(ir, "%fill.more = icmp ult i64 %fill.next, 4096")) << ir;
    EXPECT_TRUE(contains(ir, "%arrayval = load [4096 x i8], ptr %filltmp")) << ir;
}

TEST(Emitter, ArrayFillNests) {
    auto ir = compile_ir("tests/fixtures/array_fill.fso");
    EXPECT_TRUE(contains(ir, "store i32 7, ptr %fill.addr")) << ir;
    EXPECT_TRUE(contains(ir, "store [2 x i32] %arrayval, ptr %fill.addr")) << ir;
}

TEST(Emitter, ArrayFillWorksOutItsValueOnce) {
    auto ir = compile_ir("tests/fixtures/array_fill.fso");
    auto body = ir.substr(ir.find("@sevens()"));
    EXPECT_LT(body.find("call i32 @seven()"), body.find("fill.loop:")) << ir;
}

TEST(Emitter, SliceLengthReadsTheSecondField) {
    auto ir = compile_ir("tests/fixtures/slice_operations.fso");
    EXPECT_TRUE(contains(ir, "define i64 @count({ ptr, i64 } %s)")) << ir;
    EXPECT_TRUE(contains(ir, "%length = extractvalue { ptr, i64 } %s, 1")) << ir;
}

TEST(Emitter, UnsafePtrReadsTheFirstField) {
    auto ir = compile_ir("tests/fixtures/slice_operations.fso");
    EXPECT_TRUE(contains(ir, "define i8 @first({ ptr, i64 } %s)")) << ir;
    EXPECT_TRUE(contains(ir, "%ptr = extractvalue { ptr, i64 } %s, 0")) << ir;
    EXPECT_TRUE(contains(ir, "load i8, ptr %ptr")) << ir;
}

TEST(Emitter, SliceItemOrReadsOnlyInRange) {
    auto ir = compile_ir("tests/fixtures/slice_operations.fso");
    EXPECT_TRUE(contains(ir, "define i8 @third({ ptr, i64 } %s)")) << ir;
    EXPECT_TRUE(contains(ir, "%inrange = icmp ult i64 2, %length")) << ir;
    EXPECT_TRUE(contains(ir, "br i1 %inrange, label %item.read, label %item.done")) << ir;
    EXPECT_TRUE(contains(ir, "%item.addr = getelementptr inbounds i8, ptr %ptr, i64 2")) << ir;
    EXPECT_TRUE(contains(ir, "%item = phi i8 [ %element, %item.read ], [ 0, %entry ]")) << ir;
    EXPECT_FALSE(contains(ir, "furst_panic")) << ir;
}

static std::string function_body(const std::string& ir, const std::string& name) {
    auto start = ir.find("@" + name + "(", ir.find("define"));
    return ir.substr(start, ir.find("\n}", start) - start);
}

TEST(Emitter, SliceOfArrayViewsItsStorage) {
    auto ir = compile_ir("tests/fixtures/slice_of_array.fso");
    auto named = function_body(ir, "named");
    EXPECT_TRUE(contains(named, "%view = insertvalue { ptr, i64 } poison, ptr %xs, 0")) << named;
    EXPECT_TRUE(contains(named, "%slice = insertvalue { ptr, i64 } %view, i64 2, 1")) << named;
    auto field = function_body(ir, "field");
    EXPECT_TRUE(contains(field, "insertvalue { ptr, i64 } poison, ptr %cells.ptr1, 0")) << field;
}

TEST(Emitter, ArrayParametersGetOneSlot) {
    auto ir = compile_ir("tests/fixtures/slice_of_array.fso");
    auto body = function_body(ir, "parameter");
    EXPECT_TRUE(contains(body, "store [3 x i32] %xs, ptr %xs.addr")) << body;
    EXPECT_TRUE(contains(body, "%view = insertvalue { ptr, i64 } poison, ptr %xs.addr, 0")) << body;
    EXPECT_FALSE(contains(body, "slicedtmp")) << body;
    auto rounds = function_body(ir, "rounds");
    EXPECT_TRUE(contains(rounds, "store [2 x i32] %xs.tr, ptr %xs.addr")) << rounds;
}

TEST(Emitter, CallsThatCanReachTheFrameAreNotTailCalls) {
    auto ir = compile_ir("tests/fixtures/slice_of_array.fso");
    auto shared = function_body(ir, "shared");
    EXPECT_TRUE(contains(shared, "%slicedtmp = alloca [2 x i32]")) << shared;
    EXPECT_TRUE(contains(shared, "call i64 @count(")) << shared;
    EXPECT_FALSE(contains(shared, "tail call")) << shared;
    EXPECT_TRUE(contains(function_body(ir, "untouched"), "tail call i64 @count(")) << ir;
}

TEST(Emitter, SliceClampCutsToWhatExists) {
    auto ir = compile_ir("tests/fixtures/slice_operations.fso");
    auto body = function_body(ir, "part");
    EXPECT_TRUE(contains(body, "icmp sgt i64 %a, 0")) << body;
    EXPECT_TRUE(contains(body, "icmp slt i64 %b, %length")) << body;
    EXPECT_TRUE(contains(body, "%clamp.some = icmp slt i64 %clamp.start, %clamp.stop")) << body;
    EXPECT_TRUE(contains(body, "%clamp.offset = select i1 %clamp.some, i64 %clamp.start, i64 0"))
        << body;
    EXPECT_TRUE(contains(body, "getelementptr inbounds i32, ptr %ptr, i64 %clamp.offset")) << body;
    EXPECT_FALSE(contains(body, "furst_panic")) << body;
}
