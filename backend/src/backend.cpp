#include "backend.h"
#include "emitter.h"
#include "errors.h"
#include "fso_reader.h"

#include <llvm/ADT/SmallString.h>
#include <llvm/Support/FileSystem.h>
#include <llvm/Support/Program.h>

#include <cstdio>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <optional>

namespace furst {

static CompileResult make_error(const CompileError& err) {
    return CompileResult{
        .success = false,
        .output_path = {},
        .ir = {},
        .error_message = format_error(err),
    };
}

static constexpr auto runtime_lib_name = "libfurst_rt.a";

static Result<std::string, CompileError> find_runtime_lib() {
    auto candidates = std::vector<std::filesystem::path>{};
    auto ec = std::error_code{};
    auto self = std::filesystem::read_symlink("/proc/self/exe", ec);
    if (!ec) {
        candidates.push_back(self.parent_path() / runtime_lib_name);
    }
    candidates.emplace_back(FURST_RT_FALLBACK_PATH);

    auto searched = std::string{};
    for (const auto& candidate : candidates) {
        if (std::filesystem::is_regular_file(candidate, ec)) {
            return candidate.string();
        }
        searched += " " + candidate.string();
    }
    return CompileError(LinkError{
        .detail =
            std::string("runtime library ") + runtime_lib_name + " not found; searched:" + searched,
        .output = {},
    });
}

static std::string read_file(const std::string& path) {
    auto in = std::ifstream(path);
    return {std::istreambuf_iterator<char>(in), std::istreambuf_iterator<char>()};
}

static Result<std::string, CompileError> run_linker(const std::string& obj_path,
                                                    const std::string& exe_path,
                                                    const std::vector<std::string>& link_libs) {
    auto runtime_lib = find_runtime_lib();
    if (runtime_lib.is_error()) {
        return runtime_lib.error();
    }

    auto cc = llvm::sys::findProgramByName("cc");
    if (!cc) {
        return CompileError(LinkError{.detail = "cc not found in PATH", .output = {}});
    }

    auto args = std::vector<llvm::StringRef>{"cc", "-o", exe_path, obj_path};
    args.insert(args.end(), link_libs.begin(), link_libs.end());
    args.emplace_back(runtime_lib.value());

    auto log_path = llvm::SmallString<128>{};
    if (auto ec = llvm::sys::fs::createTemporaryFile("furstc-link", "log", log_path)) {
        return CompileError(
            LinkError{.detail = "cannot create linker log: " + ec.message(), .output = {}});
    }
    auto log = std::optional<llvm::StringRef>{log_path.str()};
    auto exec_error = std::string{};
    auto status = llvm::sys::ExecuteAndWait(*cc, args, std::nullopt, {std::nullopt, log, log}, 0, 0,
                                            &exec_error);
    auto output = read_file(log_path.str().str());
    llvm::sys::fs::remove(log_path);

    if (status < 0) {
        return CompileError(
            LinkError{.detail = "failed to run cc: " + exec_error, .output = output});
    }
    if (status != 0) {
        return CompileError(LinkError{
            .detail = "cc exited with status " + std::to_string(status),
            .output = output,
        });
    }

    return exe_path;
}

CompileResult compile(const std::string& fso_path, const CompileOptions& options) {
    auto read_result = read_fso(fso_path);
    if (read_result.is_error()) {
        return make_error(read_result.error());
    }

    auto emit_result = emit_module(read_result.value(), options.manifests, options.output_kind,
                                   options.target_triple);
    if (emit_result.is_error()) {
        return make_error(emit_result.error());
    }

    auto& emitted = emit_result.value();
    optimize_module(*emitted.module, options.opt_level);
    auto ir = print_ir(*emitted.module);

    if (!options.output_path.empty()) {
        if (options.output_path.ends_with(".ll")) {
            // Write LLVM IR text
            auto out = std::ofstream(options.output_path);
            if (!out.is_open()) {
                return make_error(FileNotFound{.path = options.output_path});
            }
            out << ir;
        } else if (options.output_path.ends_with(".o")) {
            // Emit object file only
            auto obj_result = emit_object(emitted, options.output_path);
            if (obj_result.is_error()) {
                return make_error(obj_result.error());
            }
        } else {
            // Emit object file to temp, then link to executable
            auto tmp_obj = options.output_path + ".tmp.o";

            auto obj_result = emit_object(emitted, tmp_obj);
            if (obj_result.is_error()) {
                std::remove(tmp_obj.c_str());
                return make_error(obj_result.error());
            }

            auto link_result = run_linker(tmp_obj, options.output_path, options.link_libs);
            std::remove(tmp_obj.c_str());

            if (link_result.is_error()) {
                return make_error(link_result.error());
            }
        }
    }

    return CompileResult{
        .success = true,
        .output_path = options.output_path,
        .ir = std::move(ir),
        .error_message = {},
    };
}

} // namespace furst
