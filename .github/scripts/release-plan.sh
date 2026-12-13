#!/usr/bin/env bash
set -euo pipefail

event="$1"
version="$(tr -d '[:space:]' < VERSION)"
tag="v${version}"

band() {
    local version="${1#v}" major minor
    major="${version%%.*}"
    minor="${version#*.}"
    minor="${minor%%.*}"
    echo $(( major * 100000 + minor / 10 ))
}

tag_exists=false
if git rev-parse -q --verify "refs/tags/${tag}" >/dev/null; then tag_exists=true; fi

ref="${GITHUB_SHA}"
if [[ "${tag_exists}" == true ]]; then ref="$(git rev-list -n 1 "${tag}")"; fi

skip=false
if [[ "${event}" == push && "${tag_exists}" == true ]]; then skip=true; fi

publish=true
if [[ "${event}" == pull_request || "${skip}" == true ]]; then publish=false; fi

last_full="$(gh release list --exclude-pre-releases --limit 100 --json tagName --jq '.[].tagName' | grep -vx "${tag}" | head -n 1 || true)"
previous="$(git tag -l 'v*' --sort=-v:refname | grep -vx "${tag}" | head -n 1 || true)"

existing="$(gh release view "${tag}" --json isPrerelease --jq .isPrerelease 2>/dev/null || true)"
if [[ -n "${existing}" ]]; then
    prerelease="${existing}"
elif [[ -z "${last_full}" ]] || (( $(band "${version}") > $(band "${last_full}") )); then
    prerelease=false
else
    prerelease=true
fi

since="${previous}"
if [[ "${prerelease}" == false ]]; then since="${last_full}"; fi

{
    echo "version=${version}"
    echo "tag=${tag}"
    echo "ref=${ref}"
    echo "skip=${skip}"
    echo "publish=${publish}"
    echo "prerelease=${prerelease}"
    echo "since=${since}"
} | tee -a "${GITHUB_OUTPUT:-/dev/null}"
