---
name: rescribe-review
description: Guide a developer through reviewing ReScribe XML documentation conflicts one by one, presenting evidence and recommendations without auto-resolving any conflict without the developer's explicit decision.
metadata:
  rescribe_version: "{{RESCRIBE_VERSION}}"
---

# ReScribe Review Workflow

Use this skill when the developer asks to review ReScribe documentation findings or resolve contract conflicts surfaced by `rescribe update` or `rescribe check`.

## Mandatory Guardrail

**NEVER autonomously resolve a contract conflict (`RS1001`) to make checks pass.**
Do NOT edit code, edit XML documentation, run `rescribe update --allow-unsafe`, or run `rescribe accept` for any finding until the developer explicitly chooses the resolution for that finding.

## Workflow

### 1. Check CLI Version Alignment
Run `rescribe --version` and compare it with `metadata.rescribe_version` in this file (`{{RESCRIBE_VERSION}}`).
If the installed CLI version differs, tell the developer and suggest updating the skill with `rescribe install-skill` (or `rescribe install-skill --project` if installed at project scope).

### 2. Run `rescribe update --output-format json`
Run:
```sh
rescribe update --output-format json [PATHS...]
```

Handle the exit code strictly:
- **Exit `0`:** Report how many safe documentation edits were applied (`summary.applied_safe`) and confirm zero review items remain. Stop here.
- **Exit `2` (`complete: false` or operational errors):** Surface every item in `errors[]` (`diagnostic_id`, `file`, `member`, `message`) clearly and **stop without editing any source files**.
- **Exit `1` (`findings[]` non-empty):** Proceed to Step 3.

### 3. Review Findings One by One with the Developer
Iterate through `findings[]` one item at a time. For each finding, present:
- **Location:** `file` (`line`:`column`) and `member` (`section`)
- **Finding ID:** `finding_id` (if `RS1001`) and `diagnostic_id`
- **Documented claim:** `claim` (or `message` for `RS2xxx`)
- **Observed behavior:** `observed_behavior`
- **Evidence:** `evidence`
- **ReScribe recommendation:** `recommendation` (`likely_defect`, `likely_intentional_change`, or `uncertain`)

Ask the developer which resolution they want for this item:
1. **The code is wrong** — fix the implementation to satisfy the documented contract.
2. **The documentation is wrong** — update the XML documentation (or apply with `rescribe update --allow-unsafe <file>`).
3. **The finding is wrong** (for `RS1001`) — record a committed affirmation:
   ```sh
   rescribe accept <finding_id> --reason "<short developer rationale>"
   ```

Wait for the developer's explicit decision before executing the chosen action, then move to the next finding.

### 4. Final Verification
After all reviewed findings have been resolved according to the developer's decisions, run:
```sh
rescribe check [PATHS...]
```
Confirm exit code `0` and summarize all code edits, documentation edits, and recorded affirmations.
