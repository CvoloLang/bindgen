# Cvolo.Bindgen

Experimental native API binding generator for the Cvolo programming language.
It converts C headers and Khronos XML registries into Cvolo library projects (OpenGL and an experimental Vulkan bootstrap profile).

## Requirements

- .NET 10 SDK
- Clang on PATH for C header generation (or specify `--clang`)
- The Cvolo SDK to compile generated bindings

## Build

```sh
dotnet restore Cvolo.Bindgen.slnx
dotnet build Cvolo.Bindgen.slnx -c Release
```

## Install the CLI from a local build

Bindgen can be packed as a .NET tool. Until a release package is published, build and install it from the repository using a local package source:

```sh
dotnet pack src/Cvolo.Bindgen -c Release --output artifacts/packages -p:PackageVersion=0.0.0-local
dotnet tool install Cvolo.Bindgen --tool-path artifacts/tools --add-source artifacts/packages --version 0.0.0-local
./artifacts/tools/cvolo-bindgen --help
```

On Windows, invoke `artifacts/tools/cvolo-bindgen.exe`. The tool requires the .NET 10 runtime and, for C headers, Clang. The Cvolo SDK is required to compile the generated bindings, not to install the tool. The local version above is not a published release version. CI packs a separate test version, installs it from a local-only NuGet source and exercises C header generation through the installed executable.

## Quick start: build and call a native library

The Linux x64 quick start uses the same two-object C library and Cvolo consumer as the static archive interoperability test. Install the CLI as described above and make the pinned Cvolo 0.0.21-alpha SDK, Clang, Bash and `ar` available.

Run from the repository root, substituting the path to your SDK executable (or its command on PATH):

```sh
bash tests/fixtures/interop/StaticArchive/run.sh ./artifacts/tools/cvolo-bindgen /path/to/Cvolo
```

The script creates a temporary workspace, builds the C sources into a static archive, runs the native C baseline, then uses the installed Bindgen executable to generate bindings from the original header. The consumer invokes a C function, passes a Cvolo callback and reads and writes a native global. It runs twice, including after removal of the archive from the link-time directory. Exit status zero and `Static archive quick start passed.` indicate success; the temporary workspace is cleaned on exit.

The small example sources are in [StaticArchive](tests/fixtures/interop/StaticArchive). To reproduce the same steps manually with your own library, build the native archive with your C toolchain, generate bindings using its header and a library path relative to the consuming executable project, then add the generated sources to that project. The generation command in the example is equivalent to:

```sh
cvolo-bindgen generate native.h --api c --namespace ArchiveFixture \
    --strip-prefix archive_ --library archive_fixture \
    --library-linux "./native libs/libarchive_fixture.a" \
    --target x86_64-unknown-linux-gnu --out bindings
```

Here the archive must be placed at `app/native libs/libarchive_fixture.a`, and the generated `.cvl` files and consumer `Main.cvl` are placed in `app/`. Build with `Cvolo build app --configuration Release`, then run `app/bin/Release/app`. The script automates these exact steps and also checks the native baseline. Source-level consumption is currently the verified route; the separate-project reference probe remains enabled and fails in the pinned SDK. This example does not imply that separate Cvolo package consumption works.

## Usage

Generate bindings from a C header:

```sh
dotnet run --project src/Cvolo.Bindgen -- generate path/to/library.h --api c --namespace Library --library library --out Generated/Library
```

Generate OpenGL 4.6 core bindings from the Khronos registry:

```sh
dotnet run --project src/Cvolo.Bindgen -- generate path/to/gl.xml --api opengl --version 4.6 --profile core --namespace OpenGL --out Generated/OpenGL
```

Generate the explicit Vulkan 1.0 bootstrap subset for Linux x64:

```sh
dotnet run --project src/Cvolo.Bindgen -- generate path/to/vk.xml --api vulkan --profile bootstrap --version 1.0 --target x86_64-unknown-linux-gnu --out Generated/Vulkan
```

This subset imports six Vulkan loader exports for instance discovery, creation, destruction and procedure lookup. Vulkan type names retain their Vk prefix, while function names omit vk. Dispatchable handles are opaque pointers; handle output parameters and nested pointers use pointer-sized slots. Use the default allocator (null). Use `--profile device` to additionally generate six exported commands for queue-family discovery, logical device creation/destruction, queue lookup, device procedure lookup and waiting idle. Use `--profile buffer` to additionally generate buffer creation, memory requirements and properties, allocation, binding, mapping and cleanup. The Linux x64 default header ABI represents VkBuffer and VkDeviceMemory as opaque pointers. Use `--profile commands` to additionally generate command pool and buffer management, fill, pipeline barrier, queue submit and queue wait operations. The runtime test verifies device-written bytes using a transfer-to-host memory dependency. Use `--profile images` to additionally generate image and image view creation, memory binding, color clear and image-to-buffer copy. This profile includes the raw VkClearColorValue union and sample-count flag enum. Use `--profile renderpass` for shader modules, render passes, framebuffers and render pass recording. The interoperability fixture compiles a GLSL vertex shader into SPIR-V, creates and destroys its shader module, then clears a color attachment in a render pass and verifies the readback pixel. These profiles are not complete Vulkan 1.0 bindings and do not provide instance/device dispatch tables.

Inspect the binding model without writing generated files:

```sh
dotnet run --project src/Cvolo.Bindgen -- inspect path/to/library.h --api c --json
```

For available options:

```sh
dotnet run --project src/Cvolo.Bindgen -- generate --help
dotnet run --project src/Cvolo.Bindgen -- inspect --help
```

Use `--target` to specify a Clang target triple, `--clang-args` for semicolon-separated Clang arguments, and `--strip-prefix` to override native name prefix removal. Use `--extensions` to select OpenGL extensions and `--refpages` to supply a local OpenGL reference pages checkout.

## Generation pipeline

`BindingPipeline.RunAsync` is the top-level orchestrator. The source registry selects Clang or Khronos, the pipeline selects symbols and validates the native model and semantic contract, and the emission preparation lowers callbacks and resolves collision-safe names once. The native emitter and high-level stage use the same `PreparedBinding`.

```mermaid
flowchart TD
    Source["C headers / Khronos XML"] --> Frontend["BindingSourceRegistry / frontend"]
    Frontend --> Selection["NativeSymbolSelection (optional)"]
    Selection --> Profile["Resolve profile / enrich documentation"]
    Profile --> ModelStages["Registered model stages (optional)"]
    ModelStages --> Validation["ABI and model validation"]
    Validation --> Contract["NativeApiContract.Validate (optional)"]
    Contract --> Prepare["CvoloPackageEmitter.Prepare: PreparedBinding"]
    Prepare --> Native["EmitNativePackage: ABI + thin wrappers"]
    Native --> HighLevel["HighLevelApiStage.Append (optional)"]
    Prepare --> HighLevel
    HighLevel --> OutputStages["Registered output stages (optional)"]
    OutputStages --> Write["OutputPackage.WriteTo (only without errors)"]
```

The `HighLevel` module contains independent components rather than a partial monolithic emitter:

```mermaid
flowchart TD
    Stage["HighLevelApiStage"] --> Names["HighLevelNames: shared name reservations"]
    Names --> Slots["OwnershipSlotEmitter"]
    Slots --> Bytes["BorrowedByteEmitter"]
    Bytes --> Typed["TypedHandleEmitter"]
    Typed --> Read["CStringInputAdapter.Read"]
    Read --> Planner["TypedAdapterPlanner.Build"]
    Planner --> Resolve["OpaqueHandleResolver"]
    Planner --> Emit["Emit typed signatures / handle types"]
    Emit --> Strings["CStringInputAdapter.Emit (per selected function)"]
    Strings --> Release["TypedReleaseEmitter"]
    Slots -. "allocated release names" .-> Release
    Release --> TypedBytes["TypedBorrowedByteEmitter"]
    Bytes -. "allocated copy helper" .-> TypedBytes
    TypedBytes --> Methods["HandleMethodEmitter (optional)"]
    Emit -. "allocated typed adapter signatures" .-> Methods
    Methods --> Result["Optional generated files"]
```

The diagrams show sequential orchestration, not parallel execution. High-level steps implement the internal `IHighLevelStep` interface and are registered in the explicit ordered list in `HighLevelApiStage`; each owns its applicability check. A fresh `HighLevelContext` carries names and release slots for each generation. The slot step must precede typed handles because typed releases consume its allocated names. Contract-driven slot and byte emission is conditional; typed adapters require `--typed-handles`. The string and release emitters write into the same typed-handles file because private handle fields have file-level visibility in the pinned SDK. The planner selects supported signatures without emitting text; the emitters own source generation. Shared name allocation preserves deterministic collision handling. The high-level stage is skipped on errors or with `--no-wrappers`. It does not change native imports, the inspection model or ABI layout. All files are collected into one output package before writing. These are semantic adapters, not yet a complete safe high-level library. The module remains in the Core assembly, with no new project dependencies.

### Registering pipeline extensions

Applications embedding Core can implement `IBindingModelStage` (after symbol selection/profile resolution, before documentation and ABI/layout validation) and `IBindingOutputStage` (after native and optional high-level emission, before writing). For example, with application-defined `MyModelStage` and `MyOutputStage`:

```csharp
var extensions = new BindingPipelineExtensions()
    .WithModelStage(new MyModelStage())
    .WithOutputStage(new MyOutputStage());

var pipeline = new BindingPipeline(sources, profiles, new CvoloPackageEmitter(), extensions);
```

The original three-argument constructor remains valid. Registrations are immutable and run in registration order within each phase. Extensions are trusted in-process components, not dynamically loaded plugins. Model stages must preserve the selected symbol scope and consistent native ABI metadata; output stages receive the prepared model and resolved profile and append uniquely named files to the existing package. They must not mutate the emitted model or independently write files. Custom output stages also run during inspection when there are no errors, so they must not perform external side effects. Output stages run even when `--no-wrappers` is selected; the built-in high-level stage still respects that option. An error prevents later extension steps and package writing. Required validation and output ownership checks remain part of the fixed pipeline. No DI container, reflection discovery or general-purpose dependency graph is required.

## Generated output

The output contains a `.cvlproj` library project and `.cvl` files for types, constants, native declarations, metadata, wrappers, and a loader when applicable. Native symbol names are preserved. Use `--emit-model-json` to include the normalized binding model.

