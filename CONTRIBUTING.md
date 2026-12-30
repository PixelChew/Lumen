# Contributing to Lumen

Thanks for wanting to help improve Lumen!

## Before you start

- **For new features or big UI changes**, please open an issue first to discuss the idea before spending time coding it.
- **Keep PRs focused** — one clear fix or improvement per pull request makes reviewing much faster.

## Design & UI guidelines

Lumen is a touch-first home dashboard built for low-power Windows tablets. To keep the app feeling cohesive:

- **Robustness, efficiency, and polish:** failing services must not break the rest of the app, performance on low-power hardware matters, and UI changes should feel polished (animations, loading skeletons, clean spacing).
- **Use standard Windows controls:** prefer built-in WinUI controls over custom replacements.
- **No AI-generated images** anywhere in the repo or app.
- **Touch-friendly & theme-aware:** controls should be easy to tap, and colours should use Lumen's theme tokens rather than hardcoded values.
- **Plain, minimal copy:** keep UI text short and clear (no semicolons, avoid em dashes).
- **Include screenshots:** any PR that changes the UI must include before/after screenshots in the PR description.

## Code & testing

See [README.md](README.md#build) and [AGENTS.md](AGENTS.md) for full details.

- Keep code **Native AOT compatible** (source-generated JSON, no dynamic loading) and **non-blocking** (pass `CancellationToken`).
- Keep Windows-specific code in `src/Lumen.App` and never commit or log secrets, tokens, or passwords.
- Run `dotnet test` on each project in `tests/` (using fakes only — never real devices or accounts).
- Preview UI changes without real hardware using `Lumen.exe --sample --window`.
- Every PR runs the **Build & Test** check on GitHub Actions, which must pass before merging.
