---
name: codex-handoff
description: >-
  Delegate scoped single-pillar SPEAR implementation to the local standalone Codex CLI
  (Astra 6.3 High) in an isolated git worktree, then audit the resulting diff and offline
  tests before integration. Use when the user asks to hand off coding to Codex,
  dispatch a pillar task to Codex, or run the Antigravity-design to Codex-code workflow.
---

# SPEAR Antigravity → Codex Handoff Workflow

This workflow divides responsibilities cleanly to maximize code quality while conserving quotas across both Antigravity and Codex:

- **Antigravity (Architect / Integrator / Reviewer):** Defines scope, physics/doctrine rules, interfaces, and file-ownership lane with the user; audits Codex's `git diff`; handles shared files (`SPEAR.Core`, `SPEAR.Game`, `CHANGELOG.md`) and merging.
- **Codex CLI (`gpt-6.3-astra`, reasoning `high`):** Implements well-scoped single-pillar vertical slices in an isolated `git worktree` and runs offline tests only.

## Prerequisites

- Uses the standalone installed Codex CLI (`%LOCALAPPDATA%\Programs\OpenAI\Codex\bin\codex.exe` or `codex` on PATH). **Never** use or modify VS Code extension binaries.
- Always use [codex-dispatch.ps1](../../../scripts/codex-dispatch.ps1). It includes the [Sea Power realism mod context](../../../AGENTS.md#sea-power-realism-mod) and the [completion schema](../../../scripts/codex-completion.schema.json). Dispatch from a checkout containing these updates, including for follow-ups.

## Procedure

### 1. Align on Design & Task Brief (with User)

Before dispatching Codex, agree on:
- Goal & exact gameplay/physics behavior
- Target pillar (`RCS`, `IR`, `CEC`, `EW`, `Radar`, `Seeker`, `Guns`, `CIC`, `Sonar`, or `Custom` + explicit `-ExtraAllowedPaths`)
- Exact non-goals / forbidden files (e.g., do not touch `SPEAR.Game`, `SPEAR.Core`, or unrelated patches; do **not** add new *ExtendedGuidance* cross-mod compatibility — keep existing Stage 1 EG bridges untouched)
- Required offline unit tests / assertions

### 2. Write the 1-Page Task Brief

Write a concise Markdown brief to a gitignored path such as `dist/codex-runs/<task>-brief.md`. Fill in each section. For tooling, describe the developer workflow and explain which gameplay fields do not apply.

```markdown
## Gameplay
Describe the mission, what players see today and the expected observable change.

## Game integration
Name Sea Power classes, methods, Harmony hooks and mod files to inspect. Specify allowed edits and non-goals.

## Realism
Link public references or the cited pillar spec. Separate historical limitations from assumptions, engine constraints and unknowns.

## Acceptance
- R1: Describe one observable behavior and its exact pass condition.
- R2: Specify the offline regression test, inputs and expected result.

## Manual QA for the integrator
Name the mission, player actions and expected outcome. Codex does not run live QA.
```

Give each deliverable a unique `- R<number>:` line under Acceptance, including any test or documentation changes. Keep pending manual playtests outside this list. The dispatcher checks ID coverage automatically. Check older unnumbered briefs manually. Preview the assembled prompt with `-DryRun -BriefFile <path>` when changing the template.

### 3. Dispatch Codex in the Background (0 Antigravity Tokens While Coding)

Run [codex-dispatch.ps1](../../../scripts/codex-dispatch.ps1) in the background (`WaitMsBeforeAsync: 500`, `NotificationTimeoutSeconds: 600`), then end your turn without polling so the system wakes you when Codex finishes:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\codex-dispatch.ps1 `
  -TaskName "<short-slug>" `
  -Pillar "<RCS|IR|CEC|EW|Radar|Seeker|Guns|CIC|Sonar>" `
  -BriefFile ".\dist\codex-runs\<task>-brief.md"
```

Defaults:
- `-Model gpt-6.3-astra`
- `-ReasoningEffort high`
- `-Sandbox workspace-write`
- Runs silently (all Codex output redirected to `codex-output.log` on disk; stdout prints only a 2-line summary) so verbose logs never bloat Antigravity's context window or quota.
- Runs `.\scripts\test-offline.ps1` automatically after Codex finishes and flags any out-of-lane file edits.
- Pass `-ExtraAllowedPaths @("tests/manual/...")` only when the agreed design explicitly permits extra files.
- Pass `-ReuseWorktree` for a follow-up fix pass on the same branch.

### 4. Review, Fallback & Gate

When the background task completes:
1. Read `summary.json`, `codex-last-message.md`, `prompt.md`, and `diff.patch` from the reported `dist\codex-runs\<task>-<timestamp>\` directory.
2. **Automatic Quota-Limit Fallback (Exit Code `42` / `status == "quota_exceeded"`):**
   - If Codex hits the 5-hour ChatGPT usage limit (`You've hit your usage limit` / `usage_limit_reached`), `codex-dispatch.ps1` skips redundant test runs, preserves all partial edits in the worktree, and exits with code **`42`**.
   - Antigravity immediately takes over in the existing `G:\Project\SPEAR-wt-<TaskName>` worktree: audit any partial files Codex already wrote, finish the remaining Task Brief items directly, run `.\scripts\test-offline.ps1`, and proceed to Step 5 without waiting for quota reset.
3. Compare `status` with `reportedStatus` and the original `completion.json` when available. Only `COMPLETE` exits 0. Skipped tests are recorded as null and still need verification before integration.

   | Status | Integrator action |
   | --- | --- |
   | `COMPLETE` | Check every DONE claim against the brief, changed files including untracked files, and test evidence. Confirm the CLI succeeded, the lane is clean and offline tests passed. |
   | `PARTIAL` | Review each OPEN item and every ID in `missingRequirements`. Record remaining work before proceeding. |
   | `BLOCKED` | Inspect the constraint, CLI exit, log and `reportError`. Preserve existing work and resolve the cause before another dispatch. |
   | `VERIFICATION_FAILED` | Investigate failed checks and out-of-lane edits. Correct the issue and rerun verification. |

4. Audit the worktree for Unity/Harmony lifecycle bugs, null-safety on Workshop content, zero-GC hot-loop discipline, domain-only naming (no `Phase*`/`Stage*`/`Epic*`/`Bucket*`/`[P#]` in code identifiers, config keys, logs, or UI strings), and scope creep.
5. For minor polish, fix directly in the worktree (or on integration); for substantive rework, write a focused follow-up brief and dispatch again with `-ReuseWorktree`.

### 5. Integrate & Clean Up

1. Commit reviewed work on `codex/<TaskName>` and integrate it on the feature branch.
2. Perform integrator-owned updates on that branch and follow the [repository PR and manual QA rules](../../../AGENTS.md#branch--pull-request-workflow).
3. Run `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-package.ps1` offline.
4. After approved integration, clean up the temporary worktree:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\codex-dispatch.ps1 -TaskName "<short-slug>" -Cleanup -DeleteBranch
   ```
5. Keep live / Automation QA batched for milestone or pre-merge verification only (never inside Codex feature passes).
