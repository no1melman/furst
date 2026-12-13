# Release process

Decisions from the 2026-12-13 discussion, implemented by `.github/workflows/release.yml`.

## Decided

1. **Trigger.** A push to `main` that changes `VERSION` publishes `v<VERSION>`, unless that tag already exists. A manual `workflow_dispatch` covers re-runs and emergencies.
   - **Canaries.** Every bump is published. It is a full release when its tens band is higher than the last full release's (`floor(minor/10)`, major counted first); otherwise it is a GitHub pre-release, never marked latest. Crossing a band counts, not landing on a multiple of 10, since one merge can tick several tasks (0.97 to 0.103 releases 0.103 as full). The first ever release is full.
2. **Gate.** No release without a full build and test run: the release calls `ci.yml` via `workflow_call`, at the commit being released, before packaging.
3. **Tag and version.** Tag `v<VERSION>`; `VERSION` is the only source. The manual trigger on an existing tag rebuilds that tag's commit and replaces the release's assets, keeping its pre-release flag.
4. **Artifacts.** One archive per platform with its dependencies bundled: `furst-<version>-linux-<arch>.tar.gz`, holding `furst`, `furstp`, `furstc`, `libfurst_rt.a` and `lib/`.
5. **Platforms.** Linux (x64, then arm64) with the BCL and framework working first; then the Windows epic; then macOS, Apple Silicon only. macOS goes before Windows only if it is smaller by a large margin.
   - **Toolchain.** A system `cc` and `ar` are required for now, documented in the release notes.
   - **Portability.** Floor is glibc 2.38 (Ubuntu 24.04+). `furstc` keeps its Nix build; packaging resets its ELF interpreter to the standard path and bundles every non-glibc shared library under `lib/` with an `$ORIGIN` rpath. `furst` and `furstp` are published with the official .NET SDK, since the Nix SDK patches Nix store paths into the single-file host, and with `InvariantGlobalization`, so they need no system `libicu`. Nothing is lost: the frontend's only culture-sensitive calls already pass the invariant culture.
6. **Release notes.** The `EPICS.md` tasks ticked since the previous tag (previous full release, for a full release), the requirements, then GitHub's generated notes over the same range.
7. **Pre-releases.** No nightlies; canaries per 1.
8. **Provenance.** `SHA256SUMS` attached to each release, plus GitHub build provenance attestations (`gh attestation verify <archive> -R no1melman/furst`). Only the publishing job gets `contents: write`, `id-token: write` and `attestations: write`.

## Follow-ups

- **linux-arm64.** `furst new` and the integration test helper write `arch: x86_64` into `furst.yaml`, so an arm64 build cross-compiles to x86 and fails to link. `targets` is optional and defaults to the host. Once fixed, add `ubuntu-24.04-arm` to the release `ci` runners and `package` matrix.
- **Epics.** Windows port; macOS port (`runtime/src/darwin/io.c` flag and errno translation, `os: linux` in `furst new`, `osx-arm64` RID, Xcode CLT for `cc`, Gatekeeper: notarise or document `xattr`); self-contained toolchain (bundled `lld` + musl, statically linked Furst programs).
