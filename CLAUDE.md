# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## State (2026-12-20): empty shell, rebuilt from scratch on Alan's instructions
All app code was removed on branch `UI-Redesign`. What is left in `CoinTrace.WPF`: an `App` that opens an empty `MainWindow`, the Memorial view, `Images\`, `app.manifest`, `AssemblyInfo.cs`. The only package is MaterialDesignThemes (the Memorial view uses its icons).
**Alan rebuilds the app step by step from his own instructions. Build only what he asks for, in the way he asks; do not design or add pages, features, architecture or packages on your own.** Propose ideas, but wait for his go-ahead.
The old app (views, managers, models, themes, language files, style guide, PROJECT_DOCUMENTATION.md) is in git: commit `1999ebe` is the last full version. Read it only when Alan asks to bring something back.

## Standing rule
**Never delete or remove the Memorial view (`CoinTrace.WPF/View/MemorialView`) and keep it as it is** (Alan's one personal condition for the project; he changes it himself). It needs, from whatever theme and language files come next: brushes `CardBg`, `CardBorder`, `DeepScrim`, `TextPrimary`, `TextSecondary` and strings `Str_Memorial_Heading/Name/Dates/Message`. Their old text is in `1999ebe:CoinTrace.WPF/Language/en.xaml` and `es.xaml`, copy it word for word. The app is free and open source; credits to the NuGet packages must be kept.

## Solution layout
`CoinTrace.slnx`: **CoinTrace.WPF** (the app, .NET 10 WPF, `net10.0-windows10.0.17763.0`), **CoinTrace.WF** (old WinForms stub, not used), **CoinTrace.Setup** (`.vdproj` installer, Visual Studio only).

## Commands
```
dotnet build CoinTrace.WPF/CoinTrace.WPF.csproj
dotnet run --project CoinTrace.WPF/CoinTrace.WPF.csproj
```
Build the `.csproj`, not the `.slnx` (the installer project can't be built by the CLI). A "file is locked" error means the app is still running.

## Data
Alan's real data from the old app is in `%AppData%\CoinTrace` (JSON files, Backups). Never change or delete anything there without asking. A `CoinTrace.db` file there (36 KB, created 2026-12-20 22:59) came from a short-lived rewrite that was then removed; it is not used by anything now.

## Pending
`PUBLIC_RELEASE_TODO.md` (repo root) lists release items (signing, licenses/privacy, install tests, data safety) written for the old app; re-check it against the new one before a release.
