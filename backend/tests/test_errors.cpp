#include "errors.h"
#include <gtest/gtest.h>

TEST(Errors, FileNotFoundFormatsPath) {
    furst::CompileError err = furst::FileNotFound{.path = "/tmp/missing.fso"};
    EXPECT_EQ(furst::format_error(err), "error: file not found: /tmp/missing.fso");
}

TEST(Errors, InvalidHeaderFormatsDetail) {
    furst::CompileError err = furst::InvalidHeader{.path = "test.fso", .detail = "bad magic bytes"};
    EXPECT_EQ(furst::format_error(err), "error: invalid .fso header in test.fso: bad magic bytes");
}

TEST(Errors, MalformedProtoFormatsDetail) {
    furst::CompileError err = furst::MalformedProto{.path = "test.fso", .detail = "unexpected EOF"};
    EXPECT_EQ(furst::format_error(err), "error: malformed protobuf in test.fso: unexpected EOF");
}

TEST(Errors, UnsupportedExpressionFormatsDetail) {
    furst::CompileError err =
        furst::UnsupportedExpression{.context = "emit_expr", .detail = "match expressions"};
    EXPECT_EQ(furst::format_error(err),
              "error: unsupported expression in emit_expr: match expressions");
}

TEST(Errors, TypeMismatchFormatsAll) {
    furst::CompileError err =
        furst::TypeMismatch{.context = "add", .expected = "i32", .actual = "float"};
    EXPECT_EQ(furst::format_error(err), "error: type mismatch in add: expected i32, got float");
}

TEST(Errors, UndefinedFunctionFormatsNameAndLocation) {
    furst::CompileError err =
        furst::UndefinedFunction{.name = "MyLib.Utils.f", .line = 2, .col = 3};
    EXPECT_EQ(furst::format_error(err), "error: undefined function MyLib.Utils.f at 2:3");
}

TEST(Errors, LinkErrorFormatsDetail) {
    furst::CompileError err =
        furst::LinkError{.detail = "runtime library libfurst_rt.a not found", .output = {}};
    EXPECT_EQ(furst::format_error(err),
              "error: link failed: runtime library libfurst_rt.a not found");
}

TEST(Errors, LinkErrorAppendsLinkerOutput) {
    furst::CompileError err =
        furst::LinkError{.detail = "cc exited with status 1", .output = "undefined reference"};
    EXPECT_EQ(furst::format_error(err),
              "error: link failed: cc exited with status 1\nundefined reference");
}
