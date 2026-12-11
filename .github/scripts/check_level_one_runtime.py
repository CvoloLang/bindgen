"""Evaluate the actual jobs in a Cvolo interoperability workflow run."""

import json
import sys

NATIVE_CASES = (
    "compiler-abi", "compiler-delegate-parameter",
    "generated-persistent-callback", "generated-output-buffer",
    "generated-sources", "generated-static-archive",
    "stb_image", "sqlite-core", "zlib", "zlib-core", "zlib-static",
    "libpng-core", "libpng-image", "libcurl-core", "libcurl-native",
    "libcurl-namespace", "glfw-opengl-33", "vulkan", "vulkan-device",
    "vulkan-buffer", "vulkan-commands", "vulkan-images", "vulkan-renderpass",
)

# These must pass before calling the native MVP ready for regular use.
# They are not expected-failure tests, even on the pinned alpha SDK.
RELEASE_BLOCKERS = (
    "generated-package", "generated-variadic", "compiler-recursive-types",
    "compiler-variadic-promotions", "sqlite", "libcurl-http",
)

ADDITIONAL_CASES = (
    "compiler-native-owner", "compiler-slice-input", "generated-owned-slots",
    "miniaudio", "glfw-opengl-45",
)


def evaluate(jobs):
    results = {}
    for job in jobs:
        results.setdefault(job["name"], []).append(job["conclusion"])

    def report(title, cases):
        print(f"### {title}")
        print()
        print("| Job | Conclusion |")
        print("| --- | --- |")
        success = True
        for name in cases:
            conclusions = results.get(name, [])
            if not conclusions:
                conclusion = "missing"
            elif len(conclusions) != 1:
                conclusion = "duplicate"
            else:
                conclusion = conclusions[0] or "incomplete"
            print(f"| {name} | {conclusion} |")
            success = success and conclusion == "success"
        print()
        return success

    native = report("Required native runtime coverage", NATIVE_CASES)
    blockers = report("Required release blocker probes", RELEASE_BLOCKERS)
    report("Additional coverage (not part of the Level 1 runtime gate)", ADDITIONAL_CASES)
    print(f"Native runtime subset: {'PASS' if native else 'FAIL'}")
    print()
    print(f"Level 1 runtime release gate: {'PASS' if native and blockers else 'FAIL'}")
    return native and blockers


if __name__ == "__main__":
    with open(sys.argv[1], encoding="utf-8") as source:
        jobs = [json.loads(line) for line in source if line.strip()]
    sys.exit(0 if evaluate(jobs) else 1)
