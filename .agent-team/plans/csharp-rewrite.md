# Plan: Rewrite scaffss in C# as an installable .NET tool with watch mode

Status: ready
Format: agent-team-plan/1

## Goal
Replace the single-file Python implementation of SCAFFSS with a C# port built on the latest .NET, packaged as a NuGet global tool so it can be installed once with `dotnet tool install -g scaffss` and used across site repos. Input conventions (`scaffold/`, `components/`, `config.json`, `{{{ include.html }}}`, `{{ variable }}`) and build output are preserved so existing sites — including twarsop/personal-website — keep working unchanged. Add a `watch` subcommand that does an initial build and then rebuilds automatically on filesystem changes, removing the need to run `make` by hand after every edit.

## Out of scope
- Keeping or porting the Python script and its `tests/` folder — both are deleted.
- Byte-exact match with Python's `str()` for non-string config values (booleans, null, numbers): C# uses its own `ToString` conventions. The site's own output is unaffected because its config values are strings.
- A live-reload dev server, browser refresh, or HTTP serving. Watch only rebuilds output on disk.
- Incremental or partial rebuilds — every watch-triggered rebuild is a full rebuild.
- Changes to the input folder layout, include syntax, or variable syntax.
- Distribution channels beyond NuGet (no Homebrew tap, apt, Windows installer, GitHub Releases binaries).
- Adding logging frameworks, verbose/quiet flags, or structured output — console output stays in the existing "Constructing [n] ..." / "Construction complete" style.

## Acceptance criteria
- AC-1: `scaffss build -i <input> -o <output>` mirrors the directory structure of `<input>/scaffold/` under `<output>/`; `.html` and `.css` files have `{{{ name }}}` lines replaced by `<input>/components/<name>` (each injected line prefixed with spaces matching the column of the host line's `{`) and `{{ name }}` tokens replaced by the string value of the matching key in `<input>/config.json`; all other file types are copied verbatim.
- AC-2: `<input>/config.json` is optional; when present it must parse as a JSON object, otherwise the build exits non-zero and stderr contains "JSON object".
- AC-3: A `{{ name }}` whose name isn't in `config.json` causes a non-zero exit, and stderr names both the offending file (scaffold page or component path, matching the Python implementation's wording) and the variable name.
- AC-4: Before each build, every file and subdirectory under `<output>/` is deleted so stale files from previous builds can't remain.
- AC-5: `scaffss watch -i <input> -o <output>` does one build, then watches `<input>/` recursively; any file add, change, rename, or delete triggers a rebuild, and bursts of events within a 500 ms window are coalesced into a single rebuild.
- AC-6: An error during a watch-mode rebuild (invalid config, unknown variable, missing component, etc.) is written to stderr and the watcher keeps running — a bad edit never terminates `watch`.
- AC-7: `dotnet pack` from the project produces a NuGet package with `<PackAsTool>true</PackAsTool>` and `<ToolCommandName>scaffss</ToolCommandName>`; installing that `.nupkg` via `dotnet tool install -g --add-source <path> scaffss` puts a `scaffss` command on PATH that accepts the `build` and `watch` subcommands above.

