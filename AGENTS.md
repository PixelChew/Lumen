# Working on Lumen

## Checks run on GitHub

Every push and pull request runs `.github/workflows/checks.yml` on GitHub's machines:

- all the test projects in `tests`, on Windows
- the Windows build with the XAML compiler and Native AOT
- the screens, driven by touch in sample mode (`ci/ui.ps1`)
- the docs site build

This is how a change is proven. No step needs a particular device or a connection to one.

- Work on a branch and open a pull request. Merge only when every check is green.
- A change is not tested until its run has finished. Do not report it as working before then.
- When a screen changes, open the `screens-*` artifacts of the run and look at the pictures before merging.
- A new screen or control gets a step in `ci/ui.ps1`, so the next run covers it. A new test project goes in `tests`, where the run finds it.
- When a check fails, fix the cause. Do not skip or delete a test or a screen step to get a green run.
- The `Lumen-build` artifact is the app as built by that run, for trying on a Windows PC.

On Windows, the same checks can be run locally with `dotnet test` on each project in `tests` and the publish command in `README.md`. Only run `ci/ui.ps1` on a throwaway machine, because it takes over touch and the screen.

Tests and screen runs use fakes and sample mode. Never give a check a password, token, key, account or real device.
