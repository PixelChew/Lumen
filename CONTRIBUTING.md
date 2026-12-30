# Contributing to Lumen

Thanks for wanting to help improve Lumen!

## Before you start

- **For new features or big UI changes**, please open an issue first to discuss the idea before spending time coding it.
- **Keep PRs focused** — one clear fix or improvement per pull request makes reviewing much faster.

## Design & UI guidelines

Lumen is a touch-first home dashboard for Windows tablets. To keep the app feeling cohesive:

- **Touch-friendly:** Controls should be easy to tap from a wall-mounted or tabletop tablet — avoid tiny click targets or cluttered layouts.
- **Respect themes:** Use Lumen's existing theme tokens and styles rather than hardcoded colours, so custom themes keep working cleanly.
- **Stay consistent:** Match the layout, spacing, and visual language of the existing screens.
- **Include screenshots:** Any PR that changes the UI must include before/after screenshots in the PR description.

## Building and testing

See [README.md](README.md#build) for build instructions.

- Run `dotnet test` on each project in `tests/` and make sure all tests pass.
- You can preview UI changes without real hardware using `Lumen.exe --sample --window`.
- Every PR runs the **Build & Test** check on GitHub Actions, which must pass before merging.
