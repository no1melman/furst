#include "furst_rt.h"

#include <array>
#include <csignal>
#include <cstdlib>
#include <fcntl.h>
#include <filesystem>
#include <gtest/gtest.h>
#include <string>
#include <string_view>
#include <sys/time.h>
#include <unistd.h>

static const uint8_t* bytes(std::string_view text) {
    return reinterpret_cast<const uint8_t*>(text.data());
}

static int32_t open_path(std::string_view path, int32_t flags) {
    return furst_rt_open(bytes(path), path.size(), flags, 0600);
}

class RuntimeIo : public ::testing::Test {
  protected:
    void SetUp() override {
        auto name = std::string("/tmp/furst-io-XXXXXX");
        ASSERT_NE(mkdtemp(name.data()), nullptr);
        dir = name;
        file = name + "/file";
    }
    void TearDown() override { std::filesystem::remove_all(dir); }

    std::filesystem::path dir;
    std::string file;
};

TEST_F(RuntimeIo, WritesThenReadsBackToEndOfFile) {
    auto out = open_path(file, FURST_RT_O_WRONLY | FURST_RT_O_CREAT | FURST_RT_O_EXCL);
    ASSERT_GE(out, 0);
    EXPECT_EQ(furst_rt_write(out, bytes("hello"), 5), 5);
    EXPECT_EQ(furst_rt_close(out), 0);

    auto in = open_path(file, FURST_RT_O_RDONLY);
    ASSERT_GE(in, 0);
    auto buffer = std::array<uint8_t, 16>{};
    EXPECT_EQ(furst_rt_read(in, buffer.data(), buffer.size()), 5);
    EXPECT_EQ(std::string_view(reinterpret_cast<char*>(buffer.data()), 5), "hello");
    EXPECT_EQ(furst_rt_read(in, buffer.data(), buffer.size()), 0);
    EXPECT_EQ(furst_rt_close(in), 0);
}

TEST_F(RuntimeIo, OpenReadsOnlyLengthBytesOfThePath) {
    auto out = open_path(file, FURST_RT_O_WRONLY | FURST_RT_O_CREAT);
    ASSERT_GE(out, 0);
    furst_rt_close(out);
    auto longer = file + "-and-more";
    auto in = furst_rt_open(bytes(longer), file.size(), FURST_RT_O_RDONLY, 0);
    EXPECT_GE(in, 0);
    furst_rt_close(in);
}

TEST_F(RuntimeIo, OpenedFilesAreNotInherited) {
    auto fd = open_path(file, FURST_RT_O_WRONLY | FURST_RT_O_CREAT);
    ASSERT_GE(fd, 0);
    EXPECT_NE(fcntl(fd, F_GETFD) & FD_CLOEXEC, 0);
    furst_rt_close(fd);
}

TEST_F(RuntimeIo, OpenSaysWhyItFailed) {
    EXPECT_EQ(open_path(file, FURST_RT_O_RDONLY), -FURST_RT_ENOENT);
    EXPECT_EQ(open_path(dir.string(), FURST_RT_O_WRONLY), -FURST_RT_EISDIR);
    EXPECT_EQ(furst_rt_open(nullptr, 0, FURST_RT_O_RDONLY, 0), -FURST_RT_ENOENT);
}

TEST_F(RuntimeIo, OpenRejectsPathsAndFlagsItCannotPassOn) {
    using namespace std::string_view_literals;
    EXPECT_EQ(open_path("/dev/null\0.txt"sv, FURST_RT_O_RDONLY), -FURST_RT_EINVAL);
    EXPECT_EQ(open_path(std::string(4096, 'a'), FURST_RT_O_RDONLY), -FURST_RT_ENAMETOOLONG);
    EXPECT_EQ(open_path("/dev/null", O_DIRECTORY), -FURST_RT_EINVAL);
}

