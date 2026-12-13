#!/usr/bin/env bash
set -euo pipefail

version="$1"
case "$(uname -m)" in
    x86_64)  arch=x64;   loader=/lib64/ld-linux-x86-64.so.2 ;;
    aarch64) arch=arm64; loader=/lib/ld-linux-aarch64.so.1 ;;
    *)       echo "unsupported architecture: $(uname -m)" >&2; exit 1 ;;
esac

name="furst-${version}-linux-${arch}"
stage="dist/${name}"
rm -rf dist
mkdir -p "${stage}/lib"
install -m 755 build/furst build/furstp build/furstc "${stage}/"
install -m 644 build/libfurst_rt.a "${stage}/"

system_libs='^(ld-linux.*|libc|libm|libdl|librt|libpthread|libresolv|libutil)\.so'
nix_loader="$(patchelf --print-interpreter build/furstc)"
"${nix_loader}" --list build/furstc |
    awk '$2 == "=>" && $3 ~ /^\// { print $1, $3 }' |
    while read -r soname path; do
        if [[ ! "${soname}" =~ ${system_libs} ]]; then
            install -m 644 "${path}" "${stage}/lib/${soname}"
        fi
    done

patchelf --set-interpreter "${loader}" --set-rpath '$ORIGIN/lib' "${stage}/furstc"
for lib in "${stage}"/lib/*; do
    patchelf --set-rpath '$ORIGIN' "${lib}"
done

tar -C dist -czf "dist/${name}.tar.gz" "${name}"
rm -rf "${stage}"
echo "archive=dist/${name}.tar.gz" >> "${GITHUB_OUTPUT:-/dev/stdout}"
