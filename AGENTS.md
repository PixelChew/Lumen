# Working on Lumen

Lumen is a touch-first WinUI 3 home dashboard for Windows tablets (C#, .NET 10, Native AOT, unpackaged, x64).

## Core principles

1. **Robustness first.** One failing service must never take down the app. If one light or service fails, everything else keeps working and retries automatically.
2. **Efficiency matters.** Lumen targets low-power tablets with slow CPUs and integrated graphics. Keep CPU, memory, and battery usage low without sacrificing visual quality.
3. **Flagship polish.** Treat polish as a core requirement — smooth animations, loading skeletons, and clean touch-first layouts.

## Design & UI rules

- **No AI-generated images** anywhere in the repo or app.
- **Use standard Windows / WinUI controls** whenever a built-in control exists rather than building custom replacements.
- **Respect themes:** use Lumen's theme tokens and styles instead of hardcoded colours.
- **App copy:** keep text plain and minimal. No semicolons, no "it's not X, it's Y" phrasing, and avoid em dashes.
- **No hardcoded arbitrary limits** (for example, on the number of bulbs, groups, lights, or items).

## Code rules

- **Native AOT compatible:** use source-generated JSON; no reflection-based serialization or dynamic loading.
- **No secrets in code or logs:** never log, print, or commit passwords, tokens, API keys, or emails.
- **Async & cancellable:** no blocking calls; pass `CancellationToken` through async operations.
- **Keep Windows code isolated:** keep Windows-specific APIs in `src/Lumen.App` so other projects stay portable. Mark Windows-only classes with a summary comment starting with `Windows-only feature:` explaining why.
- **Tests use fakes only:** tests must never touch real lights, speakers, or accounts.
- **Never break the updater** (`src/Lumen.Services/Updates`).

## Checks

- Every PR runs the **Build & Test** workflow on GitHub Actions (all test projects in `tests/`, the Windows Native AOT publish, and the `site/` build).
- Preview UI changes locally without real hardware using `Lumen.exe --sample --window`.