## Repo facts
- build: `dotnet build` (no C# project exists yet — U1 creates it; until then this is `none`)
- test: `dotnet test`
- lint: `none` (no linter in the current repo; not adding one)
- typecheck: `dotnet build` (C# is statically compiled; build is the typecheck)
- conventions: No existing C# code — team establishes the conventions. Use .NET 10 (`TargetFramework: net10.0`; local SDK is 10.0.203). Idiomatic layout: `Scaffss.sln` at repo root, tool project at `src/Scaffss/Scaffss.csproj`, test project at `tests/Scaffss.Tests/Scaffss.Tests.csproj` using xUnit. The tool project packs as a .NET global tool (`<PackAsTool>true</PackAsTool>`, `<ToolCommandName>scaffss</ToolCommandName>`). Keep CLI parsing simple with hand-rolled argument handling — only two subcommands (`build`, `watch`) each with `-i`/`--input-folder` and `-o`/`--output-folder`, mirroring the Python flags; avoid System.CommandLine preview packages. Factor build logic into a `Builder` class and watch logic into a `Watcher` class so tests can call them in-process (fast, deterministic) and only a thin smoke test exercises the actual CLI binary. The reference implementation to match line-for-line is `src/scaffss.py`; the tests to re-port from (not keep) are in `tests/test_config.py`. Baseline before the rewrite: `python3.12 -m unittest discover -s tests` passes 18/18.

## Units

### U1: .NET project scaffolding
- Wave: 1
- Owns: `Scaffss.sln`, `src/Scaffss/Scaffss.csproj`, `src/Scaffss/Program.cs`, `tests/Scaffss.Tests/Scaffss.Tests.csproj`, `tests/Scaffss.Tests/GlobalUsings.cs`, deletion of `src/scaffss.py`, deletion of `tests/test_config.py`
- Reads: `src/scaffss.py` (as the behavioural reference before deleting), `CLAUDE.md`
- Depends on: none
- Covers: AC-7
- Brief: Create the .NET solution and projects the rest of the team builds on, and remove the Python implementation. Create `Scaffss.sln` at the repo root. Create `src/Scaffss/Scaffss.csproj` as an executable project (`<OutputType>Exe</OutputType>`, `<TargetFramework>net10.0</TargetFramework>`, `<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`) with the .NET global-tool packaging metadata set: `<PackAsTool>true</PackAsTool>`, `<ToolCommandName>scaffss</ToolCommandName>`, `<PackageId>scaffss</PackageId>`, a `<Version>` (e.g. 0.1.0), and `<Description>` text sourced from the readme. Create `src/Scaffss/Program.cs` with the single top-level statement `return 0;` as a placeholder so the project compiles; U4 replaces this. Create `tests/Scaffss.Tests/Scaffss.Tests.csproj` targeting `net10.0`, referencing xUnit (`xunit`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`) and the Scaffss project via `<ProjectReference>`. Add both projects to the solution. Delete `src/scaffss.py` and `tests/test_config.py` — the Python implementation is gone after this unit lands. Do not implement any builder or watcher logic; this unit's only job is to produce a buildable, testable, packable skeleton.
- Verify:
  - run: `dotnet build Scaffss.sln` → exits 0
  - run: `dotnet test Scaffss.sln` → exits 0 (no tests yet, discovery succeeds)
  - run: `dotnet pack src/Scaffss/Scaffss.csproj -c Release -o ./nupkg` → exits 0 and produces `./nupkg/scaffss.<version>.nupkg`
  - check: [AC-7] `src/Scaffss/Scaffss.csproj` contains `<PackAsTool>true</PackAsTool>` and `<ToolCommandName>scaffss</ToolCommandName>`
  - check: [AC-7] `Scaffss.sln` references both `src/Scaffss/Scaffss.csproj` and `tests/Scaffss.Tests/Scaffss.Tests.csproj`
  - check: `src/scaffss.py` and `tests/test_config.py` no longer exist in the working tree

### U2: Builder (build logic)
- Wave: 2
- Owns: `src/Scaffss/Builder.cs`, `tests/Scaffss.Tests/BuilderTests.cs`
- Reads: `src/Scaffss/Scaffss.csproj`, `src/Scaffss/Program.cs`, and the deleted Python reference `src/scaffss.py` (from git history if needed — use `git show HEAD~1:src/scaffss.py` after U1 removes it; or read before U1 lands)
- Depends on: U1
- Covers: AC-1, AC-2, AC-3, AC-4
- Verify:
  - run: `dotnet test Scaffss.sln --filter "FullyQualifiedName~BuilderTests"` → all tests pass
  - run: `dotnet build Scaffss.sln` → exits 0
  - test: [AC-1] a scaffold page with `    {{{ footer.html }}}` and `footer.html` containing a two-line `<footer>` renders the component indented by exactly four spaces on every injected line
  - test: [AC-1] `.html` and `.css` files are processed; a `.js` file containing `{{ v }}` is copied verbatim with the token untouched
  - test: [AC-1] a nested scaffold folder `scaffold/blog/post.html` ends up at `<output>/blog/post.html` with variables substituted
  - test: [AC-1] a `{{{ include }}}` reference inside a component is not recursively expanded (the component is rendered as-is)
  - test: [AC-1] multiple `{{ name }}` tokens on one line are all substituted
  - test: [AC-1] a `{{{ comp.html }}}` line is not mistaken for a `{{ variable }}` match
  - test: [AC-2] no `config.json` builds successfully and leaves pages that use no variables unchanged
  - test: [AC-2] a `config.json` containing a JSON array or bare string causes `Build` to throw a `BuildException` whose message contains "JSON object"
  - test: [AC-2] a `config.json` with malformed JSON causes the build to fail (any thrown exception is acceptable, matching Python's traceback behaviour)
  - test: [AC-3] an unknown `{{ name }}` in a scaffold page throws a `BuildException` whose message contains `Unknown variable 'name'` and the scaffold file's path (contains `scaffold` and `index.html`)
  - test: [AC-3] an unknown `{{ name }}` inside a component throws with the *component's* path in the message (contains `components` and `footer.html`), not the scaffold page's path
  - test: [AC-4] a pre-existing file under `<output>/` (e.g. `<output>/stale.html`) no longer exists after `Build` completes
  - check: [AC-1] the variable regex is exactly `(?<!\{)\{\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*\}\}(?!\})`, matching the Python source
  - check: [AC-1] `Build` never calls `Environment.Exit`; all failures throw `BuildException` so U3 and U4 can catch them
- Brief: Port the Python build logic into a testable C# class. Expose exactly this public surface so U3 and U4 can depend on it: `public static class Builder { public static void Build(string inputFolder, string outputFolder); }`. `Build` must (a) treat `<input>/scaffold/`, `<input>/components/`, `<input>/config.json` as the fixed input layout; (b) when `config.json` is missing, use an empty config; when present, load it as a `Dictionary<string, JsonElement>` and throw with a message containing the phrase "JSON object" if the top-level JSON is not an object; (c) delete every file and subdirectory under `outputFolder` before writing (do not delete the folder itself); (d) walk `<input>/scaffold/` and mirror its directory tree under `outputFolder`; (e) for `.html` and `.css` files, read line by line — if a line contains both `{{{` and `}}}`, strip those, trim, and replace that line with the matching file in `<input>/components/<name>`, prefixing every injected line with spaces equal to the column of the host line's opening `{`; then substitute `{{ name }}` tokens using the regex `(?<!\{)\{\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*\}\}(?!\})` with the string form of the config value (C# `ToString()` is fine; mind nulls → empty string); (f) copy all other file types verbatim via `File.Copy`; (g) when a `{{ name }}` is not in the config, throw with a message that starts "Unknown variable '<name>'" and includes the offending file's path (scaffold page or component file). On error, throw a specific exception type (e.g. `BuildException`) that `Program` and `Watcher` can catch; do not call `Environment.Exit` from `Builder`. Also emit the same "Constructing [n] <path>" console output as Python (`Console.WriteLine`) plus a final "Construction complete" line, since the acceptance spec preserves the existing output style. Write xUnit tests in `BuilderTests.cs` that port the cases in the deleted `tests/test_config.py`: no-config build, valid object load, non-object rejected (assert message contains "JSON object"), invalid JSON rejected, variable in html, variable in css, whitespace flexibility, multiple vars per line, non-string values stringified (adjusted to C# conventions — booleans render as C# `True`/`False` via `.ToString()`), variable in component with indentation preserved, nested scaffold folders, triple-brace include not treated as variable, non-identifier tokens left alone, values not expanded recursively, non-html/css files copied verbatim, unknown variable names the scaffold page, unknown variable in component names the component, and output-wipe removes a pre-existing stale file.

### U3: Watcher (debounced filesystem watch)
- Wave: 2
- Owns: `src/Scaffss/Watcher.cs`, `tests/Scaffss.Tests/WatcherTests.cs`
- Reads: `src/Scaffss/Scaffss.csproj`
- Depends on: U1
- Covers: AC-5, AC-6
- Verify:
  - run: `dotnet test Scaffss.sln --filter "FullyQualifiedName~WatcherTests"` → all tests pass
  - run: `dotnet build Scaffss.sln` → exits 0
  - test: [AC-5] writing a single file under the watched folder invokes `onChange` at least once within a bounded wait (e.g. 2 seconds)
  - test: [AC-5] three writes within the configured debounce window result in exactly one `onChange` invocation
  - test: [AC-5] a file written under a nested output folder (`<input>/out/foo.html` with `outputFolder` set to `<input>/out`) does not trigger `onChange`
  - test: [AC-6] an `onChange` callback that throws on its first invocation is survived — `RunAsync` does not complete, and a second file-write triggers a second (successful) invocation
  - check: [AC-6] inside the debounce handler, the invocation of `onChange` is wrapped in `try/catch` that writes `ex.Message` (or equivalent) to `Console.Error` and does not rethrow
  - check: [AC-5] the public API is exactly `Watcher(string inputFolder, string outputFolder, Action onChange, TimeSpan? debounce = null)` + `Task RunAsync(CancellationToken cancellationToken)` as specified in the brief
- Brief: Build a reusable filesystem watcher that is decoupled from the builder, so U4 can wire the two together and tests don't need any build logic. Expose this public surface: `public sealed class Watcher { public Watcher(string inputFolder, string outputFolder, Action onChange, TimeSpan? debounce = null); public Task RunAsync(CancellationToken cancellationToken); }`. Internally use `FileSystemWatcher` on `inputFolder` with `IncludeSubdirectories=true` subscribed to Created, Changed, Renamed, Deleted; coalesce events within the debounce window (default 500 ms, override for tests) so that a burst of writes triggers `onChange` exactly once. Ignore any event whose resolved full path starts with the resolved full path of `outputFolder` (prevents a watch loop when `-o` points inside `-i`). Invoke `onChange` on a background task; wrap each invocation in try/catch and, on exception, write `ex.Message` to `Console.Error` without terminating the loop — the watcher must survive bad config, missing components, unknown variables, and any other thrown exception. `RunAsync` keeps running until the cancellation token is triggered. Do not depend on `Builder` directly; `onChange` is just an `Action`. In `WatcherTests.cs`, write xUnit tests that: (a) create an input folder, instantiate a Watcher with a short debounce (e.g. 50 ms), start `RunAsync`, write a file under the input folder, wait briefly, and assert the callback ran at least once; (b) within one debounce window write three files in quick succession and assert the callback ran exactly once; (c) register a callback that throws on first invocation and succeeds on second — write a file, wait, write another file, wait, and assert the watcher survived and the second callback ran (covers AC-6); (d) point `outputFolder` at a subdirectory inside `inputFolder`, write a file into the output folder, and assert the callback did not fire. Keep waits bounded with a timeout so flaky-test failures surface as clear assertion messages.

### U4: CLI wiring and end-to-end packaging
- Wave: 3
- Owns: `src/Scaffss/Program.cs`, `tests/Scaffss.Tests/CliSmokeTests.cs`
- Reads: `src/Scaffss/Builder.cs`, `src/Scaffss/Watcher.cs`, `src/Scaffss/Scaffss.csproj`
- Depends on: U1, U2, U3
- Covers: AC-5, AC-7
- Verify:
  - run: `dotnet build Scaffss.sln` → exits 0
  - run: `dotnet test Scaffss.sln --filter "FullyQualifiedName~CliSmokeTests"` → all tests pass
  - run: `dotnet run --project src/Scaffss -- build -i tests/fixtures/sample-in -o tests/fixtures/sample-out` → exits 0 and stdout contains "Construction complete" (the fixtures are created by the CliSmokeTests setup, not committed)
  - test: [AC-7] running the built binary with `build -i <temp> -o <temp>` on a minimal fixture produces the expected output file and exits 0
  - test: [AC-7] running the built binary with no arguments or with an unknown subcommand writes a usage line to stderr and exits non-zero
  - test: [AC-5] running the built binary with `watch -i <temp> -o <temp>`, then writing a new scaffold file, updates the output within a bounded wait; sending cancellation to the process exits cleanly (code 0 or SIGINT-equivalent)
  - check: [AC-5] `Program.cs` wires `watch` by passing `() => Builder.Build(input, output)` into a `Watcher`; no build logic is duplicated in `Program.cs` or `Watcher.cs`
  - check: [AC-7] both `-i`/`-o` and `--input-folder`/`--output-folder` flag forms are accepted, matching the Python CLI surface
- Brief: Replace the placeholder `Program.cs` from U1 with the real CLI. Parse argv by hand (no System.CommandLine) to support exactly two subcommands: `scaffss build -i <input> -o <output>` and `scaffss watch -i <input> -o <output>`. Accept both short (`-i`, `-o`) and long (`--input-folder`, `--output-folder`) flags to match the Python surface. On missing or unknown arguments, write a usage line to stderr and exit non-zero. For `build`: call `Builder.Build(input, output)`; if it throws, write the message to `Console.Error` and exit with code 1. For `watch`: run an initial `Builder.Build` (letting any exception bubble to the same stderr/exit-1 path), then instantiate a `Watcher(input, output, () => Builder.Build(input, output))` and `await watcher.RunAsync(CancellationToken.None)` with a Ctrl+C handler that cancels the token cleanly. Write `CliSmokeTests.cs` with two in-process-but-end-to-end tests that invoke the compiled binary via `System.Diagnostics.Process` (use `dotnet` with `--project src/Scaffss` or the publish output from the test's bin): one runs `scaffss build` against a temp input folder containing a single `scaffold/index.html` with one `{{ name }}` substitution and asserts the output file contents, exit code 0, and that "Construction complete" appears on stdout; the other runs `scaffss watch`, waits for the initial build line, writes a new scaffold file, waits for the debounced rebuild to update output, then sends a cancellation to stop the process cleanly. These prove the CLI actually dispatches `build` and `watch` through to the builder/watcher, satisfying the practical half of AC-5 and AC-7's "the installed command works" expectation.

## Final verification
- run: `dotnet build Scaffss.sln -c Release` → exits 0
- run: `dotnet test Scaffss.sln` → full suite passes (every unit's tests green together)
- run: `dotnet pack src/Scaffss/Scaffss.csproj -c Release -o ./nupkg` → exits 0 and produces `./nupkg/scaffss.<version>.nupkg`
- run: `dotnet tool install --tool-path ./.tool --add-source ./nupkg scaffss` → exits 0 and `./.tool/scaffss` exists and is executable
- e2e: [AC-1, AC-2, AC-3, AC-4, AC-7] prepare a fixture input folder with `scaffold/index.html` using both `{{ title }}` and `{{{ footer.html }}}`, a matching `components/footer.html`, a `config.json` with `{"title":"Home"}`, and a stale file pre-placed under the output folder; run `./.tool/scaffss build -i <fixture-in> -o <fixture-out>`; expect exit 0, the output tree to contain the rendered `index.html` with the correct indented footer and substituted title, no stale file remaining, and "Construction complete" on stdout. Then edit `config.json` to remove `title` and re-run; expect non-zero exit with stderr naming `index.html` and `title`.
- e2e: [AC-5, AC-6] start `./.tool/scaffss watch -i <fixture-in> -o <fixture-out>` in the background; modify `scaffold/index.html` and expect the output to update within ~1 s; introduce an unknown variable and expect stderr to carry the error while the process keeps running; fix the variable and expect the next rebuild to succeed. Send SIGINT and expect clean exit.
- check: `Program.cs` holds the only reference between `Builder` and `Watcher`; `Watcher.cs` has no `using` of the builder type and no build/IO logic that duplicates `Builder.cs`
- check: error messages across `Builder` are worded consistently — "Unknown variable '<name>'" and "must contain a JSON object" are present verbatim so that users migrating from the Python tool see familiar wording

## Risks and open questions
- Watch mode must not react to writes it causes itself: if a user points `-o` at a path inside `<input>/`, every rebuild would retrigger watch. Mitigation: ignore events whose path is under the resolved output folder.
- `FileSystemWatcher` on macOS has historically been flaky for rename/delete events; the 500 ms debounce helps but tests should cover at least create, modify, and delete.
- "Latest .NET" is interpreted as the latest stable release available at implementation time (expected to be .NET 10). plan-recon will pin the exact `TargetFramework`.
- Existing `tests/test_config.py` encodes the current unknown-variable error wording. The C# message needs to be worded so a port of those assertions still reads naturally (plan-decompose will fix the exact phrasing).
