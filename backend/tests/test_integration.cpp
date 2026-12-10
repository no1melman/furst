#include "backend.h"
#include <cstdlib>
#include <gtest/gtest.h>
#include <unistd.h>

static int compile_and_run(const std::string& fixture,
                           furst::OptLevel opt_level = furst::OptLevel::O0) {
    char tmp[] = "/tmp/furst_integ_XXXXXX";
    int fd = mkstemp(tmp);
    close(fd);
    auto exe_path = std::string(tmp);

    auto result = furst::compile(fixture, {.output_path = exe_path,
                                           .target_triple = {},
                                           .opt_level = opt_level,
                                           .link_libs = {},
                                           .manifests = {}});
    if (!result.success) {
        unlink(tmp);
        ADD_FAILURE() << "compile failed: " << result.error_message;
        return -1;
    }

    auto status = system(exe_path.c_str());
    unlink(exe_path.c_str());

    // system() returns encoded status — extract exit code
    if (WIFEXITED(status)) {
        return WEXITSTATUS(status);
    }
    return -1;
}

TEST(Integration, Return42ExitsWithCode42) {
    auto exit_code = compile_and_run("tests/fixtures/return_42.fso");
    EXPECT_EQ(exit_code, 42);
}

TEST(Integration, AddAndReturnExitsWithCode42) {
    auto exit_code = compile_and_run("tests/fixtures/add_and_return.fso");
    EXPECT_EQ(exit_code, 42);
}

TEST(Integration, CoreExpressionsComputeExitCode) {
    auto exit_code = compile_and_run("tests/fixtures/core_expr_run.fso");
    EXPECT_EQ(exit_code, 184);
}

TEST(Integration, DivisionByZeroPanics) {
    auto exit_code = compile_and_run("tests/fixtures/div_by_zero.fso");
    EXPECT_EQ(exit_code, 101);
}

TEST(Integration, StructPassedAndReturnedExitsWithFieldSum) {
    auto exit_code = compile_and_run("tests/fixtures/struct_basic.fso");
    EXPECT_EQ(exit_code, 42);
}

TEST(Integration, NestedStructExitsWithFieldSum) {
    auto exit_code = compile_and_run("tests/fixtures/struct_nested.fso");
    EXPECT_EQ(exit_code, 41);
}

TEST(Integration, ExternCallsReachLibc) {
    auto exit_code = compile_and_run("tests/fixtures/extern_call.fso");
    EXPECT_EQ(exit_code, 42);
}

TEST(Integration, RawPointersReachTheHeap) {
    EXPECT_EQ(compile_and_run("tests/fixtures/raw_pointer.fso"), 42);
    EXPECT_EQ(compile_and_run("tests/fixtures/raw_pointer.fso", furst::OptLevel::O2), 42);
}

TEST(Integration, LinksIntoPathWithSpaces) {
    char tmp[] = "/tmp/furst integ XXXXXX";
    ASSERT_NE(mkdtemp(tmp), nullptr);
    auto dir = std::string(tmp);
    auto exe_path = dir + "/return 42";

    auto result = furst::compile(
        "tests/fixtures/return_42.fso",
        {.output_path = exe_path, .target_triple = {}, .link_libs = {}, .manifests = {}});
    ASSERT_TRUE(result.success) << result.error_message;

    auto status = system(("'" + exe_path + "'").c_str());
    unlink(exe_path.c_str());
    rmdir(tmp);
    ASSERT_TRUE(WIFEXITED(status));
    EXPECT_EQ(WEXITSTATUS(status), 42);
}

TEST(Integration, FailedLinkReportsLinkError) {
    char tmp[] = "/tmp/furst_integ_XXXXXX";
    int fd = mkstemp(tmp);
    close(fd);
    unlink(tmp);

    auto result =
        furst::compile("tests/fixtures/return_42.fso", {.output_path = tmp,
                                                        .target_triple = {},
                                                        .link_libs = {"/nonexistent/libmissing.a"},
                                                        .manifests = {}});
    unlink(tmp);
    ASSERT_FALSE(result.success);
    EXPECT_TRUE(result.error_message.starts_with("error: link failed: cc exited with status"))
        << result.error_message;
    EXPECT_TRUE(result.error_message.find("libmissing.a") != std::string::npos)
        << result.error_message;
}