C header bindings use native library imports. All extern function imports are internal in the `.Native` namespace, including `--no-wrappers` and variadic functions, because Cvolo rejects public extern functions (CVL1033). Variadic functions retain their native signatures without forwarding wrappers: arbitrary variadic arguments cannot be forwarded by the generator. Raw imports can be consumed from source in the same package; they are not a public cross-package API. Explicitly selected native types (`--symbols` or contract symbols) are public type roots, even if no fixed function signature references them. Their reachable named dependencies are also public where representable; opaque record pointer lowering remains unchanged. This permits selecting callback types used only through variadic APIs such as `curl_write_callback` without relying on unrelated function declarations to expose the callback. Nonvariadic public unsafe forwarding wrappers remain available in the default mode. Callers remain responsible for C variadic argument promotions and target ABI compatibility. CVLX2012 warns on variadic native imports even with `--no-wrappers`: the pinned alpha does not reliably promote narrow integer arguments or float to double. Pass explicitly promoted values using the target C ABI (for example `(int)smallByte` and `(double)single` on Linux x64); do not promote the fixed parameters. No change to the native variadic signature is made. Optional `--library-win`, `--library-linux`, and `--library-mac` paths are relative to the consuming executable project. Use an explicit directory component, for example `--library-linux ./native/libexample.a`, for a local asset. The pinned SDK interprets a path without directory separators as a system library name and forwards `-l<name>`; it does not treat a bare archive filename as a local file. Bindgen preserves the supplied path, leaving file selection and actual linking to the SDK. The existing generated-sources runtime test links a local `.o`, and upstream tests use Linux `.so` files. The independent `generated-static-archive` job builds a two-object `.a` archive, executes a native C baseline, removes the loose objects, and compiles the generated sources against the archive at a relative path containing spaces. It checks function calls, a native callback, a live global defined in the second archive member, and reruns the executable after removing the archive from its original path. Both `generated-static-archive` and `zlib-static` passed on Linux x64 in workflow run 48649821130. Windows `.lib` and macOS `.a` static linking are covered separately by the Native platform linking workflow using the same two-object fixture, target-specific LibraryImport paths, the v0.0.21-alpha release archives and the published SHA256SUMS. The Windows x64 static archive and shared-library jobs passed in workflow run 48652989249. The matrix also includes native Linux ARM64 (`ubuntu-24.04-arm`, `aarch64-unknown-linux-gnu`) static and shared-library jobs with the matching SDK archive; both check the generated executable's ELF machine type. Both Linux ARM64 jobs passed in workflow run 48653635489, including the expanded scalar/pointer shared-library test. The macOS ARM64 static archive job also passed in that run. All six static/shared jobs for Windows x64, Linux ARM64 and macOS ARM64 passed in [workflow run 48731492890](https://github.com/CvoloLang/bindgen/actions/runs/48731492890), including macOS ARM64 dynamic linking. The same workflow also tests shared-library linking in independent jobs: a Windows DLL is exported through a module definition file and linked via its generated import `.lib`, macOS uses a `.dylib` with an `@loader_path` install name, and Linux uses a `.so` with an explicit SONAME and a controlled `LD_LIBRARY_PATH` pointing to the deployed library. The original header is used for strict binding generation. Each job runs a native C baseline, checks the generated executable's PE import table, Mach-O dependencies or ELF NEEDED entries, deploys the runtime library next to the executable, removes the original link-time directory and executes the application. The fixture tests scalar functions, signed 64-bit results, caller-owned scalar storage through pointers and native callbacks, including library-owned state accessed through functions. This is not a new aggregate-by-value ABI profile; that verifier remains restricted to Linux x64. Imported DLL data symbols and general runtime loader bindings are not covered. Shared-library runtime support is established only when the corresponding job passes. OpenGL bindings require a procedure address resolver and an appropriate current context. OpenGL `--target` selects a bounded scalar ABI table for conventional Linux x86/x64/ARM/AArch64, Windows x86/x64/ARM64 and macOS x64/ARM64 triples; other triples are rejected rather than using generator-host widths. Without a target, supported host process platform defaults are used. Windows uses LLP64 on 64-bit targets; Linux/macOS use LP64 on supported 64-bit targets. GLhandleARB is a native pointer on Apple and uint elsewhere, as defined by the upstream header. These are source-generation data model defaults, not compiler ABI verification. Khronos registry generation rejects `--clang-args` and `--preview-layout`; the latter requires native C header measurements. Vulkan remains restricted to its existing verified Linux x64 subset.

## Native link plan

Use `generate` with `--emit-native-link-plan` to include an optional `native-link-plan.json` alongside the generated sources:

```sh
bindgen generate example.h --api c --namespace Example --target x86_64-unknown-linux-gnu \
    --library example --library-linux ./native/libexample.a --emit-native-link-plan --out bindings
```

