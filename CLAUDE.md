# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project overview

SCAFFSS (Super Cool Awesome Framework For Static Sites) is a static-site generator, implemented as a C# dotnet tool on .NET 10. The code lives in `src/Scaffss/` and uses the BCL only (no NuGet dependencies in the tool). The solution file is `Scaffss.slnx` at the repo root.

## Running

```
dotnet run --project src/Scaffss -- -i <input-folder> -o <output-folder>
```

Add `--watch` for watch mode. To install as a global tool: `dotnet pack src/Scaffss -o nupkg`, then `dotnet tool install --global --add-source ./nupkg Scaffss`, then run `scaffss -i <input> -o <output>`.

The `Makefile` is gitignored (per `.gitignore`) and holds personal-use targets, so it's not a stable interface. Invoke the tool directly when testing.

Build with `dotnet build Scaffss.slnx -warnaserror` (zero warnings required). There is no linter.

## Tests

```
dotnet test Scaffss.slnx
```

Tests use NUnit and live in `tests/Scaffss.Tests/`. Golden parity fixtures live in `tests/Scaffss.Tests/Fixtures/parity/` (`input/` and `expected/`, see its README). `ParityTests` builds `input/` and requires the output to be byte-identical to `expected/`. These fixtures must never be regenerated casually: they were captured from the original Python version of the generator and are the proof of behavioural parity. The Python implementation is recoverable from git history at commit `6ef042a`.

## How the generator works

The input folder must contain two subfolders:
- `scaffold/` — the pages/assets that get walked and written to output (directory structure is mirrored)
- `components/` — snippets injected into scaffold pages

**Output is wiped first.** The tool deletes everything under the output folder before writing. Point `-o` only at a dedicated build directory.

**Component injection** is a line-level textual substitution. A line containing `{{{ component_name.html }}}` is replaced by the contents of `components/component_name.html`. Key behaviors to preserve when editing:
- Only `.css` and `.html` files are processed; all other file types are copied verbatim.
- The placeholder must be on its own line with both `{{{` and `}}}` present — multiple components per line are not supported, and partial-line substitutions aren't either.
- Each injected component line is prefixed with spaces matching the column of the opening `{` in the host line, so the component inherits the host's indentation.
- Components are not recursively expanded (a component containing `{{{ ... }}}` won't trigger a second pass).

**Variables** come from an optional `config.json` (a single JSON object) in the input folder. Any `{{ name }}` token (two braces, identifier name) in a `.html`/`.css` line, whether from a scaffold page or an injected component line, is replaced with the value's string form, matching the original Python `str()`: strings as-is, integers in decimal (arbitrary size), `true`/`false` as `True`/`False`, and `null` as `None`. The regex excludes the three-brace include syntax. An unknown name exits with an error naming the file, so a typo never silently ships an empty value.

## Watch mode

`--watch` does an initial build, then rebuilds everything (debounced) on any change under the input folder. Changes inside the output folder are ignored. Build errors are reported without exiting, and Ctrl+C exits with code 0. The implementation is in `src/Scaffss/Watcher.cs`.
