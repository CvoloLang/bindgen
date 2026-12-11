#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 2 ]]; then
    echo "Usage: bash run.sh <cvolo-bindgen> <Cvolo>" >&2
    exit 2
fi

bindgen="$(realpath "$(command -v "$1")")"
cvolo="$(realpath "$(command -v "$2")")"
fixture="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

mkdir -p "$work/objects" "$work/app/native libs"
clang -std=c11 -Wall -Wextra -Werror -c "$fixture/native.c" -o "$work/objects/native.o"
clang -std=c11 -Wall -Wextra -Werror -c "$fixture/support.c" -o "$work/objects/support.o"
archive="$work/app/native libs/libarchive_fixture.a"
ar rcs "$archive" "$work/objects/native.o" "$work/objects/support.o"

clang -std=c11 -Wall -Wextra -Werror "$fixture/baseline.c" "$archive" -o "$work/native-baseline"
"$work/native-baseline"
rm -r "$work/objects"

"$bindgen" generate "$fixture/native.h" --api c --namespace ArchiveFixture --strip-prefix archive_ --library archive_fixture --library-linux "./native libs/libarchive_fixture.a" --target x86_64-unknown-linux-gnu --out "$work/bindings"
cp "$work/bindings/"*.cvl "$work/app/"
cp "$fixture/Main.cvl" "$work/app/"

cd "$work/app"
"$cvolo" build "$work/app" --configuration Release
"$work/app/bin/Release/app"

# The executable must run without the archive or loose object files.
mv "$archive" "$work/libarchive_fixture.a"
"$work/app/bin/Release/app"
echo "Static archive quick start passed."