The native emitter and the separate `NativeLinkPlanStage` share a resolved library import. The plan records the actual binding target (when known), the logical library name, and the input for each of Windows, Linux and macOS. Each platform input has a `kind` of `file` (an explicit path containing a directory separator, relative to the consuming executable project unless absolute) or `search` (the SDK's library search name). When no platform override is supplied the logical library name is used. The plan deliberately does not infer static versus import `.lib`, runtime library names, dependency graphs or ABI compatibility from file extensions. It describes import choices, not a multi-target build or verified package manifest. It does not resolve files against the generator host, download/build/copy binaries, or modify the generated project. A model without functions or foreign globals produces an empty imports list. Profiles with custom native loader/support emission are rejected for this option, rather than emitting an incomplete plan.

The stage implements the existing output-stage contract, runs before registered custom output extensions, and adds its optional file to the existing ownership-managed output package. No new input configuration file is required; generation without the flag is unchanged. The zlib-static interoperability job additionally checks the emitted plan against the actual Linux link input before compiling the generated sources. A future native artifact pipeline can consume the plan to prepare the selected link inputs without parsing Cvolo source.

## Level 1 MVP scope and release gate

Level 1 is the native binding generator, not a C/C++ transpiler, native package manager or automatic safe API generator. Its deliverable is a reproducible native Cvolo source binding for the supported target/compiler subset, consumable with a native library built by an external toolchain. Optional semantic adapters are not required for this milestone.

The release gate is:

- The main build and all generator regression tests pass on the pinned toolchain. Strict generation rejects unverified ABI; partial generation explicitly reports omitted declarations and cannot silently satisfy an explicitly selected missing symbol.
- The pinned upstream generation fixtures pass. A documented representative runtime suite passes using unmodified C headers and native implementations: SQLite core, zlib shared/static, libpng image, stb_image, libcurl core, GLFW/OpenGL 3.3 and the existing Vulkan profiles. These tests cover specific exercised APIs, not complete support for every library.
- Direct static/shared linking passes on the claimed platforms and architectures. Static and shared linking are verified for Linux x64, Linux ARM64, Windows x64 and macOS ARM64 by the documented fixtures; other target ABI combinations are not implied by a successful scalar linking test.
- A small reproducible example shows how to build or obtain a native library externally, generate its bindings, place its link/runtime inputs, compile and execute a Cvolo consumer. The optional native link plan describes the linker inputs; automatic binary acquisition, compilation, dependency resolution and package deployment are outside the required Level 1 release.
- Unsupported layouts, variadic promotions, recursive callbacks/records, aggregate transport, full-library and separate-package compiler limitations remain explicit. Known SDK-specific failing probes stay in the interoperability workflow; they must not be marked successful or hidden to obtain a green release. A failing SDK probe is not a generator defect by itself, but an unverified API cannot be claimed as supported.

The interoperability workflow ends with [Level 1 runtime release gate](.github/scripts/check_level_one_runtime.py). It reads the latest job conclusions for the current workflow run and reports 23 required native runtime cases, six additional required release-blocker probes and five supplementary cases. A missing, duplicate, skipped, cancelled, incomplete or failed required case fails the gate. The native runtime subset is reported separately; its success alone does not establish release readiness.

The six required release-blocker probes are `generated-package`, `generated-variadic`, `compiler-recursive-types`, `compiler-variadic-promotions`, `sqlite` and `libcurl-http`. Separate-project consumption, representative variadic calls, recursive C types, full SQLite compilation and an HTTP callback are required for a usable Level 1 MVP. The five supplementary cases (`compiler-native-owner`, `compiler-slice-input`, `generated-owned-slots`, `miniaudio`, `glfw-opengl-45`) remain enabled and retain their real conclusions; they do not expand the claimed Level 1 support boundary. Failures are not suppressed in the overall interoperability workflow.

The runtime gate is only one part of the release decision. CI (including installed CLI packaging), Upstream bindings and Native platform linking must also pass for the release candidate. The supported compiler version, targets and source-vs-package consumption limitations must be documented with the release. No package is published automatically by the gate.


### Development compiler compatibility

The separate [Cvolo architecture interoperability workflow](.github/workflows/architecture-interop.yml) builds the Linux x64 compiler from the exact source revision [edc69543](https://github.com/IgorShaposhnikov/Cvolo/commit/edc69543ff566b90a410c5eee7f04ba613c2cddd) of `develop/0.0.21-architecture`, using .NET 11. NativeAOT publishing is selectable via manual workflow dispatch. It runs selected interoperability cases through the same reusable workflow, including generated and handwritten variadic calls, recursive types, source and separate-project consumption, SQLite and libcurl HTTP. The compiler is built once and distributed as a temporary workflow artifact; no released SDK files are replaced.

For source compatibility with the architecture compiler, `--sequential-layout` adds `[SequentialLayout]` to concrete generated native structs (including nested structs and pointer pointees). It does not mark unions or opaque declarations, change ABI admission, or enable packed/explicit storage. It is opt-in because the released SDK does not define that attribute, and it cannot be combined with `--preview-layout`. Runtime compatibility of this output must still be tested.

The first [NativeAOT architecture run](https://github.com/CvoloLang/bindgen/actions/runs/48734710186) failed with reflection-based JSON serialization disabled, including handwritten compiler cases. The default architecture run now uses an untrimmed, self-contained managed build of the same revision to distinguish compiler semantics from NativeAOT packaging defects, and enables sequential layout for direct generator invocations. The installed CLI static archive example needs no struct layout attribute and is unchanged. A managed success is diagnostic evidence only; it cannot establish NativeAOT or release compatibility. The NativeAOT mode remains independently selectable.

The [first managed architecture run](https://github.com/CvoloLang/bindgen/actions/runs/48735702530) passed seven of ten cases: delegate parameters, recursive types, full SQLite, SQLite core, the static archive example, generated source consumption and libcurl HTTP. The independent variadic compiler probe returned mask 3, and the generated variadic probe returned mask 19 (sbyte, float and the mixed byte/float call). Separate project consumption failed with CVLP3023 (precompiled struct layout metadata does not match the package API). The new `compiler-package-layout` probe compares plain and alias-backed sequential structs through source and project-reference builds without any Bindgen or C input. It isolates package layout identity without changing generated aliases or bypassing the package validator. In [run 48736711787](https://github.com/CvoloLang/bindgen/actions/runs/48736711787), both source controls and the primitive-field package passed; the alias-field package failed with CVLP3023. This reproduces the package defect independently of Bindgen. The architecture workflow now covers all 29 required runtime cases, the independent package layout probe, and supplementary miniaudio and OpenGL 4.5 cases (32 total). Its upstream handwritten C ABI fixture is selected from the exact architecture revision; the release workflow retains its original fixture revision. The wider run is required to evaluate migration, not to declare the development compiler released.

This is a compatibility probe, not the Level 1 release gate. Its results must not be mixed with those of the pinned 0.0.21-alpha binary. In particular, the new compiler source has an explicit native ABI plan and updated native aggregate fixtures using `[SequentialLayout]`; Bindgen's existing layout restrictions are not relaxed until the new compiler's runtime behavior is verified. The scalar variadic conversion plan at this revision still handles only bool and char explicitly. A new source revision must be selected deliberately in the compatibility workflow rather than fetched from a moving branch at runtime.

## Tests

Run all xUnit tests (including real-Clang regression tests; Clang must be on PATH):

```sh
dotnet test Cvolo.Bindgen.slnx -c Release
```

New Clang regression inputs live in `tests/fixtures/clang/<feature>/` as standalone headers, with a brief feature comment. The test project copies these fixtures to its output directory; xUnit tests locate them relative to `AppContext.BaseDirectory` and assert the generated model and output.

The C conversion suite runs real Clang and checks both the normalized model and the generated Cvolo signatures. Grouped data-pointer declarators such as `int (*rows[2])[3]` retain the distinction between outer arrays of pointers and inner pointed-to arrays, including multidimensional outer arrays, pointee const qualification and pointer indirection. Recursively grouped data declarators such as `int (*(*table)[2])[3]` also preserve the intermediate array and pointer layers, including immediate pointee qualification and function return types. Array parameter decay remains determined by Clang. This is source-generation coverage, not a claim that every nested array-pointer spelling compiles in the pinned SDK. Its standalone fixtures cover scalar types across target ABIs, pointer depth, array parameter decay, typedef chains, aggregate fields, callback declarations, linkage, variadic functions, and strict/partial rejection of unsupported by-value layouts. These are conversion tests, not a replacement for the separate runtime interoperability checks.

Record-level C packing and explicit alignment are retained in the binding model but lowered to opaque records for Cvolo 0.0.21-alpha. The compiler does not implement `[Packed]` or `[Align]` layout semantics; emitting those attributes would not establish compatible field offsets. Pointer uses remain available, while embedding such records by value propagates opacity and unverified by-value calls are rejected or omitted in partial mode.

### Native record storage measurements

Use `inspect header.h --api c --measure-layout --json` to collect target C record sizes, alignments and named field offsets, widths and natural alignments without enabling INC 11.9. With `generate`, combine `--measure-layout` with `--emit-model-json` to retain these facts in the diagnostic model. The generated Cvolo sources are unchanged; ordinary records remain ordinary and packed/aligned or otherwise unsupported records remain opaque. The measurement-only path can retain facts for complete nameable records with measurable physical fields even when the default emitter treats their layout as opaque (including record-wide packing, alignment and numeric pragma packing). Complete named struct/union tags with bitfields can additionally retain `NativeBitLayout`: measured record size/alignment in bytes and physical field offsets in bits, paired with AST bit widths by declaration order. Unnamed and zero-width fields are retained, ordinary member widths are null. The records remain opaque, and no storage-unit allocation, bit order, accessor or Cvolo ABI support is inferred. Nameable opaque C structs with a final incomplete array member (including resolved array typedefs) can retain `NativeFlexibleLayout`: Clang-measured `sizeof` header, record alignment, member name and offset, element size and natural alignment, all in bytes. The member offset can be smaller than the header size due to trailing padding; packed placement may not match natural element alignment. GNU zero-length arrays are not treated as flexible array members. No allocation length, element count, accessors or Cvolo layout compatibility is inferred. Opaque anonymous-member byte layouts and general field-specific byte layouts remain unsupported. No Cvolo storage or by-value calling compatibility is inferred from the evidence. C headers only; explicit included-header selection is not yet supported. When both flags are supplied, the existing preview policy takes precedence.

### Experimental INC 11.9 layout source preview

`--preview-layout` opts into the proposed Cvolo 0.0.21 INC 11.9 v0.6.0 F1/F2 syntax for C headers: `[Layout]`, `[Layout(Pack = 1)]`, `[Layout(Align = 16)]` and combined named arguments. Ordinary records also receive the sequential directive to preserve C declaration order. Use `--allow-partial` if unsupported native by-value calls must be omitted.

This produces **unverified source for review**, not a verified SDK-compatible native package (CVLX2011). Do not compile or execute preview bindings against the pinned alpha. The flag does not establish compiler support or Clang/Cvolo storage agreement, and does not enable custom aggregate transport by value. Default generation retains the opaque fallback. In preview mode, complete nameable records also retain Clang-measured native size, alignment and field sizes/offsets in the model's `NativeLayout` property (including pragma-packed records when measurable). Preview selection matches sequential placement against Clang-measured offsets, sizes and natural field type alignments. It emits an equivalent effective `Pack`, `Align` and exact `Size` for custom layouts, including measurable numeric pragma packing. This is not necessarily the original pragma argument and is not proof of Cvolo storage compatibility. When sequential placement cannot match, ordinary structs can use `[Layout(LayoutKind.Explicit, ...)]` and `[FieldOffset(N)]` using measured nonoverlapping offsets. This can represent the storage effect of field-specific packing/alignment on nameable structs, without emitting unapproved field-level layout attributes. Anonymous record types reachable through named fields (including array elements and pointer targets) are measured with native Clang `__typeof__` designators. C11 anonymous members use Clang's simple record layout dump for physical field offsets and anonymous aggregate sizes, cross-checked with constant expressions for named fields through the enclosing root's promoted names. Unmatched or ambiguous identities remain opaque; field-specific union attributes, bitfields and flexible or zero-length arrays (including through typedef chains) are still unsupported. Unsupported inline array typedefs remain in the native model but are not emitted as fixed arrays or pointer aliases. Pointers to them lower to void*; independent supported records remain measurable. Named and unnamed C bitfields retain their declared types and evaluated bit widths (including zero-width alignment barriers) in physical declaration order in the diagnostic model. Unnamed bitfields have an empty native name and are not anonymous aggregate members; missing widths remain unknown. Bit offsets and flexible array storage facts are available with explicit `--measure-layout` for supported records; storage-unit allocation and generated bitfield accessors are not inferred. F3 field directives and F4 native transport are separate proposed capability gates, not enabled by this preview. The source preview requires complete measurements for exposed records. The preview also checks measured field byte widths against the mapped Cvolo scalar, pointer, enum, alias, array and nested record representations. Missing or incompatible widths make the record and by-value embeddings opaque; pointer-only uses remain available. This is a necessary source-level check, not actual compiler alignment or storage proof. Actual SDK layout proof remains separate work.

Preview output includes `layout-checks.cvl.txt`, a standalone verification program using the emitted types' final qualified names, `sizeof<T>()`, `alignof<T>()` and `offsetof<T>(Field)`. It is deliberately not a `.cvl` library source. With an SDK implementing INC 11.9, copy the generated `.cvl` files into a separate executable project and copy this file there as `Main.cvl`. Compile and run on the same target and ABI configuration used by Clang. A nonzero exit status indicates a mismatch or missing check coverage (no measurable records or no pointer width); a zero status confirms only the listed aggregate layout checks, not omitted types, field-type semantics or native call transport. The program reports the first mismatch and the number of checked/omitted records. Generation itself never marks a package as SDK-verified.

### Upstream integration checks

The Upstream bindings workflow downloads pinned revisions of GLFW, stb_image, miniaudio, zlib, libcurl, libpng and the Khronos OpenGL and Vulkan registries into the runner's temporary directory. It checks generation independently for each library. Miniaudio currently uses partial generation; the other inputs use strict mode. These checks do not compile or execute the generated Cvolo bindings.

The zlib generation check uses both unmodified headers (`zlib.h` and `zconf.h`) from zlib 1.3.1 at commit `51b7f2abdade71cd9bb0e7a373ef2610ec6f9daf`, targeting Linux x64 in strict mode. It requires the buffer, streaming, gzip and checksum functions, the original stream/header record declarations and fields, allocator and inflate-back callbacks, referenced included pointer typedefs and numeric constants. Function-like initialization macros are not treated as native symbols; the real `deflateInit_` and `inflateInit_` imports remain available. This generation check is separate from the `zlib`, `zlib-core` and `zlib-static` interoperability jobs. All three build the pinned upstream implementation, run an independent native C baseline and execute the same generated-binding Cvolo smoke test: compress nine bytes, reject an undersized output buffer, decompress, compare all bytes and check CRC-32 and Adler-32. `zlib` compiles the full generated source package; `zlib-core` uses explicit symbol selection from the same full header so unrelated SDK limitations can be distinguished from the exercised ABI. The `zlib-static` job builds zlib with `./configure --static`, generates the same full binding package in strict mode and passes an explicit local `./libz.a` path through LibraryImport. The native C baseline also links the exact archive by path. Both executables are checked for the absence of an ELF NEEDED entry for libz.so; the Cvolo executable must also run after the archive is moved out of the consuming project. This tests static zlib linkage, not a fully static executable or support for every zlib API. No new generator-specific linking mechanism is introduced. None of these jobs uses partial generation or handwritten zlib declarations. These jobs do not establish streaming record layout or callback execution support; results must pass before claiming executable interop. In the initial pinned SDK run, both C baselines passed; `zlib-core` compiled the generated sources but failed linking aliased malloc/free imports (undefined `malloc.1` and `free.2`). The fixture now uses a separate native test object solely to allocate/free caller buffers, not to wrap zlib. The full package remains enabled and failed with CVL1033 for the public variadic gzprintf import and CVL1001 for several scalar wrappers. The full zlib package subsequently compiled and passed the existing smoke test after the emitter changed extern function visibility to internal. This does not verify calls to every generated function or remove the general scalar-wrapper SDK limitation.

For C SDKs split across headers, `--include-headers "types.h;api.h"` selects additional declaration files already included in the input's Clang translation unit. Paths are absolute or relative to the entry header's directory; duplicate paths are coalesced. Missing files and headers not entered in Clang's preprocessor trace are errors. Macro-only headers may be selected. This does not add preprocessor includes, recursively scan directories or import unrelated system functions. Declarations share one model and retain the existing type dependency and ABI checks; `--symbols` can further narrow the result. With this option, numeric/string macros from selected files are candidates based on Clang's active -dD definition trace and matching final -dM replacements. Unselected macros may be dependencies but are not exported; inactive, undefined and overwritten definitions are excluded. Macro locations identify the source file, not a verified line. The textual trace cannot fully reconstruct pragma push_macro/pop_macro restoration when replacement text is identical; macro provenance is not an exact audit of those cases. Without the option, legacy entry-header macro selection is unchanged. C++ and `--preview-layout` combinations are not supported by this option yet.

The libcurl check consumes the unmodified `include/curl/curl.h` with its sibling headers from curl 8.12.1, commit `57495c64871d18905a0941db9196ef90bafe9a29`. It attempts strict generation for Linux x64 and requires the global, share, MIME, list, version and escaping APIs, allocator/I/O callbacks and variadic share option signature. The original case retains entry-header-only declaration selection. A second strict `libcurl-multi-header` case opts in to `easy.h;multi.h;curlver.h` and requires the easy and multi APIs, their callbacks, enums and structs, variadic flags and correct source header paths. It also checks that the original case does not include those functions and neither case imports unrelated system functions. It also requires version constants from the macro-only curlver.h. Other sibling headers and their macros are not automatically selected. These are generation targets, not executable interop or complete libcurl coverage.

The libpng check uses the unmodified `png.h`, `pngconf.h` and upstream `scripts/pnglibconf.h.prebuilt` (copied as `pnglibconf.h`) from libpng 1.6.48, commit `ea127968204cc5d10f3fc9250c306b9e8cbd9b80`. The default prebuilt configuration is selected explicitly; Linux x64 strict generation imports both configuration headers. It checks conventional and simplified image I/O, custom I/O/error/memory callbacks, pointer typedefs and macro provenance. The public image record must retain its fields, private png_struct/png_info records must remain opaque, and system functions must not be imported. This is source generation against one configuration, not proof of native record layout, callback execution or other libpng build configurations.

### Cvolo interoperability checks

The `generated-variadic` case generates an internal variadic import from a standalone C header and compares its execution with an independent native C baseline using the same implementation and `va_arg`. It checks zero extra arguments, signed integers, caller-owned pointers, double values, mixed integer/pointer/FP arguments (including LP64 C long), and both explicitly and implicitly promoted sbyte, float, ushort and byte arguments, including the mixed byte/float call. Exit codes 1–7 identify fixed or explicitly promoted failures; implicit failures are accumulated as 64 plus a mask (1=sbyte, 2=float, 4=ushort, 8=byte, 16=mixed byte/float), so one failed conversion cannot hide the others. No handwritten Cvolo import or fixed-arity C shim replaces the variadic function. This is a Linux x64 runtime probe, not a guarantee of other target ABIs or cross-package variadic visibility. Runtime support is only established if the job passes. The initial generated test passed explicit promotions but failed the mixed implicit-promotion case (exit 7). The independent `compiler-variadic-promotions` job imports the same C fixture directly, without Bindgen, checks explicit promotions first and reports separate implicit promotion failure bits for sbyte (1), float (2), ushort (4) and byte (8); exit 16 means explicit promotion failed. In [workflow run 48731493117](https://github.com/CvoloLang/bindgen/actions/runs/48731493117), the independent probe returned mask 3: implicit sbyte and float failed, while explicit promotions and the tested ushort and byte values passed. Both jobs require a zero exit status. In the referenced compiler source, the variadic call emitter extends bool and char but lacks the other narrow integer and float conversions. This is a compiler call-site capability, not a header translation problem.

The `libcurl-core` scenario builds pinned curl 8.12.1 without TLS, generates a strict selected API from installed upstream headers (including `easy.h` and `curlver.h`), and runs independent C and Cvolo URL escaping/unescaping tests. It checks native initialization, the version prefix, returned bytes and length, native allocation release, and handle/global cleanup without network access. It is not proof of HTTP, TLS, callbacks, variadic calls, or full-package interoperability; the job must pass before claiming runtime support. The initial C baseline and strict generation passed, but the wrapped Cvolo case failed with CVL1001 and CVL4084. A separate `libcurl-native` case runs the same assertions against raw imports generated with `--no-wrappers`, preserving the wrapped case to distinguish SDK resolution and wrapper failures from ABI failures. A third `libcurl-namespace` case keeps wrappers and all original runtime assertions but generates the namespace `LibCurl` instead of `Curl`. It tests whether a generated declaration derived from the C typedef `CURL` interferes with qualified namespace lookup in the pinned SDK. The namespace variant passed on the pinned SDK, while the original emitted `alias Curl = void;` alongside `namespace Curl;` and failed qualified lookup. The shared name allocator reserves the configured namespace segments and the `Native` child name, using existing collision suffixes without changing native import names. The optional high-level helper allocator reserves those names as well, preventing nominal handle types or adapter functions from shadowing qualified namespace references. The original wrapped job subsequently passed with namespace `Curl`. The raw job independently failed with CVL1033 because this SDK rejects public extern functions. The emitter now keeps all extern function imports internal; the raw job subsequently passed with same-package access. This does not establish cross-package variadic calls or actual variadic transport. On compiler failure, the libcurl jobs print the actual generated Cvolo files for diagnosis. The `libcurl-http` case uses the same pinned library and selects the easy transfer API, option enum and write callback. A loopback-only Python server returns a fixed payload to both the native C baseline and Cvolo executable in separate runs. The clients configure URL, proxy bypass, timeout, HTTP error handling, callback and caller-owned userdata via the real variadic `curl_easy_setopt` import, then verify all response bytes across callback chunks and the final byte count. Both clients have bounded execution times. No external HTTP service, TLS or handwritten libcurl shim is used. HTTP runtime support remains unverified until this job passes.

The `libpng-core` case builds pinned libpng 1.6.48 and verifies version and signature recognition through generated bindings. The separate `libpng-image` case attempts strict generation and runtime decoding of a deterministic one-pixel RGBA PNG using the simplified memory API, with an independent native C baseline. It checks dimensions and all four output bytes and releases the image state. This is not full-package or general record-layout verification; the image case passed against Cvolo 0.0.21-alpha after using a typed null pointer in the record initializer.

The Cvolo interoperability workflow uses the pinned Linux x64 Cvolo compiler release 0.0.21-alpha. It verifies the compiler's own native ABI fixture and builds and runs an executable consuming generated bindings to a small C fixture both as direct source files and through a project reference. The stb_image scenario additionally compiles the complete generated binding and the pinned native implementation, then verifies metadata, pixel decoding and native buffer release using a one-pixel image. This is separate from the upstream generation checks and does not establish that every upstream library compiles.

The graphics interoperability scenarios build the pinned GLFW revision, generate separate GLFW and OpenGL 3.3 or 4.5 Core bindings and check a hidden software-rendered context and framebuffer pixel under Xvfb. The independent 3.3 and 4.5 jobs distinguish the baseline API from newer features such as debug callbacks. OpenGL 4.6 generation is checked separately.

The Vulkan interoperability scenarios compile generated bindings against the native Vulkan loader and Mesa Lavapipe, with native C layout assertions and a baseline executable. They exercise instance, device, buffer memory and command submission. The command scenario checks memory written by a Vulkan command rather than a host write. The image scenario creates an optimal-tiled image and image view, performs layout transitions and a color clear, copies the image to a readback buffer and checks the RGBA pixel.

## Current limitations

- The Clang frontend uses AST JSON via the Clang executable; general C++ bindings are not supported.
- Vulkan supports only the explicit Linux x64 bootstrap, device, buffer, commands, images and renderpass profiles (1.0, no extensions). Other non-dispatchable handles, custom allocation callbacks, remaining device commands, extension selection and dispatch tables are not implemented.
- By-value structs and raw unions are admitted only for the verified Cvolo 0.0.21-alpha Linux x64 ABI subset: naturally aligned, recursively checked fields (supported integer primitives, ordinary C float/double, compiler-resolved integer-backed enums, restricted native C callback fields, ordinary scalar/void pointers, pointers to declared opaque records and their supported field typedef chains, plus named nested structs/unions composed of supported fields and one-dimensional fixed arrays of supported integer, floating-point, enum, native callback or named struct elements), with Clang-confirmed size, alignment and field offsets. Each nested record and its containing field are checked recursively, including alias identity, size and alignment. Only actual parameter/result records are subject to the transport size restriction: a 12-byte embedded record may be part of a supported 24-byte outer record. Unnameable, packed, incomplete/zero-length arrays, multidimensional arrays and pointer-element arrays remain excluded. For floating-point fields, Clang checks actual float/double type compatibility as well as natural storage. For a single eightbyte, INTEGER must dominate SSE through at least one supported integer-class member (including nested fields). Pure SSE aggregates up to 8 bytes and all 9..16-byte aggregates remain excluded. Naturally aligned supported aggregates larger than 16 bytes use the existing MEMORY path, including ordinary floating-point-only records. Runtime cases cover a mixed 8-byte record and a 24-byte double record, preserving caller values. Array element size/alignment and total extent are checked independently; overflow beyond the SDK's int-sized layout is rejected. The aggregate probe uses balanced conjunctions so larger nested layouts do not exhaust the JSON AST depth limit. Enum fields retain their nominal type and use the Clang-resolved compatible integer storage for layout checks; default and short-enum modes are covered by generation tests. The compatible integer type, size, alignment and offsets are checked before admission. A runtime case checks signed and unsigned enum fields and preservation of caller storage with default enum widths. Runtime cases also exercise scalar arrays and arrays of nested records by value. The runtime fixture covers small and large nested records, including preservation of caller storage. The generated-sources and generated-package fixtures also exercise a by-value typedef-field record with signed results and unchanged caller storage. The runtime fixture also checks pointer-only and large pointer-bearing records by value, including null, returned address identity and unchanged caller storage. Pointer size and natural alignment are checked with Clang. Nested pointers, pointer-to-array fields and non-opaque named pointees remain outside the data-pointer subset. Named and materialized inline native C callback fields are admitted only with fixed prototypes, supported primitive scalar/primitive-pointer positions and Clang-confirmed function-pointer type compatibility, width and alignment. Typedef chains and fixed callback arrays use the same verification. Unsupported conventions, variadic/unspecified prototypes and aggregate-valued callback signatures remain excluded; the independent callback validator still applies. The runtime fixture passes a callback-bearing record to C, invokes the original callback in C and returns a replacement callback without mutating the caller's record. These extensions do not change the separate record-global admission rules. Only INTEGER-class records of 1, 2, 4 or 8 bytes and supported MEMORY-class records larger than 16 bytes are admitted by this verifier; other targets, explicit calling conventions and other aggregate shapes remain fail-closed. Raw union storage uses the maximum member extent rounded to maximum member alignment, with every member offset checked against zero. Small INTEGER-class unions use the same verification as structs; nested union storage is checked recursively. Direct large union arguments/results are excluded because the pinned SDK rejects their ordinary Cvolo forwarding signatures with CVL4116/CVL4117 (observed in generated-sources). Pure SSE small unions and split-register unions remain rejected. Bitfields and custom layout are excluded. Generation tests retain direct large-union and typedef rejection cases; runtime cases exercise a small mixed union by value and explicit native pointer access to a large union containing a record. No by-value signature is rewritten as a pointer. Foreign union globals are still excluded.
- Included scalar typedefs use Clang-resolved native types. Referenced ordinary pointer typedefs to supported primitives are materialized from Clang's type nodes, retaining their referenced alias name and the resolved pointer graph (including hidden pointee const qualifiers). Intermediate typedefs are expanded, not imported unless separately referenced. Unrelated included declarations are not imported. Referenced pointers to named external struct/union tags already marked opaque are also materialized, using Clang's record identity rather than importing any fields. Single pointers map to void*, nested pointers to nint*. A complete definition in an included header is not sufficient evidence to emit or pass the record by value. Referenced included callbacks with ordinary scalar/address signatures are imported as native delegates from Clang's function type nodes. Direct callback typedef aliases retain their referenced delegate identity; function-type typedefs alone are not emitted as pointers. Prototype, variadic and effective calling convention facts feed the shared callback ABI validator, including rejection of unverified aggregate values. Referenced external array typedefs of supported scalar/address elements also retain their Clang-reported dimensions, including nested arrays and pointers to arrays. Inline storage is never replaced with a pointer; incomplete and zero-length array aliases use the existing opaque-storage rules, and enclosing pointers retain their array target in the native model. Array qualification is retained where consumed by an enclosing pointer, and parameter decay is taken from Clang. Nested included callable signatures now retain named delegate dependencies in direct parameter and result positions; anonymous nested callbacks retain their inline signatures for the existing delegate lowering step. Each callable retains its own convention and prototype/variadic facts. The shared validator checks nested signatures and removes unsupported named dependencies in partial mode. Included callable arrays retain inline extents and named callback element identity; anonymous callback elements use the existing inline delegate lowering. Pointers to such arrays preserve their referenced array typedef, including its generated delegate identity; unaliased grouped pointers to callable arrays remain unsupported. Invalid callable element signatures use the shared validator and partial dependency removal. Inline external record elements, conflicting/anonymous external tags and general attributed/other qualified typedefs remain outside this subset; existing opaque pointer fallbacks remain unchanged. Records embedding unverified external aggregates remain opaque. Unknown by-value types are errors.
- Callbacks passing or returning unverified aggregates by value are rejected in strict mode. Partial generation omits unsupported callbacks and transitively dependent declarations, including pointer uses, with explicit warnings. Callback aggregate ABI verification is not yet implemented.
- Native layouts, enum storage types, callbacks, macros, and platform-specific ABI require further validation. Review generated bindings before use. `--allow-partial` permits skipping certain unsupported ABI signatures.
- Generated code must be validated against the current Cvolo SDK.
- Regeneration tracks owned files and their SHA-256 hashes in `.cvolo-bindgen-manifest.json`. Unchanged stale files are removed; modified or conflicting unowned files cause an error before writing. Legacy output without a manifest can be adopted only when existing files match the newly generated contents. Otherwise use a fresh directory.
- Native libraries and upstream registry/header files are not bundled.

### C numeric macro expressions

Object-like C macros may start with a parenthesized expression; function-like macros still require an immediately adjacent `(` and are not emitted. Supported integer expressions and aliases are evaluated by Clang in bounded batches with the original target and compiler arguments. The model retains the source expression and a separate evaluated value and integer type. Failed expressions are omitted with diagnostics rather than folded using arbitrary-precision arithmetic. Single integer literals also use Clang's native type and value, including target-dependent C long and radix/range-based type selection. Generated integer initializers use mapped Cvolo suffixes (U/L/UL), preserve exact direct hexadecimal digits where possible, normalize octal to decimal, and spell signed minima without an out-of-range positive literal. In particular a small unsuffixed hexadecimal C macro is now int, not uint. Finite C float/double expressions and aliases are also evaluated by Clang. Binary32/binary64 values are read through compile-time integer bit-casts and formatted as round-trippable decimal Cvolo literals (including negative zero). Decimal exponents, hexadecimal floating literals and arithmetic are supported within the existing object-expression filter. Long double, nonfinite values and unsupported floating representations are skipped with diagnostics. Numeric token classification chooses the initial probe only. A failed integer probe can retry as float/double (including casts from integer literals and through known typedefs); a failed floating probe can retry as a strict C integer constant expression (including explicit casts of floating literals to integer and sizeof of floating expressions). The latter rejects Clang's GNU constant-folding recovery to avoid accepting undefined out-of-range conversions. Floating comparisons that require that extension remain unsupported. Failed probes produce one final diagnostic only if neither result category can be verified. This is source generation, not SDK runtime proof. Ordinary C character constants (including escape sequences) are evaluated as integer expressions, not char or future nchar. Clang supplies their target-dependent values, including the signedness of high-byte character constants. Multi-character constants, wide character prefixes and invalid escapes are rejected. Narrow C string macros are evaluated using Clang's string initializer AST, including adjacent literal concatenation, aliases and supported escapes. The resulting bytes must decode as strict UTF-8 without embedded NUL or unsupported control characters; wide strings and pointer expressions are rejected. The generated string is a text convenience constant, not the original native array/pointer or proof of SDK string storage compatibility. Original macro spelling remains in Value; EvaluatedValue contains the normalized quoted text literal. Integer expressions may use sizeof and _Alignof, casts to supported signed/unsigned integer types and enumerator references. Type and enumerator identifiers must be known from the declaration model or native typedef metadata. Clang determines native sizeof result types, cast widths and values; a size macro is not proof of Cvolo layout compatibility. Incomplete types, GNU sizeof(void), runtime expressions and unknown names are rejected. Plain char and _Bool cast results, size queries involving string literal operands, and general function-like macro support remain outside this subset. Object macros from included headers and compiler predefined object macros can participate as dependencies, but only macros selected from the input header are exported or individually diagnosed. Defined INT8_C/UINT8_C through INT64_C/UINT64_C and INTMAX_C/UINTMAX_C constructor families (including common internal __ spellings) are allowed in object macro expressions; Clang performs the actual expansion and token pasting. Other function-like invocations and unresolved/context-sensitive dependencies remain unsupported. Integer comparisons (`==`, `!=`, `<=`, `>=`) and conditional (`?:`) object macro expressions are also admitted to the Clang integer probe, including target-dependent conditions and the usual C arithmetic conversions between branches. Standalone assignment tokens remain excluded. Invalid expressions are omitted with diagnostics; the C++ and Khronos expression filters and evaluation are unchanged.

### Isolated compiler interoperability probes

The pinned Cvolo alpha can compile generated simple native callbacks and the Vulkan subset, but the full miniaudio and OpenGL 4.5 builds have failed on recursive record/delegate name resolution (CVL4123/CVL4135) and delegate-valued procedure parameters (CVL4040/CVL4039), respectively. The generated-project case has also failed during SDK reflection-based JSON serialization. The interoperability matrix includes independent, handwritten `compiler-delegate-parameter` and `compiler-recursive-types` cases under `tests/fixtures/interop/compiler/` to test the relevant compiler behavior without the generator or a large upstream library. The delegate probe checks a real native call with two argument slots; the recursive probe checks declaration resolution and record initialization, not native layout. They must compile and run successfully, not assert or suppress the alpha diagnostics. The existing full-library and package cases remain enabled. Declaration-cycle warnings (CVLX2003) include the actual native dependency path, for example `visit_proc -> visitor_node -> visit_proc`, rather than just the repeated type. Self-referential record pointers continue to be supported without that warning. The emitted signatures and record storage are not changed to break cycles. These probes are hypotheses about the isolated compiler failures until the matrix results are available; no callback type is erased to work around them.

OpenGL registry parsing preserves immediate-pointee const qualifiers independently at each pointer layer, including return types. These native qualifiers are retained in BindingModel; current Cvolo pointer spelling and nested-pointer lowering are unchanged. Top-level const on a parameter pointer itself is not modeled.

C11 declarations with an unspecified parameter list (`int f()`, as distinct from `int f(void)`) and corresponding function-pointer types retain `HasPrototype = false` in the native model. They are rejected in strict mode and omitted with their dependent declarations in partial mode, rather than inventing a zero-argument ABI. When a complete prototype of the same C function is present in the input header, it is preferred over a non-prototype redeclaration. C++ empty parameter lists retain their zero-argument meaning. General K&R definition and C++ overload support are not introduced by this change.

### Native globals

The C frontend imports ordinary external scalar objects (including resolved scalar typedefs) as public foreign globals in the generated `.Native` namespace. A top-level C const becomes a read-only `global`; other supported scalar objects become `global var`. They refer to live native storage using the original symbol via ImportName, not copied initializers or macro constants. Repeated declarations are deduplicated; an extern redeclaration of a static C object or function retains internal linkage and is not imported. The supported subset also includes ordinary pointers and function pointers. Pointee const is retained in the model separately from the global object's own const; the current pointer spelling does not enforce pointee const. Existing named callback types are reused, and inline function pointers are lowered to named delegates. Callback ABI validation and partial dependency removal apply to globals as well. Fixed one-dimensional arrays of resolved primitive elements (including a typedef of the complete array) are imported as inline `T[N]` storage, never as pointer slots. C const element arrays are emitted read-only. Incomplete, zero-sized, multidimensional, unresolved-element, pointer-element and oversized arrays (more than int.MaxValue / 8 elements), pointer-to-array declarators, unverified aggregates, unresolved storage types, TLS, volatile/atomic objects and custom/weak/visibility-attributed symbols remain omitted with explicit warnings, including in strict mode (previously all native objects were ignored). It does not prove symbol availability in the linked library or add C++ global imports. The generated-source interoperability fixture reads a native const, checks a mutable C counter in both directions, updates a native pointer slot and registers a callback through a native global. The fixture also compares scalar array storage sizes and tests native reads/writes in both directions, including adjacent elements. An incomplete declaration followed by a complete array declaration can be imported from the latter; the earlier incomplete declaration may still generate an omission warning. Global pointer lifetime and callback lifetime remain the caller's responsibility.

### SQLite interoperability

The upstream and interoperability matrices include SQLite 3.46.1 (official amalgamation archive, SHA-256 pinned). Generation consumes the full unmodified sqlite3.h in strict mode, with an explicit Linux x64 target and sqlite3_ prefix. The upstream check requires the core open/prepare/bind/step/read/finalize/close/version API. The interoperability case compiles the same archive's sqlite3.c into a native shared library, runs an independent C baseline, then compiles all generated Cvolo sources and executes the corresponding parameterized in-memory SQL query (40 + 2 = 42). No handwritten binding subset, skipped compiler errors or partial generation are used. This is a test of the general C frontend; it does not establish support for virtual tables, VFS, custom SQL callbacks or all SQLite API functionality. Until the workflows pass, SQLite is a coverage target rather than a verified supported package.

### Text macro emission and alpha SDK diagnostics

The pinned Cvolo 0.0.21-alpha rejects string global initializers (CVL2405); its global constant evaluator does not accept string literal expressions. Bindgen emits resolved text macros as parameterless public functions returning the literal, for example `public string SqliteVersion() { return "3.46.1"; }`. This changes the source API for text macros from a global value to a function call. It preserves the text and native model, does not expose mutable string storage, and leaves numeric constants as globals. The generated-source runtime fixture checks concatenated, aliased, empty and escaped text via the returned byte representation.

All thin native forwarding functions now require an explicit caller-side `unsafe` context, including scalar-only and parameterless functions. A C signature alone cannot establish that the implementation is memory-safe. Previously, scalar wrappers used `[UnsafeBody]`, whose syntax-only scanner in the alpha SDK does not recognize foreign calls and reports CVL1001. The explicit unsafe declaration avoids that attribute without suppressing diagnostics or adding artificial unsafe operations. This is a source-level safety contract change; native imports, calling conventions and argument/result representation are unchanged. Callers of previously scalar-only wrappers must use an appropriate unsafe context. SQLite's full-header generation passes (291 functions in the first upstream run), while compilation also encounters the known recursive delegate/record name resolution limitation. Text accessor generation addresses CVL2405, not those compiler limitations.

Nested C function-pointer return declarators (for example SQLite's `void (*(*xDlSym)(...))(void)`) are parsed by matching the grouped declarators before resolving their callable return types. This preserves nested signatures for typedefs, inline fields, callback arrays, globals and functions returning callbacks. Ambiguous non-C calling conventions on nested qualType spellings remain unsupported. This extends native model and source generation coverage, not proof of SDK support for nested delegate returns.

Foreign structure globals are admitted in the initial Linux x64 SDK storage profile only after Clang checks the object type, field widths and offsets, total size and alignment against the expected natural Cvolo layout. The subset is flat, unqualified integer fields in complete, non-packed structs; const on the global object is preserved. Qualified fields, unions, unsupported field types and unverified targets remain omitted with diagnostics. The storage check is independent of aggregate function transport: a 12-byte struct may be foreign storage even though the current SDK's corresponding by-value function ABI is not admitted. Metadata `abi.global.verified.<name>` records the source-side check, not a completed Cvolo runtime proof. The generated-source fixture checks actual 12-byte structure storage in both directions.

### Selecting a native API surface

For C headers, `--symbols` selects exact native declaration names (case-sensitive, semicolon-separated). Both `generate` and `inspect` support it. Clang still reads the full original header; Bindgen keeps the selected functions, globals, constants and types plus transitive type dependencies, in original declaration order. It does not erase callback types or change signatures to avoid ABI validation. Unknown names are errors, and explicitly requested declarations removed in partial mode are also errors. Selection is recorded in the diagnostic model and generated metadata comments. Without this option generation is unchanged. C++ and Khronos selection are not supported by this option. Source-level diagnostics from parsing the full header can still appear.

For example, a small SQLite port can start with:

```bash
dotnet run --project src/Cvolo.Bindgen -c Release -- generate sqlite3.h \\
    --api c --namespace SQLite --library sqlite3 --library-linux ./libsqlite3.so \\
    --strip-prefix sqlite3_ --target x86_64-unknown-linux-gnu \\
    --symbols 'sqlite3_open;sqlite3_close;sqlite3_prepare_v2;sqlite3_bind_int;sqlite3_step;sqlite3_column_int;sqlite3_finalize;sqlite3_libversion_number;SQLITE_OK;SQLITE_ROW;SQLITE_DONE' \\
    --out Generated/SQLite
```

A separate `sqlite-core` interoperability job runs the same native baseline and Cvolo SQL smoke test with that explicit selection. The full-header `sqlite` job stays enabled, with no selection and no suppressed failures. This is a building block for library-specific Cvolo wrappers, not an ownership or resource-lifetime generator. Higher-level wrappers need explicit contracts for borrowed/owned handles, destruction, error behavior and encoding; these cannot be inferred reliably from C spelling alone.

### Versioned native API contracts

The optional `--contract <path>` replaces the command-line `--symbols` list with a checked-in JSON contract. It works for both `generate` and `inspect` on C headers. Version 1 describes only exact native API selection; no ownership, string marshaling or destructor semantics are inferred or accepted. Unknown properties, duplicate properties, unsupported versions, empty lists and invalid C identifiers fail generation. A requested symbol must exist and survive ABI validation, just as with `--symbols`. Combining the two options is an error. The input header, target and native library remain explicit generation arguments. The diagnostic model records the schema version and normalized symbol selection without recording the contract path.

Example contract:

```json
{
    "version": 1,
    "symbols": ["sqlite3_open", "sqlite3_close", "SQLITE_OK"]
}
```

The real SQLite core integration job uses the checked-in [sqlite-core.json](tests/fixtures/interop/sqlite-core.json) contract (eleven symbols), with the same native baseline and runtime smoke test. Full SQLite generation and the full-header interoperability case are unchanged. This separates a port's intended API surface from the native header and is an initial declarative building block for future semantic wrapper generation, not a high-level wrapper generator yet.

### Ownership contracts (version 2)

Version 2 adds explicit owned pointer returns while retaining exact symbol selection:

```json
{
    "version": 2,
    "symbols": ["create_item", "release_item"],
    "ownedReturns": {
        "create_item": "release_item"
    }
}
```

Both functions must be explicitly selected and retained after ABI validation. The acquisition function must return a mutable, single-level native object pointer; the release function must return void and take exactly one parameter of the same native pointer type. Both require nonvariadic C prototypes. Typedef chains are resolved before comparing pointer identities, so two distinct opaque records cannot match simply because Cvolo lowers both to void*. The contract is recorded as `ownership.return.<native acquisition name>` in model metadata. Version 1 remains selection-only.

This is a signature validation step, not automatic lifetime management: it does not establish the library's actual ownership behavior, nullability, failure handling, thread restrictions or release ordering, and does not emit high-level wrappers. Out-parameter acquisitions, status-returning releases, multi-argument releases and differing pointer types (including generic void* releases for typed pointers) are outside this first subset. Raw generated signatures are unchanged.

### Status-returning ownership contracts (version 3)

Version 3 adds `ownedOutputs` for native int-status functions that write a single owned pointer through a writable `T**` parameter. Every non-null pointer written to the output slot is declared owned, even when acquisition returns an error. A successful acquisition is not a guarantee of a non-null pointer. Output slots are intended to be initialized to null before the call; functions with different output ownership semantics are outside this subset.

```json
{
    "version": 3,
    "symbols": ["sqlite3_open", "sqlite3_close"],
    "ownedOutputs": {
        "sqlite3_open": {
            "parameter": 1,
            "successCode": 0,
            "release": "sqlite3_close",
            "releaseSuccessCode": 0,
            "releaseConsumes": "onSuccess"
        }
    }
}
```

The zero-based parameter index and both signed int success codes are mandatory. The selected release must accept one matching native pointer and return int. The mandatory release consumption policy is `always` (ownership ends regardless of status) or `onSuccess` (ownership ends only when the release returns its success code). Both functions must have nonvariadic C prototypes. The validated fields are retained in model metadata under `ownership.output.<acquisition>.<field>`. Version 3 can also carry version 2 owned returns; versions 1 and 2 remain compatible. No wrappers or resource state transitions are generated yet.

The SQLite core integration contract now describes sqlite3_open/close and sqlite3_prepare_v2/finalize. See the SQLite native API documentation for [open](https://www.sqlite.org/c3ref/open.html), [close](https://www.sqlite.org/c3ref/close.html), [prepare](https://www.sqlite.org/c3ref/prepare.html) and [finalize](https://www.sqlite.org/c3ref/finalize.html). In particular, an unsuccessful open can produce an owned handle, close can fail without consuming the handle, and finalize consumes a statement even on evaluation error. This contract does not describe connection/statement parent lifetime, error messages, text encoding or actual runtime release behavior verification. The existing integration job still tests the raw native API, not a generated owner.

### Owned resource dependencies (version 4)

Version 4 adds `resourceParents`, describing a single owned parent per child acquisition. For example, extend the SQLite ownership contract with:

```json
"resourceParents": {
    "sqlite3_prepare_v2": {
        "acquire": "sqlite3_open",
        "parameter": 0
    }
}
```

The child and parent must both have explicit ownership declarations (owned return or owned output). The zero-based child input parameter must match the parent's native pointer type before Cvolo ABI lowering; distinct opaque types and untyped void pointers cannot establish identity. The input cannot be the child's output slot. Self-dependencies and indirect cycles are rejected. The declared policy is that the parent must remain alive until all owned children have been released, including children acquired on an error if the output is non-null. The model retains the acquisition and parameter under `ownership.parent.<child>.acquire` and `ownership.parent.<child>.parameter`.

The SQLite core integration contract now declares that a prepared statement depends on its connection. Versions 1–3 remain compatible. This metadata does not enforce release order at runtime, count children, or prevent aliasing and does not generate wrappers. Borrowed pointers, invalidation by other operations, multiple parents and alternative acquisition families are not described by this schema.

### Borrowed pointer returns (version 5)

Version 5 adds `borrowedReturns`, for nullable, single-level typed pointers to const native data. They do not transfer ownership to the caller. Each declaration names an owned acquisition, the zero-based owner input parameter, and an explicit map of invalidating functions to their owner argument indices.

```json
"borrowedReturns": {
    "sqlite3_column_text": {
        "owner": "sqlite3_prepare_v2",
        "parameter": 0,
        "invalidatedBy": {
            "sqlite3_step": 0,
            "sqlite3_reset": 0,
            "sqlite3_finalize": 0,
            "sqlite3_column_text": 0,
            "sqlite3_column_int": 0,
            "sqlite3_bind_int": 0
        }
    }
}
```

All named functions must be selected nonvariadic C prototypes and each owner parameter must match the acquired native pointer type before opaque type lowering. The owner's release at argument zero is mandatory. Every listed invocation conservatively invalidates previous borrows of the same resource instance regardless of status, including an unsuccessful release; a new borrow returned by that invocation is not the previous borrow. Duplicate, unknown and conflicting ownership declarations are rejected. Model metadata uses `ownership.borrow.<function>.owner`, `.parameter` and `.invalidatedBy.<function>`.

The SQLite core contract adds column_text and reset to its selected surface. The [SQLite documentation](https://www.sqlite.org/c3ref/column_blob.html) describes invalidation by result conversions, stepping, resetting and finalizing; this contract conservatively also invalidates previous views on other selected column or bind operations on that statement. It does not prove invalidation coverage outside the selected surface, model the required SQLITE_ROW state, ensure thread safety, handle callbacks or external aliases, or generate a safe borrowed view. No memory is freed or copied by this contract. Existing native API generation is unchanged for the same selection; versions 1–4 remain supported.

### Generated owned resource slot helpers

With wrappers enabled, validated owned output contracts also generate `ownership-slots.cvl` for the initial subset of release imports mapped to `int Release(void*)`. No new contract version or runtime JSON dependency is required. The generated `Release<AcquisitionName>Slot(nint* slot)` functions return the native release status and clear the supplied address only when the declared consumption policy says ownership has ended. An empty slot is a no-op returning the declared release success code. Generated helper names use the existing collision resolution convention. Direct owned return contracts additionally generate void slot helpers for release imports mapped to `void Release(void*)`. They clear the address after the native call and skip empty slots. Releases mapped to other types remain contract metadata only.

The slot must be a valid writable pointer-sized storage location, exclusively owned by the caller. These helpers are deliberately unsafe: they do not create owning types, prevent aliases, manage children or enforce borrowed pointer validity. The SQLite core workflow additionally compiles and runs a separate fixture that checks busy close, failing finalize, address clearing and repeated release of empty slots. Contract-free generation and the ordinary native and thin wrapper source files are unchanged.

### Compiler native owner probe

The `compiler-native-owner` interoperability case isolates the Cvolo SDK facilities required for generated owning resource types. It compiles a handwritten, file-private address field with a native acquisition factory and destructor (not a generated wrapper). The native C fixture rejects invalid or duplicate releases and counts acquisition and destruction; the Cvolo fixture checks null acquisition, safe move assignment, by-value parameter transfer and scope cleanup. Two separate negative builds require CVL4138 for use after move and CVL1032 for external initialization of the private address field. These are capability gates, not proof that every lifetime or alias pattern is safe. No generator-side RAII types are enabled by this probe. A fallible native release (such as sqlite3_close) requires additional design and cannot be treated as an infallible destructor.

The `generated-owned-slots` workflow compiles and executes the direct-return helpers against the independent native counter fixture, without relying on compiler-managed destruction. The compiler owner probe runs scope cleanup, move/parameter transfer and negative builds independently; a failed runtime check does not skip the negative checks or turn the job green. SDK 0.0.21-alpha previously compiled the owner probe but returned exit code 5 (the acquisition/destruction counters did not match immediately after by-value transfer). Automatic owning types remain disabled until these guarantees are verified.

### Input buffer contracts (version 6)

Version 6 adds `inputBuffers` for one read-only byte buffer per selected function:

```json
{
  "version": 6,
  "symbols": ["read_bytes"],
  "inputBuffers": {
    "read_bytes": {
      "pointer": 0,
      "length": 1,
      "unit": "bytes",
      "lifetime": "call",
      "empty": "null"
    }
  }
}
```

The zero-based parameter indices must be distinct. The first subset requires a nonvariadic C prototype, a single-level pointer to const char, signed char or unsigned char, and a native signed int byte count, including resolved typedefs. The explicit policy declares that the pointer is not retained after the call and that null with length zero is accepted. No encoding, ownership, allocation or output-buffer semantics are inferred. Version 6 requires at least one input buffer; versions 1–5 remain compatible. Validated metadata uses `buffer.input.<function>.<field>`. With wrappers enabled, `input-buffers.cvl` provides a standalone checked adapter for functions with a directly mapped byte pointer and int length, and a directly mapped int result. Additional direct primitive values and known opaque pointer arguments use the same forwarding rules as output buffers. When a nominal handle is already available, its published accessor is used; otherwise the opaque argument remains raw. The public argument order is data/length followed by remaining arguments in native order. Other pointer, callback and aggregate parameters are not adapted. The generated-output-buffer runtime fixture also exercises standalone input adapters with nominal handles, nonzero scalar arguments, negative native results and a native call counter. It returns `Called` and `Value` separately: invalid arguments skip the native call, and otherwise Value preserves the exact native result. Zero length passes null as declared. Combined input/output contracts are handled by the output-buffer stage instead. Other signatures remain metadata only. The adapter remains unsafe: no slice, encoding, allocation or actual extent validation is provided, and native declarations are unchanged. `--no-wrappers` disables the helper. The SQLite Core contract (now v6) selects `sqlite3_keyword_check`; its runtime fixture checks explicit-length UTF-8 keyword prefixes, nonkeywords, empty input and rejected invalid arguments against SQLite 3.46.1. The pinned source's generated keyword lookup checks length before accessing input, allowing null with length zero. See [SQLite keyword checking](https://www.sqlite.org/c3ref/keyword_check.html) and [the pinned keyword generator](https://github.com/sqlite/sqlite/blob/version-3.46.1/tool/mkkeywordhash.c).

### Output buffer contracts (version 7)

Version 7 adds one caller-owned writable byte buffer per selected function:

```json
{
  "version": 7,
  "symbols": ["fill_bytes"],
  "outputBuffers": {
    "fill_bytes": {
      "pointer": 0,
      "capacity": 1,
      "written": 2,
      "successCode": 0,
      "unit": "bytes",
      "lifetime": "call",
      "empty": "null",
      "writtenOn": "success"
    }
  }
}
```

For a native prototype such as `int fill_bytes(unsigned char *data, int capacity, int *written);`, the indices identify separate parameters. The supported subset requires a mutable single-level byte pointer, signed native int capacity, writable int count pointer, and signed native int status result. Typedef chains are resolved for validation. The author asserts that neither pointer is retained, the implementation never accesses beyond the supplied capacity (including failure), null is accepted for zero capacity, and on the specified success status the count is written and lies between zero and capacity inclusive. The initial value of the count is not an input. On failure the count and buffer contents must not be treated as a valid result; the contract does not promise an unchanged buffer or zero count. The generated metadata uses `buffer.output.<function>.<field>`. Input and output contracts may coexist but must not share parameter indices, including owned output slots. Actual memory aliasing remains the caller's responsibility. Version 7 requires at least one output buffer; previous versions remain accepted. With wrappers enabled, the independent output-buffer step emits `output-buffers.cvl` for functions with direct mapped byte pointer, int capacity, int* count and int result. Additional native primitive arguments and known opaque pointer handles are forwarded in their original native order. When an existing nominal handle is available through `--typed-handles`, the adapter uses its published address accessor; otherwise the known opaque pointer stays raw. A coexisting input buffer with direct byte pointer and int length is exposed as `source` and `length`, checked before calling and normalized to null for zero length. Public adapter parameters are output data/capacity, optional source/length, then remaining parameters in native order. Other raw pointer, callback and aggregate positions remain unsupported by this adapter. For example, `FillBytesBuffer(byte* data, int capacity)` returns a result with `Called`, `Status`, `Valid` and `Written`. Negative capacity and nonempty null pointers skip the native call; zero capacity passes null. The local count starts at -1 to detect a missing successful write. Native status is preserved whenever Called is true; Valid requires the declared success status and a count within capacity, otherwise Written is zero. A failure can still modify the buffer. Other mapped signatures remain metadata only. This is an explicitly unsafe adapter, not a writable slice or allocation API; caller-owned storage must be valid for the declared extent and the native implementation must honor bounds. The original declarations are unchanged. `--no-wrappers` disables the adapter. The `generated-output-buffer` case exercises the adapter against a native fixture including deliberately invalid reported counts.

### Synchronous callback contracts (version 8)

Version 8 adds one explicit call-scoped callback per selected native function:

```json
{
  "version": 8,
  "symbols": ["invoke"],
  "callbacks": {
    "invoke": {
      "callback": 0,
      "userdata": 1,
      "callbackUserdata": 1,
      "lifetime": "call",
      "thread": "caller",
      "callbackNull": "forbidden"
    }
  }
}
```

For `typedef int (*visit_callback)(int value, void *context);` and `int invoke(visit_callback callback, void *context);`, the first two indices refer to the enclosing function and the third to the callback signature. The initial subset requires a named C callback parameter, nonvariadic C signatures, and mutable single-level void pointers at both userdata positions (including resolved context typedefs). The callback must be non-null. The author declares that every invocation runs on the calling thread, passes the supplied context unchanged, and finishes before the enclosing native call returns; neither address is retained. The caller must keep the callback and context valid, respect native nullability of userdata, and not allow exceptions to cross the FFI boundary. Reentrancy and invocation counts are not inferred. Callback and userdata indices cannot overlap buffer or owned-output positions. Version 8 requires at least one callback, and previous versions remain supported. Metadata is stored under `callback.call.<function>.<field>`. No closure allocation, trampolines, registration, cancellation or automatic lifetime enforcement is emitted. This is signature validation and metadata only.

### Persistent callback contracts (version 9)

Version 9 adds a bounded registration-token contract:

```json
{
  "version": 9,
  "symbols": ["subscribe", "unsubscribe"],
  "persistentCallbacks": {
    "subscribe": {
      "callback": 0,
      "userdata": 1,
      "callbackUserdata": 1,
      "unregister": "unsubscribe",
      "unregisterSuccessCode": 0,
      "lifetime": "registration",
      "thread": "registration",
      "callbackNull": "forbidden",
      "registerFailure": "notRetained",
      "unregisterFailure": "retained",
      "quiescence": "onSuccess"
    }
  }
}
```

The first subset requires a registration function with exactly a named C callback and mutable void pointer userdata, returning a mutable pointer to a named native struct or union registration token. Null means registration failed, with no surviving callback or context retention. The distinct selected unregister function accepts exactly the same native token type (before opaque lowering) and returns native int status. The caller keeps both addresses valid from entry to registration until successful unregister, including any calls made during registration or unregister. All callbacks execute on the registration thread and receive the original userdata; registration and unregister must be called on that thread, and unregister must not be invoked reentrantly from the callback. On failure to unregister the token remains valid and registration remains active. On success the token is consumed and all callback invocations have completed with no future invocations possible. These are explicit native-library guarantees, not facts established by C signatures. The initial subset excludes shared unregister functions, overlapping callback/buffer/ownership contracts on the registration pair, replacement setters, tokenless registration, cross-thread dispatch and other lifetime policies. No automatic context storage, safe wrapper or runtime ownership enforcement is emitted. With wrappers enabled, the independent persistent callback slot step emits `persistent-callback-slots.cvl` for registration results and unregister parameters mapped to `void*` with an `int` status. `UnregisterSubscribeSlot(nint* slot)` returns the declared success code without calling native code for an empty slot; otherwise it invokes the real unregister and clears only that slot on success. Failure preserves the token and context lifetime requirement. The helper uses the allocated native name and collision-safe public helper name. It is unsafe and does not free userdata or enforce thread affinity or aliasing. With `--typed-handles`, a compatible opaque registration also emits `SubscribeTyped` returning the existing nominal `SubscriptionHandle`, and `UnregisterSubscribeHandle(refvar SubscriptionHandle handle)` reuses the actual allocated slot helper. With `--handle-methods`, `handle.Unregister()` forwards to that mutable-reference adapter; the raw unregister is not exposed as a read-only receiver method. These handles remain non-owning address values, not proof of exclusivity, and all callback lifetime obligations still apply. Other validated signatures remain metadata only. `--no-wrappers` disables the helper. The `generated-persistent-callback` interop job compares a C baseline and generated Cvolo calls against a native registration fixture, checking failed registration, dispatch before and after failed cancellation, successful cancellation, and repeated empty-slot cancellation. Runtime support is only established when the job passes. Metadata uses `callback.persistent.<function>.<field>`. Previous versions remain accepted; version 9 requires at least one persistent callback.

### Explicit-length borrowed byte copies

With wrappers enabled, a validated borrowed-return contract containing a directly mapped `byte*`, `sbyte*` or `char*` result emits one `borrowed-bytes.cvl` helper per package, using the existing name-collision policy. `TryCopyBorrowedBytes(byte* source, int byteCount, byte* destination, int capacity)` copies exactly the supplied signed 32-bit length, rejects negative lengths, insufficient capacity and nonempty null pointers before writing, and accepts a zero-byte copy. The caller must supply the real source extent, a valid nonoverlapping writable destination, and keep the borrowed source valid for the duration of the call. The helper is unsafe, does not infer lengths or encodings, and does not allocate, decode, append a terminator, or transfer ownership. No new JSON schema is required. Other borrowed types and contract-free generation are unchanged.

The real SQLite Core runtime fixture also checks explicit byte counts, UTF-8 with an embedded NUL, null and empty text, rejection without writes, and independent storage after the statement and database are released. ColumnBytes is added to the selected API and conservatively invalidates older borrows; the fixture obtains the length of an already-TEXT result before obtaining the pointer.

### Optional nominal opaque handles

Use `--typed-handles` on a C header to emit `typed-handles.cvl` alongside the ordinary native and thin public wrappers. The option requires wrappers and does not require a JSON contract. The first subset recognizes direct pointers to declared incomplete records/unions, including pointee typedef chains, in otherwise primitive signatures. It generates a distinct non-owning Cvolo struct per native record, explicit unsafe address conversion functions, and `Typed` adapters. The native import signature remains unchanged: only raw pointers cross the ABI. Existing calls remain available; names use collision-safe allocation. Nested pointer slots, callback and aggregate signatures, untyped void pointers and unknown opaque names remain on the raw API.

For SQLite, a connection can be wrapped with `Sqlite3HandleFromAddress` and a statement with `StmtHandleFromAddress`; `StepTyped` requires a statement handle, while `CloseTyped` requires a database handle. The SQLite Core workflow compiles and runs typed calls and requires a separate wrong-handle program to fail with CVL1078 and the StepTyped argument mismatch message (the pinned SDK reports CVL1078). Handles are copyable, nullable address values, not owners. No destructor, automatic release, alias invalidation, parent lifetime enforcement is generated. All address conversions and typed calls remain unsafe. The feature is opt-in pending compiler verification.

When `--typed-handles` is combined with an existing validated owned-output contract, direct opaque `T**` acquisition slots can also become typed return values. The generated `OpenTyped` and `PrepareV2Typed` functions remove only the explicitly declared output parameter, initialize a local `nint` slot to zero, and return a nominal result struct containing the exact native `Status` and `Handle`. A nonzero handle on failure is preserved; successful null outputs are also preserved. Other primitive pointer arguments (including primitive pointer-to-pointer arguments such as the SQLite SQL tail) are passed unchanged. No undeclared `T**` parameter is assumed to be an output. Pointer typedef slots, non-int return types and other unsupported signatures keep the original API. The helper neither releases resources nor guarantees their lifetime; the caller checks status and address and releases every owned nonzero handle. No new contract version is needed.

### Typed release helpers

With both `--typed-handles` and an existing ownership contract, generated nominal handles also support `Release<AcquisitionName>Handle(refvar Handle handle)`. Call it with an explicit mutable borrow, e.g. `ReleaseOpenHandle(refvar database)` where `database` is declared with `var`. A `ref` argument is read-only and is not accepted by the pinned SDK for this concrete `refvar` parameter. The typed helper passes a local address slot to the corresponding generated raw release helper and writes its resulting address back to the supplied mutable reference. This reuses the actual collision-resolved helper name and release policy: an empty handle is a no-op, fallible releases preserve the address when ownership is not consumed, and unconditional releases clear it even on a non-success status. Void releases are supported for direct-return resources. Native imports, thin wrappers and the existing slot helper API remain unchanged.

These are explicitly unsafe functions and do not turn copyable handles into owning types. Only the passed handle is updated; all copies, dependent resources and borrowed views remain the caller's responsibility. The SQLite Core and generated-owned-slots runtime fixtures check status-dependent and unconditional clearing, respectively. No new contract schema is needed.

### Explicit C string input adapters

Use `--typed-handles --cstring-inputs 'native_function:0;other_function:1'` to declare exact zero-based native parameter positions that accept call-scoped, read-only NUL-terminated UTF-8 strings. No JSON contract is needed for ordinary scalar/handle signatures. An existing owned-output contract can additionally describe an acquisition such as SQLite open. The optional `TypedString` adapter takes Cvolo `string` and calls the already generated typed adapter using the pinned SDK's unsafe `(char*)` conversion. For example, `--cstring-inputs sqlite3_open:0` adds `OpenTypedString(string filename)` alongside `OpenTyped(char* filename)`. Unknown, duplicate, mutable, non-char and unsupported positions are errors rather than silent omissions. Additional unselected raw pointer arguments are not supported in these adapters; SQLite prepare remains raw for text because its tail can reference the input.

This is an explicit declaration of native semantics, not inference or runtime validation. The caller must provide non-null NUL-terminated UTF-8 storage valid for the call; native code must not modify, retain or return aliases to it. Embedded NUL terminates the C string. No allocation, validation, decoding or encoding conversion occurs. The adapter remains unsafe. Tests cover ordinary functions without contracts, typed acquisitions, invalid declarations, native UTF-8 bytes and empty strings, and the real SQLite open path. Raw native output and existing typed signatures are unchanged for the same selection.

### Compiler slice input probe

The independent `compiler-slice-input` interoperability case tests a handwritten candidate for a read-only C buffer adapter: `ref byte[]` is borrowed rather than passed by value, `Length` supplies the native signed int count, and `&values[0]` supplies a byte pointer only when nonempty. The native fixture verifies the exact count and bytes (including embedded NUL and 255), accepts only null for empty, and does not retain the address. The Cvolo caller reuses the allocation across calls and mutates it afterwards. This is a compiler capability gate, not generated slice support or a proof of all lifetime rules. The pinned compiler's own heap array tests distinguish ownership transfer on by-value calls; automatically generating that calling pattern would not preserve the caller's buffer. Slice adapters remain disabled until the borrowed lowering is verified. Any future pointer/count adaptation must explicitly declare the parameter pairing, length unit, empty-buffer policy and call-scoped lifetime; a C pointer's const qualification is not sufficient.

The first `compiler-slice-input` run failed with CVL1078 at `NativeBytes(&values[0], length)` (the pinned SDK reported argument types `(int, int)` instead of `(byte*, int)`). The probe remains enabled and failing until this compiler behavior is resolved; no internal slice-layout casts are introduced into generated code.

### Typed borrowed byte copies

With a validated borrowed-return contract and `--typed-handles`, the independent `TypedBorrowedByteEmitter` step can append `typed-borrowed-bytes.cvl`. It supports byte-sized pointer returns whose declared owner has an emitted nominal handle and whose other parameters are primitive scalars. It consumes the actual allocated public handle-address accessor and byte-copy helper names from earlier steps. It does not read private handle fields from another file, alter the original imports or add a new contract version.

For SQLite the helper is `TryCopyColumnTextBytes(statement, column, byteCount, destination, capacity)`. It rejects invalid copy arguments and zero owner addresses before calling the accessor, rejects a null native result even for zero length, and immediately copies non-null results through the existing byte helper. A non-null empty result succeeds. The caller must supply the real extent of this invocation and keep the owner and source valid; concurrent or reentrant invalidation and overlapping storage are prohibited. The helper does not derive a size, decode UTF-8, allocate storage or enforce lifetime safety. SQLite integration uses an already-TEXT column with a known byte count; it does not generalize that length-before-text ordering to conversions of arbitrary SQL values.

### Optional handle instance methods

Pass `--typed-handles --handle-methods` to append `handle-methods.cvl`. The independent `HandleMethodEmitter` consumes published typed adapter signatures and names rather than re-lowering native calls. Its first subset is an existing typed function with a nominal handle as the first argument, other arguments that are direct primitive scalars, and a scalar or void result. Ordinary methods exclude acquisitions, pointer-return adapters, other pointer/handle arguments, and release functions explicitly declared by the native contract; separate components handle declared acquisitions and releases. For SQLite, `statement.Step()`, `statement.BindInt(1, 40)` and `statement.ColumnInt(0)` forward to their existing typed functions. The original free functions and native ABI are unchanged. Methods use `ref this`; the address is borrowed read-only, but native state can change. They remain unsafe and do not own resources. Without a contract, unknown release functions are not inferred. Known releases use explicit mutable-reference helpers, and can additionally expose the mutable-receiver methods below. Name collisions with the private Address field or the enclosing handle type are resolved per receiver. The option is opt-in while the SDK integration is verified.

### Mutable-receiver release methods

When handle methods and an ownership contract are enabled, `HandleReleaseMethodEmitter` adds methods to the same extension block as ordinary methods. It consumes only typed release helpers that were actually emitted, including their collision-resolved names. With one acquisition per handle type it emits `Release(refvar this)` (subject to name collision resolution), forwarding the existing mutable receiver directly to the typed release helper. With multiple acquisitions of the same type it emits acquisition-specific methods such as `ReleaseCreateDatabase` and `ReleaseOpenDatabase`; it never chooses a release policy based on the handle type alone. This also supports handles with no ordinary instance methods.

For SQLite, `statement.Release()` clears the statement even on a non-success finalize status, and `database.Release()` preserves the address if close fails without consuming ownership. Empty handles remain no-ops. The method is unsafe, requires a mutable receiver, and cannot invalidate other copies or track children and borrows. Native ABI, existing functions and the contract schema are unchanged. Independent runtime coverage checks both int-status and void release methods.

### Child acquisition methods

With `--typed-handles --handle-methods` and an existing `resourceParents` contract, `HandleAcquisitionMethodEmitter` adds child acquisition methods to the parent extension. Both acquisitions must have emitted typed adapters and the declared parent parameter must match the parent's nominal result type. The component consumes the allocated function name, result type and declarations, replacing only the specified parent argument with `this` at its original position. The typed adapter has already removed any owned output slot. Direct-return and int-status output acquisitions are supported wherever their typed adapters are available; all remaining arguments and native statuses are preserved. No new schema or inferred parent relationship is introduced.

For SQLite this exposes `database.PrepareV2((char*)"SELECT 1", -1, null)`, returning the existing `PrepareV2TypedResult`. The SQL pointer, byte count and tail argument remain explicit. A null output on success or failure is preserved, as is a non-null output on failure. The method borrows the receiver with `ref this` and remains unsafe: the caller must keep the parent alive and release every owned child before releasing the parent. No runtime lifetime tracking is added.
