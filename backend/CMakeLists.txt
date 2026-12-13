cmake_minimum_required(VERSION 3.25)

# Read version from shared VERSION file
file(READ "${CMAKE_CURRENT_SOURCE_DIR}/../VERSION" FURST_VERSION)
string(STRIP "${FURST_VERSION}" FURST_VERSION)

project(FurstBackend
    VERSION ${FURST_VERSION}
    DESCRIPTION "Furst compiler backend — .fso to LLVM IR"
    LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 23)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
set(CMAKE_EXPORT_COMPILE_COMMANDS ON)

# --- Compiler warnings ---
add_compile_options(-Wall -Wextra -Wpedantic -Werror -Wno-error=cpp)

# --- Dependencies ---
find_package(Protobuf REQUIRED)
find_package(absl REQUIRED)
find_package(LLVM REQUIRED CONFIG)
find_package(GTest REQUIRED)

message(STATUS "Found Protobuf ${Protobuf_VERSION}")
message(STATUS "Found LLVM ${LLVM_PACKAGE_VERSION}")
message(STATUS "Found GTest ${GTest_VERSION}")

# LLVM setup
include_directories(SYSTEM ${LLVM_INCLUDE_DIRS})
link_directories(${LLVM_LIBRARY_DIRS})
add_definitions(${LLVM_DEFINITIONS})

if(NOT LLVM_ENABLE_RTTI)
    add_compile_options(-fno-rtti)
endif()

llvm_map_components_to_libnames(LLVM_LIBS
    support
    core
    irreader
    target
    codegen
    nativecodegen
    passes
    ipo
    coroutines
)

# --- Proto codegen ---
set(PROTO_SRC_DIR "${CMAKE_CURRENT_SOURCE_DIR}/../proto")
protobuf_generate_cpp(PROTO_SRCS PROTO_HDRS "${PROTO_SRC_DIR}/furst_ast.proto")
set_source_files_properties(${PROTO_SRCS} PROPERTIES COMPILE_FLAGS "-Wno-error")

# --- Runtime (libfurst_rt.a, linked into every Furst executable) ---
set(ROOT_BUILD_DIR "${CMAKE_CURRENT_SOURCE_DIR}/../build")
add_subdirectory(${CMAKE_CURRENT_SOURCE_DIR}/../runtime runtime)

# --- Backend library (shared between exe and tests) ---
add_library(furst_backend STATIC
    src/backend.cpp
    src/errors.cpp
    src/fso_reader.cpp
    src/emitter.cpp
    ${PROTO_SRCS}
)
target_include_directories(furst_backend PUBLIC
    src
    ${CMAKE_CURRENT_BINARY_DIR}  # for generated .pb.h
)
target_link_libraries(furst_backend PUBLIC
    protobuf::libprotobuf
    absl::log_internal_check_op
    absl::strings
    ${LLVM_LIBS}
)
add_dependencies(furst_backend furst_rt)
set(FURST_RT_INSTALL_PATH "" CACHE FILEPATH "Where furstc looks for libfurst_rt.a when it isn't next to furstc (packaging)")
if(FURST_RT_INSTALL_PATH)
    target_compile_definitions(furst_backend PRIVATE FURST_RT_FALLBACK_PATH="${FURST_RT_INSTALL_PATH}")
else()
    target_compile_definitions(furst_backend PRIVATE FURST_RT_FALLBACK_PATH="$<TARGET_FILE:furst_rt>")
endif()

# --- Backend CLI binary ---
add_executable(furstc
    src/main.cpp
)
target_link_libraries(furstc PRIVATE furst_backend)
target_compile_definitions(furstc PRIVATE FURST_VERSION="${FURST_VERSION}")

# Copy binary to root build/ dir after building
add_custom_command(TARGET furstc POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E make_directory ${ROOT_BUILD_DIR}
    COMMAND ${CMAKE_COMMAND} -E copy $<TARGET_FILE:furstc> ${ROOT_BUILD_DIR}/
    COMMENT "Copying furstc to ${ROOT_BUILD_DIR}"
)

# --- Tests ---
enable_testing()

add_executable(backend_tests
    tests/test_smoke.cpp
    tests/test_errors.cpp
    tests/test_reader.cpp
    tests/test_emitter.cpp
    tests/test_ice.cpp
    tests/test_integration.cpp
    tests/test_panic_emit.cpp
    tests/test_runtime.cpp
    tests/test_runtime_io.cpp
)
target_link_libraries(backend_tests PRIVATE
    furst_backend
    furst_rt_core
    GTest::gtest_main
)
include(GoogleTest)
gtest_discover_tests(backend_tests
    WORKING_DIRECTORY ${CMAKE_CURRENT_SOURCE_DIR}
)

# --- Format target ---
find_program(CLANG_FORMAT clang-format)
if(CLANG_FORMAT)
    file(GLOB_RECURSE ALL_CXX_SOURCES
        "${CMAKE_CURRENT_SOURCE_DIR}/src/*.cpp"
        "${CMAKE_CURRENT_SOURCE_DIR}/src/*.h"
        "${CMAKE_CURRENT_SOURCE_DIR}/tests/*.cpp"
        "${CMAKE_CURRENT_SOURCE_DIR}/tests/*.h"
        "${CMAKE_CURRENT_SOURCE_DIR}/../runtime/src/*.c"
        "${CMAKE_CURRENT_SOURCE_DIR}/../runtime/include/*.h"
    )
    add_custom_target(format
        COMMAND ${CLANG_FORMAT} -i ${ALL_CXX_SOURCES}
        COMMENT "Running clang-format"
        VERBATIM
    )
    add_custom_target(format-check
        COMMAND ${CLANG_FORMAT} --dry-run --Werror ${ALL_CXX_SOURCES}
        COMMENT "Checking clang-format"
        VERBATIM
    )
endif()

# --- Lint target ---
find_program(CLANG_TIDY clang-tidy)
if(CLANG_TIDY)
    add_custom_target(lint
        COMMAND ${CLANG_TIDY} -p ${CMAKE_BINARY_DIR}
            ${CMAKE_CURRENT_SOURCE_DIR}/src/*.cpp
            ${CMAKE_CURRENT_SOURCE_DIR}/src/*.h
        COMMENT "Running clang-tidy"
        VERBATIM
    )
endif()
