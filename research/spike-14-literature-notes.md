# Spike 14 — Part 2: Targeted Literature & Known-Solutions Notes

**Related spike:** [spike-14-comment-quality-and-judge.md](spike-14-comment-quality-and-judge.md)  
**Related hard problem:** Problem 14 in [hard_problems.md](hard_problems.md)

## 1. API Documentation Quality Studies & Dual-Audience (Human + Coding Agent) Criteria

- **Knowledge types & failure modes (Maalej & Robillard, 2013; Uddin & Robillard, 2015; Aghajani et al., ICSE 2019):**
  - Empirical taxonomies of API documentation issues show that developers struggle most with **missing behavioral constraints** (preconditions, edge cases, error/exception conditions, state-transition ordering) and **information overload** (bloated, unstructured prose that hides the contract).
  - Practitioner survey evidence (Hu et al., ICSE 2022, cited in ReScribe's Problem 2 survey) shows >88% of developers prioritize **non-obvious information beyond what is visible in the signature**, **content adequacy**, and **conciseness**, while ranking raw lexical overlap lowest.
- **Coding agents as first-class doc consumers (2025–2026 empirical studies):**
  - **Doc2OracLL (FSE 2025)** and **ISSTA 2026 ("misguidance effect")** show that exposing buggy implementation bodies to test-generating agents steers tests toward legitimizing defects; concise specification-style docstrings mitigate misguidance and improve fault detection by 10–20%.
  - **Documentary (FSE 2026)** and **SWD-Bench (2026)** show that behavioral completeness in documentation directly drives downstream agent task completion, but pure code-equivalence documentation is too verbose for routine inline XML `<summary>` blocks — confirming ReScribe's core trade-off: **maximize behavioral contract coverage per 100 tokens**.
  - **Agent context economics:** Coding agents suffer from constraint decay and context-window bloat when docs are vague or padded with narrative fluff. Crisp, unambiguous contract statements (exact bounds, nullability/empty return semantics, exact exception types, state mutations) help agents far more than conceptual storytelling.

## 2. Generation Strategies That Avoid Code Narration

| Strategy | Mechanism | Known Strengths | Known Weaknesses |
|---|---|---|---|
| **A. Single-pass rubric + contrasting few-shot** | One structured prompt embedding explicit quality rules and 2–3 paired bad-vs-good C# examples (showing code narration vs. contract prose). | Lowest latency & cost; Su & McMillan (2024–2025) and prompt-engineering studies show contrasting few-shot exemplars strongly steer LLMs away from line-by-line narration toward design/contract level. | Can still miss subtle edge cases on dense methods or slip back into mentioning internal data structures on long bodies. |
| **B. Two-step structured effect extraction (IR → Prose)** | Step 1 extracts an intermediate representation (IR) of preconditions, postconditions, state mutations, external side effects, and exceptions as JSON (ignoring internal mechanics). Step 2 realizes concise XML doc from the IR + signature only (or IR + code). | Explicitly separates *contract extraction* from *prose realization*; naturally strips internal implementation mechanics when Step 2 realizes from the IR + signature. | Doubles latency and input tokens; risk of lossy compression or over-verbose prose if Step 2 mechanically enumerates every extracted IR field ("checklist bloat"). |
| **C. Generate + Cheap Per-Dimension Judge + Bounded Regen** | Run A; then run a fast/cheap judge scoring each rubric dimension (`PASS`/`FAIL` + one-line critique). If any dimension fails, regenerate with only the failed dimensions & critiques (max 1–2 retries). | Directly aligns with **CodeDoc (2026)** and **Self-Refine (Madaan et al., 2023)** multi-aspect critique loops while keeping the happy path cheap (1 gen + 1 cheap judge call when pass-1 succeeds). | Vulnerable to documented judge failure modes (below): false-fail nitpicking, verbosity creep, self-bias, and critique-induced hallucination. |

## 3. Generator–Critic / Cheap-Judge + Bounded-Regen Literature Findings

- **Self-Refine (Madaan et al., NeurIPS 2023) & CodeDoc (2026):**
  - Multi-aspect, actionable feedback outperforms generic "is this good?" critiques.
  - Most genuine gains occur on **iteration 1**; diminishing returns and drift set in rapidly after 1–2 retries, justifying a strict cap of 1–2 regens.
- **Why intrinsic self-correction fails (Huang et al., ICLR 2024 — *"Large Language Models Cannot Self-Correct Reasoning Yet"*):**
  - Without external ground truth or clear, checkable rubric criteria, a critic primed to find flaws exhibits **critique hallucination** ("penalty for perfection") — fabricating faults in already-good outputs and causing quality degradation over iterations.
  - Mitigation for ReScribe:
    1. Give the judge the **exact source code + dependency context** as ground truth (not blind prose critique).
    2. Use **binary (`PASS`/`FAIL`) per-dimension criteria** with explicit fail triggers and an explicit instruction that `PASS` is the expected verdict unless a concrete trigger fires.
    3. Keep deterministic structural checks (XML well-formedness, `<param>`/`<typeparam>` name matching, bare `Task` `<returns>` ban) **out of the LLM judge** and in Roslyn/code (Layer 1 deterministic gate).
- **LLM-as-a-Judge biases & architecture (JudgeBench, Anthropic eval guidance, Hamel Husain, 2024–2026):**
  - **Binary > Likert:** Fine-grained 1–5 scales suffer threshold drift; binary pass/fail per orthogonal dimension yields much higher agreement and cleaner regen triggers.
  - **Verbosity bias / creep:** LLM judges systematically reward longer text; during regen, generators asked to "fix missing details" often bloat the comment or invent plausible-sounding guarantees to appease the critic. *Spike 14 must explicitly measure token growth and hallucination rate across regen iterations.*
  - **Self-enhancement bias:** Using the exact same model to judge its own prose can over-pass; using a distinct cheap model (or checking cross-model agreement vs. human audit) tests whether a cheap judge is actually reliable enough to gate regens.
  - **Batched single-call vs. parallel per-dimension calls:** Anthropic's evaluation guidance notes isolated per-dimension calls reduce halo effects, while batching all 5 binary checks into a single structured JSON call cuts prompt-token overhead by ~4–5×. *Spike 14 will directly benchmark both batched and per-dimension judge modes on latency, cost, and agreement!*
