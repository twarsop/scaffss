# Parity fixture

`input/` is a fixture site (scaffold, components, config.json) covering nested
pages, indented includes (4/8 spaces, two tabs), a component without a trailing
newline, variables in pages and components, CRLF and BOM pages, non-ASCII text,
verbatim-copied files (.js, .txt, binary png). `expected/` is the golden output
captured from the Python `src/scaffss.py`.

## Capture procedure

1. Copy `input/` to a temp folder `<tmp>/in`.
2. Create an empty directory `<tmp>/in/scaffold/empty-dir` (version control cannot
   store empty dirs; the name must be exactly `empty-dir`). The parity test must
   repeat this step.
3. Run `python3.12 src/scaffss.py -i <tmp>/in -o <tmp>/out`.
4. Remove `<tmp>/out/empty-dir` (an empty directory; a port should assert it
   exists in its output) and copy the rest of `<tmp>/out` into `expected/`.

Line endings must not be rewritten: `../.gitattributes` sets `* -text`.
