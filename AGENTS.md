---
description: Project execution, end-to-end verification, safety, and automated regression-check rules for SnapKit.
---

# Project Execution & Verification Rules

1. **DONE MEANS PROVEN**
   - Never say a task is done until you prove it works.
   - Define and run concrete verification before finishing:
     - **Websites / UI / Desktop Windows**: Render the UI, exercise interactive buttons/shortcuts/controls, verify both Dark and Light themes and narrow/HiDPI responsive layouts, and provide screenshots or concrete command/test output.
     - **Data / Pipelines / Automations** (OCR, recording, stitching, packaging, CI): Run a real end-to-end example and show the exact output.

2. **TEST LIKE A REAL USER**
   - Passing syntax or unit checks is not enough. Walk through the actual user flow from start to finish.
   - Maintain [FEATURES.md](FEATURES.md) as the living map of all user-facing features and check adjacent features for regressions after every edit.

3. **ONE-WAY vs. TWO-WAY DOORS**
   - **Two-way doors & automatic shipping** (reversible local edits, styling, drafts, prototypes, local builds/tests, committing/pushing to GitHub, and tagging/publishing verified releases to GitHub Releases & Microsoft Store): Move fast, auto-verify thoroughly first, and publish automatically once proven green.
   - **One-way doors** (deleting files/records, sending emails, billing/payments, or touching any app other than SnapKit): **STOP and ask for explicit approval first.** Archive instead of deleting whenever possible.

4. **CORRECTIONS BECOME AUTOMATED CHECKS**
   - Do not write code comments making excuses for workarounds.
   - Every time the user corrects a mistake or repeated bug, do not just patch it — create an automated test (in `tests/SnapKit.Core.Tests/`) or validation script that fails automatically if that exact issue ever returns.
