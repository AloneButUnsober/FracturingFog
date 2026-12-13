# Help migration (#2091) — kept for the record

These two scripts moved the in-app help from the 68 C# string constants in
`Abstractions/Help/HelpTextBundle.cs` (plus `EquationGrammarText`) to the Markdown pages in
[`Docs/Help/`](../../Docs/Help/_Index.md), and wrote the preservation ledger
`Docs/Help/_ledger.json`. They ran once, against main `e32dc7e2`:

1. `dump_legacy.cs` wrote each constant's exact value to `legacy/<Name>.txt`.
2. `migrate_help.py <legacy-dir>` turned each into a page and wrote the ledger.

**Do not re-run them.** The pages are now the source and are edited by hand; the constants are
gone, so the dump has nothing to read, and the migration would overwrite the pages.

What stays in use: `normalise()` in `migrate_help.py` has a C# twin,
`FracturingFog.Help.HelpPreservation.Normalise`, which `HelpPreservation2091Tests` uses to check
the ledger. If one ever changes, the other must change with it and the ledger hashes be rebuilt.