TEST_F(RuntimeIo, ClosedDescriptorIsAnError) {
    auto fd = open_path("/dev/null", FURST_RT_O_RDWR);
    ASSERT_GE(fd, 0);
    EXPECT_EQ(furst_rt_close(fd), 0);
    auto byte = uint8_t{0};
    EXPECT_EQ(furst_rt_read(fd, &byte, 1), -FURST_RT_EBADF);
    EXPECT_EQ(furst_rt_write(fd, &byte, 1), -FURST_RT_EBADF);
    EXPECT_EQ(furst_rt_close(fd), -FURST_RT_EBADF);
}

TEST_F(RuntimeIo, FullDeviceIsAnError) {
    auto fd = open_path("/dev/full", FURST_RT_O_WRONLY);
    ASSERT_GE(fd, 0);
    EXPECT_EQ(furst_rt_write(fd, bytes("x"), 1), -FURST_RT_ENOSPC);
    furst_rt_close(fd);
}

TEST(RuntimePipe, ClosedReaderIsAnErrorNotASignal) {
    furst_init_io();
    auto ends = std::array<int, 2>{};
    ASSERT_EQ(pipe(ends.data()), 0);
    furst_rt_close(ends[0]);
    EXPECT_EQ(furst_rt_write(ends[1], bytes("x"), 1), -FURST_RT_EPIPE);
    furst_rt_close(ends[1]);
}

TEST(RuntimePipe, FullPipeWritesPartThenReportsBlocked) {
    auto ends = std::array<int, 2>{};
    ASSERT_EQ(pipe2(ends.data(), O_NONBLOCK), 0);
    auto data = std::string(1 << 20, 'x');
    auto written = furst_rt_write(ends[1], bytes(data), data.size());
    EXPECT_GT(written, 0);
    EXPECT_LT(written, static_cast<int64_t>(data.size()));
    EXPECT_EQ(furst_rt_write(ends[1], bytes(data), data.size()), -FURST_RT_EAGAIN);
    furst_rt_close(ends[0]);
    furst_rt_close(ends[1]);
}

// Interrupts every blocking call once a millisecond while it lives
class Interruptions {
  public:
    explicit Interruptions(void (*handler)(int)) {
        struct sigaction action = {};
        action.sa_handler = handler;
        sigaction(SIGALRM, &action, &previous);
        set_timer(1000);
    }
    ~Interruptions() {
        set_timer(0);
        sigaction(SIGALRM, &previous, nullptr);
    }
    Interruptions(const Interruptions&) = delete;
    Interruptions& operator=(const Interruptions&) = delete;

  private:
    static void set_timer(int microseconds) {
        auto timer = itimerval{{0, microseconds}, {0, microseconds}};
        setitimer(ITIMER_REAL, &timer, nullptr);
    }
    struct sigaction previous = {};
};

static volatile sig_atomic_t interruptions = 0;
static int interrupted_pipe = -1;

TEST(RuntimeInterrupted, ReadRetriesUntilDataArrives) {
    auto ends = std::array<int, 2>{};
    ASSERT_EQ(pipe(ends.data()), 0);
    interrupted_pipe = ends[1];
    interruptions = 0;
    auto byte = uint8_t{0};
    auto result = int64_t{0};
    {
        auto timer = Interruptions([](int) {
            interruptions = interruptions + 1;
            if (interruptions == 3) {
                [[maybe_unused]] auto sent = write(interrupted_pipe, "x", 1);
            }
        });
        result = furst_rt_read(ends[0], &byte, 1);
    }
    EXPECT_EQ(result, 1);
    EXPECT_EQ(byte, 'x');
    EXPECT_GE(interruptions, 3);
    furst_rt_close(ends[0]);
    furst_rt_close(ends[1]);
}

TEST(RuntimeInterrupted, ReadGivesUpAfterTenRetries) {
    auto ends = std::array<int, 2>{};
    ASSERT_EQ(pipe(ends.data()), 0);
    interruptions = 0;
    auto byte = uint8_t{0};
    auto result = int64_t{0};
    {
        auto timer = Interruptions([](int) { interruptions = interruptions + 1; });
        result = furst_rt_read(ends[0], &byte, 1);
    }
    EXPECT_EQ(result, -FURST_RT_EINTR);
    EXPECT_GE(interruptions, 11);
    furst_rt_close(ends[0]);
    furst_rt_close(ends[1]);
}
