#!/bin/sh
# Writes release/loadstone-release.json, the release manifest the Loadstone mod manager reads to
# install a GitHub release. Loadstone's `package` command freezes
# loadstone-packages/hand-of-fate-access.json for this version and hashes the release zip; the
# release notes are the version's CHANGELOG.md section, in English plus one translation per
# language the project manifest is translated into. The result is then checked with
# `loadstone validate`, and any error or warning fails the run.
#
# Run on the Mac after release.ps1 (Windows) has written release/HandOfFateAccess-v<version>.zip
# (the repo folder is shared with the Windows VM). Loadstone is a checkout beside this repo
# (../loadstone, from github.com/bradjrenshaw/loadstone), or wherever LOADSTONE_DIR points; the
# CLI is built there with cargo if it is out of date.
#
# The translated notes are Markdown files named <lang>.md (de.md, pt-BR.md, ...) in the notes
# folder, by default release/notes-v<version>/. Every language the manifest's description has,
# other than en, needs one.
set -eu

usage() {
    cat <<'EOF'
Usage: ./package-loadstone.sh [--version X.Y.Z] [--zip FILE] [--notes-dir DIR] [--out FILE]
  --version    Release version (default: <Version> in Directory.Build.props)
  --zip        The release zip (default: release/HandOfFateAccess-v<version>.zip); its file
               name must be HandOfFateAccess-v<version>.zip, the GitHub asset name
  --notes-dir  Folder of translated release notes, <lang>.md each
               (default: release/notes-v<version>)
  --out        Where to write the release manifest (default: release/loadstone-release.json)
Environment: LOADSTONE_DIR, the Loadstone checkout (default: ../loadstone beside this repo)
EOF
}

repo="$(cd "$(dirname "$0")" && pwd)"
loadstone="${LOADSTONE_DIR:-$(dirname "$repo")/loadstone}"
version=""
zip=""
notes_dir=""
out=""
while [ $# -gt 0 ]; do
    case "$1" in
        --version) [ $# -ge 2 ] || { usage >&2; exit 2; }; version="${2#v}"; shift 2 ;;
        --zip) [ $# -ge 2 ] || { usage >&2; exit 2; }; zip="$2"; shift 2 ;;
        --notes-dir) [ $# -ge 2 ] || { usage >&2; exit 2; }; notes_dir="$2"; shift 2 ;;
        --out) [ $# -ge 2 ] || { usage >&2; exit 2; }; out="$2"; shift 2 ;;
        -h|--help) usage; exit 0 ;;
        *) echo "Unknown argument: $1" >&2; usage >&2; exit 2 ;;
    esac
done

if [ -z "$version" ]; then
    version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$repo/Directory.Build.props" | head -1)"
fi
echo "$version" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+$' || {
    echo "Version must be X.Y.Z, got '$version'" >&2
    exit 1
}
zip="${zip:-$repo/release/HandOfFateAccess-v$version.zip}"
notes_dir="${notes_dir:-$repo/release/notes-v$version}"
out="${out:-$repo/release/loadstone-release.json}"
manifest="$repo/loadstone-packages/hand-of-fate-access.json"

[ -f "$loadstone/Cargo.toml" ] || {
    echo "Loadstone checkout not found: $loadstone (clone github.com/bradjrenshaw/loadstone beside this repo or set LOADSTONE_DIR)" >&2
    exit 1
}
[ -f "$zip" ] || { echo "Release zip not found: $zip (run release.ps1 first)" >&2; exit 1; }
# The release manifest names the artifact by its file name, and Loadstone downloads the GitHub
# asset of that name, so the two must agree.
[ "$(basename "$zip")" = "HandOfFateAccess-v$version.zip" ] || {
    echo "The zip must be named HandOfFateAccess-v$version.zip (the release asset name), got $(basename "$zip")" >&2
    exit 1
}

work="$(mktemp -d "${TMPDIR:-/tmp}/hof-loadstone-XXXXXX")"
trap 'rm -rf "$work"' EXIT

# The English notes: the lines under "## <version> - <date>" up to the next "## " heading,
# without the blank lines around them.
awk -v v="$version" '
    index($0, "## " v " ") == 1 || $0 == "## " v { found = 1; next }
    found && /^##[ \t]/ { exit }
    found && NF { while (blank > 0) { print ""; blank-- } started = 1; print; next }
    found && started { blank++ }
' "$repo/CHANGELOG.md" > "$work/notes.en.md"
grep -q '[^[:space:]]' "$work/notes.en.md" || {
    echo "CHANGELOG.md has no non-empty '## $version' section" >&2
    exit 1
}

# Check that the zip carries the mod where the install expects it (entries may use Windows
# backslashes, which Loadstone normalizes), and list the languages the notes must cover.
langs="$(python3 -I - "$zip" "$manifest" <<'PY'
import json, sys, zipfile
zip_path, manifest_path = sys.argv[1:]
names = {n.replace("\\", "/") for n in zipfile.ZipFile(zip_path).namelist()}
if "BepInEx/plugins/HandOfFateAccess.dll" not in names:
    sys.exit(f"{zip_path} has no BepInEx/plugins/HandOfFateAccess.dll")
with open(manifest_path, encoding="utf-8") as f:
    description = json.load(f)["description"]
if isinstance(description, dict):
    print(" ".join(lang for lang in description if lang != "en"))
PY
)"

set -- --notes-file "$work/notes.en.md"
missing=""
for lang in $langs; do
    file="$notes_dir/$lang.md"
    if [ -f "$file" ] && grep -q '[^[:space:]]' "$file"; then
        set -- "$@" --notes-file "$lang=$file"
    else
        missing="$missing $lang"
    fi
done
[ -z "$missing" ] || {
    echo "Missing translated release notes in $notes_dir for:$missing" >&2
    echo "Translate the CHANGELOG.md '## $version' section into each, saved as <lang>.md." >&2
    exit 1
}

(cd "$loadstone" && cargo build -q --release -p loadstone-cli)
cli="$loadstone/target/release/loadstone"
mkdir -p "$(dirname "$out")"
"$cli" package --manifest "$manifest" --scope "$repo/loadstone-packages" \
    --version "v$version" --artifact "$zip" "$@" --out "$out"

"$cli" validate --scope "$repo/loadstone-packages" "$out" | tee "$work/validate.txt"
grep -q ': 0 error(s), 0 warning(s)\.$' "$work/validate.txt" || {
    echo "loadstone validate reported problems in $out; fix them before publishing" >&2
    exit 1
}
