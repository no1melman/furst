#include "furst_rt.h"

#include <array>
#include <cstring>
#include <gtest/gtest.h>

TEST(RuntimeDeathTest, PanicPrintsMessageAndExits101) {
    EXPECT_EXIT(furst_panic("division by zero", "src/main.fu", 3, 7),
                ::testing::ExitedWithCode(101),
                "^panic: division by zero\n  at src/main.fu:3:7\n$");
}

static int drop_calls = 0;
static void* dropped = nullptr;

static void count_drop(void* data) {
    ++drop_calls;
    dropped = data;
}

TEST(Runtime, ReleaseDropsExactlyOnceAtZero) {
    drop_calls = 0;
    dropped = nullptr;
    auto* data = static_cast<int64_t*>(furst_alloc(sizeof(int64_t)));
    ASSERT_NE(data, nullptr);
    *data = 42;

    furst_retain(data);
    furst_release(data, count_drop);
    EXPECT_EQ(drop_calls, 0);
    EXPECT_EQ(*data, 42);

    furst_release(data, count_drop);
    EXPECT_EQ(drop_calls, 1);
    EXPECT_EQ(dropped, data);
}

TEST(Runtime, ReleaseWithNullDropFrees) {
    auto* data = furst_alloc(0);
    ASSERT_NE(data, nullptr);
    furst_release(data, nullptr);
}

TEST(Runtime, AllocIsSixteenByteAligned) {
    auto* data = furst_alloc(1);
    EXPECT_EQ(reinterpret_cast<uintptr_t>(data) % 16, 0u);
    furst_release(data, nullptr);
}

TEST(Runtime, NullRetainReleaseIgnored) {
    furst_retain(nullptr);
    furst_release(nullptr, count_drop);
}

TEST(Runtime, ArgsRoundTrip) {
    auto a0 = std::string("prog");
    auto a1 = std::string("--flag");
    auto argv = std::array<char*, 3>{a0.data(), a1.data(), nullptr};
    furst_init_args(2, argv.data());

    EXPECT_EQ(furst_argc(), 2);
    EXPECT_STREQ(furst_argv(0), "prog");
    EXPECT_STREQ(furst_argv(1), "--flag");
    EXPECT_EQ(furst_argv(2), nullptr);
    EXPECT_EQ(furst_argv(-1), nullptr);
}
