---
name: rescribe-review
description: Guide a developer through reviewing ReScribe XML documentation conflicts one by one, investigating the code to provide concrete recommendations and logging resolutions without auto-resolving any conflict without the developer's explicit decision.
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
Run `rescribe --version` and compare it with `metadata.rescribe_version` in this file (`{{RESCRIBE_VERSION}}`). Keep the installed CLI version for resolution logging.
If the installed CLI version differs, tell the developer and suggest updating the skill with `rescribe install-skill` (or `rescribe install-skill --project` if installed at project scope).

### 2. Run `rescribe update` (or `rescribe verify`) `--output-format json` to a Temp File
Choose the command and scope first:
- **Command:** Use `rescribe update --output-format json` by default. If the developer explicitly asks to verify or audit existing comments (e.g., "verify all existing comments"), use `rescribe verify --output-format json` instead (read-only; forces a fresh verification pass and caches the resulting findings).
- **Scope:** If the developer specified paths, pass them. Otherwise check whether there are staged C# files (`git diff --cached --name-only --diff-filter=ACM -- '*.cs'`); if so, pass `--staged` and briefly note to the developer that the review is scoped to staged files. If nothing is staged, scan the whole workspace.

JSON output is often too large for shell stdout buffers. Always redirect stdout to a temporary file in the OS temp directory (never inside the repository) and capture the exit code immediately:

```sh
tmp_json="$(mktemp "${TMPDIR:-/tmp}/rescribe-update.XXXXXX.json")"
rescribe update --output-format json [--staged | PATHS...] > "$tmp_json"
# (Or: rescribe verify --output-format json [--staged | PATHS...] > "$tmp_json")
exit_code=$?
```

*(On Windows PowerShell, write to a temp file under `$env:TEMP` and capture `$LASTEXITCODE`.)*

Read `$tmp_json` selectively (e.g., inspect `summary`, `complete`, and `errors[]` first, then read `findings[]` one item or small slice at a time) rather than dumping the entire file into context.

Handle the exit code strictly:
- **Exit `0`:** Report how many safe documentation edits were applied (`summary.applied_safe`), confirm zero review items remain, delete `$tmp_json`, and stop.
- **Exit `2` (`complete: false` or operational errors):** Surface every item in `errors[]` (`diagnostic_id`, `file`, `member`, `message`) clearly, delete `$tmp_json`, and **stop without editing any source files**.
- **Exit `1` (`findings[]` non-empty):** Proceed to Step 3.

### 3. Review Findings One by One with the Developer
Iterate through `findings[]` one item at a time.

Before presenting a finding:
- Read the source code at `file` (`line`:`column`), including the member implementation, its XML documentation, and nearby context (callers or tests if relevant).
- Treat ReScribe's `evidence` and `recommendation` fields as starting hints only—verify them against the actual code to form your own concrete recommendation and rationale.
- Check whether simplifying the comment is the right resolution: ask whether the flagged claim is an internal mechanic or an overly specific/fragile detail that could change in a valid refactor without breaking callers. If so, consider recommending **Simplify comment** rather than rewriting the doc to match the fiddly detail or changing the code. Keep any simplified wording grounded in the member's core behavioral contract (purpose, key inputs/outputs, meaningful guarantees) rather than collapsing into vague boilerplate or signature restatement.
- Keep `finding_id`, `diagnostic_id`, and ReScribe's raw `recommendation` internally for executing `rescribe accept` and writing the resolution log.

Start each finding with a progress header (`Item <N> of <Total>`, e.g., `Item 3 of 93`), then present **only** these four fields to the developer:
- **Location:** `file` (`line`:`column`) and `member` (`section`)
- **Documented claim:** `claim` (or `message` for `RS2xxx`)
- **Observed behavior:** `observed_behavior`
- **Recommendation:** A concrete recommendation (fix code, update docs, **Simplify comment**, or accept finding), what specifically to change, and why—grounded in the code you read (2–4 sentences; never just ReScribe's enum string). When recommending **Simplify comment**, label it explicitly as **Simplify comment** and include the exact proposed simplified wording (or exact phrase to remove) inline so the developer can approve it at a glance.

Ask the developer whether to accept your recommendation or choose another resolution:
1. **Fix the code** — update the implementation to satisfy the documented contract.
2. **Update the documentation** — revise the XML documentation to match the code (or apply with `rescribe update --allow-unsafe <file>`).
3. **Simplify the comment** — edit the XML documentation directly to remove or generalize an overly detailed or implementation-specific claim so it states only the meaningful behavioral contract (never use `rescribe update --allow-unsafe` for this, as it applies ReScribe's own detailed rewrite).
4. **Accept the finding** (for `RS1001`, when the finding is wrong) — record a committed affirmation:
   ```sh
   rescribe accept <finding_id> --reason "<short developer rationale>"
   ```

Wait for the developer's explicit decision, execute the chosen action, and log the resolution (Step 4) before moving to the next finding.

### 4. Log Each Resolution for Prompt Analysis
To help improve ReScribe's prompts over time, append a JSONL record to `~/.rescribe/review-log.jsonl` (creating `~/.rescribe/` if it does not exist) after each finding is resolved:

- **Developer accepts your recommendation:** Log automatically using your `agent_reasoning` as `resolution_reasoning` (including any extra note or caveat the developer added).
- **Developer chooses a different action and gives a reason:** Log automatically using the developer's reason as `resolution_reasoning`.
- **Developer chooses a different action without giving a reason:** Ask whether they want to capture this resolution in `~/.rescribe/review-log.jsonl` for future analysis. If yes, ask for the reason and log it; if no, skip logging this finding.
- For `simplify_comment` resolutions, briefly note in `resolution_reasoning` what kind of over-detail was removed (e.g., internal mechanic vs. overly specific behavioral edge case) so future prompt analysis is actionable.

Append one JSON object per line with these fields:
```json
{
  "timestamp": "2026-01-01T00:00:00Z",
  "rescribe_version": "0.1.0",
  "repo": "repo-name",
  "file": "path/to/File.cs",
  "member": "Namespace.Type.Member",
  "section": "summary",
  "finding_id": "f-9a3c1e4b",
  "diagnostic_id": "RS1001",
  "documented_claim": "...",
  "observed_behavior": "...",
  "rescribe_recommendation": "likely_defect",
  "agent_recommended_action": "fix_code | update_docs | simplify_comment | accept_finding",
  "agent_reasoning": "...",
  "user_action": "fix_code | update_docs | simplify_comment | accept_finding | skipped",
  "followed_agent_recommendation": true,
  "resolution_reasoning": "..."
}
```
*(Use `null` for `finding_id` or `rescribe_recommendation` when absent from the finding.)*

### 5. Final Verification
Delete `$tmp_json`. After all reviewed findings have been resolved according to the developer's decisions, run `rescribe check` with the same scope used in Step 2:
```sh
rescribe check [--staged | PATHS...]
```
Confirm exit code `0` and summarize all code edits, documentation edits, recorded affirmations, and logged resolutions.
