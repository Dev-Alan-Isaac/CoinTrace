# CoinTrace - public release review (to fix in a later session)

Written 2026-11-19 from the Smart Tools notes. CoinTrace shares Smart Tools' layout and structure (Models/Controllers/Views split, catalog shell, JSON persistence, i18n), but **CoinTrace itself was NOT audited**: first step next session is to read this project (README, docs, `git log`) and mark which items below apply.
Goal: make the app safe and credible for non-technical users and for developers / tech-literate users.

## How to use this file (dependency graph)
- Every item has an **id** and a `needs:` list. An item is **ready** when everything in its `needs:` is checked.
- Arrows in the graph point from "do first" to "depends on it". It must stay **acyclic**: when you add a `needs:`, make sure no path leads back to the item.
- When an item is finished: tick it, remove it from "Ready now" if it was there, and add any item it just unblocked. Update the graph if a `needs:` changed.
- Companion file: `..\Smart_Tools\PUBLIC_RELEASE_TODO.md`. The only link between the two graphs is `CORE`.

```mermaid
flowchart LR
  ST_CORE["Smart Tools: CORE (other project)"] --> CORE
  PROJLIC --> SIGN
  CI_BUILD --> SIGN
  SIGN --> AV
  SIGN --> UPDATE
  SIGN --> PORTABLE
  SIGN --> RELEASE
  AV --> RELEASE
  LIC --> RELEASE
  PRIV --> RELEASE
  PROJLIC --> RELEASE
  DISC --> RELEASE
  DATA --> RELEASE
  SAFEWRITE --> RELEASE
  RUNALL --> RELEASE
  MSI_TEST --> RELEASE
  CRASH --> REPORT
  CRASH --> RELEASE
  REPORT --> RELEASE
  TESTS --> RELEASE
```

## Ready now (nothing blocks these)
PROJLIC, CI_BUILD, LIC, PRIV, DISC, DATA, SAFEWRITE, RATES, TOAST, MSI_TEST, RUNALL, TESTS, CRASH, SINGLE, UIPASS, MEM, GUIDE, ARM, DATE
(`CORE` waits for Smart Tools' `CORE` to exist.)

## 1. Trust and first impression
- [ ] **SIGN** Code signing. DECIDED (Alan, 2026-11-19): free project, apply to **SignPath Foundation** (free for open source, signs from GitHub Actions); check their current terms. Fallback: Microsoft Trusted Signing. — needs: PROJLIC, CI_BUILD
- [ ] **CI_BUILD** SignPath signs what a GitHub Actions workflow builds; `CoinTrace.Setup` is a `.vdproj` that only Visual Studio can build. Decide: move to WiX (or MSIX) and build + sign in a workflow. Best done once for both apps. — needs: none
- [ ] **AV** Check the signed build on VirusTotal; prepare a false-positive note. — needs: SIGN
- [ ] **MSI_TEST** Real install, upgrade and uninstall test of the installer (`CoinTrace.Setup`, needs administrator). — needs: none

## 2. Finance-specific (CoinTrace is a personal finance + lending tracker; verify what exists)
- [ ] **DISC** Disclaimer: the app is a record-keeping tool, not financial or legal advice (loans, interest, due dates). — needs: none
- [ ] **DATA** Borrower / lender personal data: stored only locally; consider protecting the data file (DPAPI or a password) and say so in the privacy page. Exported PDFs/CSVs contain other people's names and amounts. — needs: none
- [ ] **RATES** If any API or exchange-rate source is used: provider terms, rate limits, behaviour offline or on failure (no crash, clear message, cached data labelled with its age). — needs: none
- [ ] **SAFEWRITE** Data files (Newtonsoft JSON): backup and export, safe write (temp-then-move, like Smart Tools' `AtomicFile`), what happens when the file is corrupt or from a newer version. — needs: none
- [ ] **TOAST** Toast notifications (reminders): respect a user setting and work after install in Program Files. — needs: none

## 3. Legal and privacy
- [ ] **LIC** Third-party licenses file for every package and data source used. — needs: none
- [ ] **PRIV** Privacy page listing every network call and what is sent (no personal data; no telemetry unless opt-in). — needs: none
- [ ] **PROJLIC** License. Same wishes as Smart Tools: free, modifiable, credits kept, Memorial view must stay. Recommended **Apache-2.0** + NOTICE with the memorial dedication as a request (a binding "keep the memorial" clause makes it non-OSI, which SignPath refuses). Add a disclaimer. — needs: none

## 4. Distribution and updates
- [ ] **PORTABLE** Portable zip or winget/Scoop/Chocolatey for developers. — needs: SIGN
- [ ] **UPDATE** Opt-in update check with a clear download link. — needs: SIGN
- [ ] **ARM** Windows x64 only: decide about ARM64. — needs: none

## 5. Quality and stability
- [ ] **CORE** Use the shared WPF-free library (`SafeIo`, `AtomicFile`, `JsonSettings`, `Loc`, theme and shared styles) instead of copies, so fixes are made once. — needs: Smart Tools `CORE`
- [ ] **TESTS** No automated tests (assumed, same as Smart Tools): start with logic that has no WPF types (money math, parsing, persistence). — needs: none (move onto `CORE` later)
- [ ] **RUNALL** Run every feature once in the app; list what was never run. — needs: none
- [ ] **CRASH** Global exception handler that logs, shows a themed dialog with "copy log", keeps the user's data. — needs: none
- [ ] **SINGLE** Single instance or merge-on-save for the JSON settings. — needs: none
- [ ] **UIPASS** Light theme, Spanish text, narrow widths, high DPI, screen-reader/keyboard access. — needs: none
- [ ] **MEM** Memory use at idle and after long sessions (refresh timers, history buffers, cached views). — needs: none

## 6. Support
- [ ] **REPORT** "Report a problem" path (copy log, GitHub issue template, version + Windows build). — needs: CRASH
- [ ] **GUIDE** Short first-run guide for non-technical users. — needs: none

## 7. Small things
- [ ] **DATE** Memorial page date: CoinTrace copy says June 23, 2026, Smart Tools says June 23, 2025. Ask Alan which is right. Edits to `CoinTrace.WPF/View/MemorialView.xaml(.cs)`, `MainWindow.xaml.cs`, `Language/*.xaml` were left uncommitted here (made by mistake while redoing the Smart Tools card); keep or `git checkout` them. — needs: none

## 8. The release itself
- [ ] **RELEASE** First public release. — needs: SIGN, AV, LIC, PRIV, PROJLIC, DISC, DATA, SAFEWRITE, RUNALL, MSI_TEST, CRASH, REPORT, TESTS
