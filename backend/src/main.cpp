#include "backend.h"

#include <iostream>
#include <string>

static void print_usage() {
    std::cerr << "usage: furstc <input.fso> <output> [options]\n";
    std::cerr << "\n";
    std::cerr << "output format determined by extension:\n";
    std::cerr << "  .ll    LLVM IR text\n";
    std::cerr << "  .o     object file\n";
    std::cerr << "  other  linked executable\n";
    std::cerr << "\n";
    std::cerr << "options:\n";
    std::cerr << "  --target <triple>   target triple (default: host)\n";
    std::cerr << "  --link <path>       additional library to link (repeatable)\n";
    std::cerr << "  --manifest <path>   external function manifest (repeatable)\n";
    std::cerr << "  --library           compile as a library: `main` is not the entry point\n";
}

int main(int argc, char** argv) {
    if (argc >= 2 && std::string(argv[1]) == "--version") {
        std::cout << "furstc " << FURST_VERSION << "\n";
        return 0;
    }

    if (argc < 3) {
        print_usage();
        return 1;
    }

    auto fso_path = std::string(argv[1]);
    auto output_path = std::string(argv[2]);
    auto target_triple = std::string{};
    auto link_libs = std::vector<std::string>{};
    auto manifests = std::vector<std::string>{};
    auto output_kind = furst::OutputKind::Executable;

    for (int i = 3; i < argc; i++) {
        auto arg = std::string(argv[i]);
        if (arg == "--target" && i + 1 < argc) {
            target_triple = argv[++i];
        } else if (arg == "--link" && i + 1 < argc) {
            link_libs.emplace_back(argv[++i]);
        } else if (arg == "--manifest" && i + 1 < argc) {
            manifests.emplace_back(argv[++i]);
        } else if (arg == "--library") {
            output_kind = furst::OutputKind::Library;
        }
    }

    auto result = furst::compile(fso_path, {.output_path = output_path,
                                            .target_triple = target_triple,
                                            .output_kind = output_kind,
                                            .link_libs = link_libs,
                                            .manifests = manifests});

    if (!result.success) {
        std::cerr << result.error_message << "\n";
        return 1;
    }

    return 0;
}
