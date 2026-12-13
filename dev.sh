#!/usr/bin/env bash
set -euo pipefail

ROOT="$(git rev-parse --show-toplevel)"
cd "${ROOT}/backend"

export CC=clang
export CXX=clang++

configure() {
    case "${1:-}" in
        debug)   cmake -B build -G Ninja -DCMAKE_BUILD_TYPE=Debug "${@:2}" ;;
        release) cmake -B build -G Ninja -DCMAKE_BUILD_TYPE=Release "${@:2}" ;;
        asan)    cmake -B build -G Ninja -DCMAKE_BUILD_TYPE=Debug -DCMAKE_CXX_FLAGS="-fsanitize=address,undefined" "${@:2}" ;;
        *)       cmake -B build -G Ninja "$@" ;;
    esac
}

build()   { cmake --build build "$@"; }
test()    { ensure-fixtures && ctest --test-dir build --output-on-failure "$@"; }
fmt()     { cmake --build build --target format; }
fmt-check() { cmake --build build --target format-check; }
lint()    { cmake --build build --target lint; }
clean()   { rm -rf build; }
rebuild() { clean && configure "$@" && build; }
cycle()   { fmt && build && test; }

FIXTURE_GEN="${ROOT}/frontend/tests/Emit/GenerateFixtures.fs"
FIXTURE_DIR="${ROOT}/backend/tests/fixtures"

gen-fixtures() {
    dotnet test "${ROOT}/frontend" --filter 'GenerateFixtures' --verbosity quiet
}

fixtures-stale() {
    local name fixture oldest=""
    for name in $(grep -o 'Generate fixture: [a-z0-9_]*' "${FIXTURE_GEN}" | cut -d' ' -f3); do
        fixture="${FIXTURE_DIR}/${name}.fso"
        [[ -f "${fixture}" ]] || return 0
        if [[ -z "${oldest}" || "${fixture}" -ot "${oldest}" ]]; then oldest="${fixture}"; fi
    done
    [[ -n "$(find "${ROOT}/frontend/src" "${ROOT}/frontend/tests/Emit" "${ROOT}/proto" \
        \( -name bin -o -name obj \) -prune -o \
        -type f \( -name '*.fs' -o -name '*.fsproj' -o -name '*.proto' \) -newer "${oldest}" -print -quit)" ]]
}

ensure-fixtures() {
    if fixtures-stale; then
        echo "==> .fso fixtures missing or older than frontend sources, regenerating..."
        gen-fixtures
    fi
}

preflight() { gen-fixtures && cycle; }

dotnet-rid() {
    case "$(uname -m)" in
        x86_64)  echo linux-x64 ;;
        aarch64) echo linux-arm64 ;;
        *)       echo "unsupported architecture: $(uname -m)" >&2; return 1 ;;
    esac
}

publish-be() {
    mkdir -p "${ROOT}/build"
    echo "==> Building backend (furstc)..."
    configure "$@" && build
    cp build/furstc "${ROOT}/build/furstc"
    cp build/libfurst_rt.a "${ROOT}/build/libfurst_rt.a"
}

publish-fe() {
    local rid project
    rid="$(dotnet-rid)"
    mkdir -p "${ROOT}/build"
    for project in furstp/Furst.Furstp furst/Furst.Cli; do
        echo "==> Publishing ${project%%/*}..."
        dotnet publish "${ROOT}/frontend/src/${project}.fsproj" \
            -c Release -r "${rid}" -o "${ROOT}/build" \
            -p:DebugType=none -p:DebugSymbols=false --nologo -v quiet
    done
}

publish() {
    rm -rf "${ROOT}/build"
    publish-be "$@" && publish-fe

    echo ""
    echo "published to build/:"
    echo "  build/furst    — furst CLI (build, run, new, ...)"
    echo "  build/furstp   — frontend compiler (.fu -> .fso)"
    echo "  build/furstc   — backend compiler (.fso -> native)"
    echo "  build/libfurst_rt.a — runtime linked into executables"
}

# Frontend commands
fe-test()  { cd "${ROOT}/frontend" && dotnet test "$@"; }
fe-build() { cd "${ROOT}/frontend" && dotnet build "$@"; }

int-test() { dotnet test "${ROOT}/tests/Furst.Integration.Tests" "$@"; }

# Tree-sitter commands (nix develop .#treesitter)
TS_DIR="${ROOT}/tree-sitter-furst"
export TREE_SITTER_LIBDIR="${TS_DIR}/build"
ts-generate() { mkdir -p "${TREE_SITTER_LIBDIR}" && cd "${TS_DIR}" && tree-sitter generate "$@"; }
ts-test()     { ts-generate && tree-sitter test "$@" && find "${ROOT}/examples" "${ROOT}/tests/programs/run" -name '*.fu' -exec tree-sitter parse --quiet {} +; }
ts-parse()    { ts-generate && tree-sitter parse "$@"; }

cmd="${1:-help}"
shift || true

case "$cmd" in
    configure|build|test|fmt|fmt-check|lint|clean|rebuild|cycle|gen-fixtures|ensure-fixtures|preflight|publish|publish-be|publish-fe|int-test|fe-test|fe-build|ts-generate|ts-test|ts-parse)
        "$cmd" "$@"
        ;;
    help|*)
        echo "usage: dev.sh <command> [args...]"
        echo ""
        echo "backend:"
        echo "  configure [mode]   cmake configure (debug|release|asan)"
        echo "  build [args]       build all targets"
        echo "  test [args]        run tests (runs ensure-fixtures first)"
        echo "  fmt                clang-format"
        echo "  fmt-check          fail if clang-format would change anything"
        echo "  lint               clang-tidy"
        echo "  clean              rm -rf build"
        echo "  rebuild [mode]     clean + configure + build"
        echo "  cycle              fmt + build + test"
        echo "  gen-fixtures       regenerate .fso test fixtures"
        echo "  ensure-fixtures    gen-fixtures if any .fso fixture is missing or older than"
        echo "                     frontend sources (.fso is gitignored; fresh checkouts have none)"
        echo "  preflight          gen-fixtures + cycle"
        echo ""
        echo "frontend:"
        echo "  fe-test [args]     dotnet test"
        echo "  fe-build [args]    dotnet build"
        echo ""
        echo "tree-sitter (nix develop .#treesitter):"
        echo "  ts-generate        tree-sitter generate"
        echo "  ts-test [args]     generate + corpus tests"
        echo "  ts-parse <file>    generate + print the parse tree"
        echo ""
        echo "full:"
        echo "  publish [mode]     build everything into build/ (mode as configure)"
        echo "  publish-be [mode]  backend half of publish: furstc + libfurst_rt.a"
        echo "  publish-fe         frontend half of publish: furst + furstp"
        echo "  int-test [args]    end-to-end tests against build/ (run publish first)"
        ;;
esac
