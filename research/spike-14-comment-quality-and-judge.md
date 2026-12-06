# Spike 14: Defining Comment Quality, Rubric-Guided Generation, and Cheap Judge + Bounded Regen Loops

**Related hard problem:** Problem 14 in [hard_problems.md](hard_problems.md)  
**Related product brief:** [rescribe-product-brief.md](../rescribe-product-brief.md) (§5 Documentation quality principles, §10 Success criteria)  
**Related evaluation suite:** Problem 2 in [hard_problems.md](hard_problems.md)  
**Status:** Completed (see [spike-14-quality-rubric.md](spike-14-quality-rubric.md), [spike-14-literature-notes.md](spike-14-literature-notes.md), and [spike-14-decision-memo.md](spike-14-decision-memo.md))

## Goal

1. Establish a concrete, crisp **quality rubric** defining what makes a C# XML documentation comment genuinely high quality for both human developers and coding agents.
2. Explore — both as a V1 design decision and for technical edification — **judging each rubric dimension independently with a cheap, fast LLM judge** and running a **bounded regeneration loop** (max 1–2 retries with targeted critique) when a generated comment fails quality.
3. Measure whether rubric-judged regeneration materially improves documentation quality over single-pass or two-step generation, and at what latency and token cost.

## Part 1: Collaboratively Define the Quality Rubric

Before running experiments, refine and lock a working qualitative rubric grounded in [rescribe-product-brief.md](../rescribe-product-brief.md) (§5) with clear pass/fail criteria and concrete good/bad C# examples for each dimension:

1. **Observable effects over implementation details:** Describes *what* the member accomplishes, returns, mutates, throws, or triggers externally — never *how* it is implemented (no data structures, loop mechanics, private helper calls, or internal caching).
2. **Highest useful level of abstraction:** Captures the behavioral contract at the right level for callers and coding agents without drifting into either line-by-line narration or vague hand-waving.
3. **Minimum sufficient detail (no signature restatements or filler):** Every sentence adds information not already obvious from the member name, parameter names, and types. Concise and economical for agent context windows.
4. **Evidence-grounded accuracy:** Every claim is supported by visible code/context; zero invented guarantees (no guessed thread-safety, ordering, caching, or exception promises).
5. **Black-box testability:** Communicates the meaningful input expectations, outputs, edge cases, and failure modes a coding agent needs to write unit tests without reading the method body.
6. **Refactor stability:** Would remain accurate unchanged if the implementation were cleanly refactored while preserving external behavior.
7. **Member-kind & XML conventions:** Appropriate phrasing and tags for methods, `async Task<T>` vs. bare `Task`, properties, indexers, constructors, records, and types.

*(During the spike, refine these dimensions, cut overlaps, and pair each dimension with a concrete C# "pass" and "fail" example.)*

## Part 2: Targeted Research (Known Solutions & Literature)

Survey and distill practical findings on:

1. **API documentation quality studies & rubrics:** Empirical criteria for useful API docs (and what actually helps vs. hurts coding agents consuming docs).
2. **Generation strategies that avoid code narration:**
   - Single-pass rubric-guided prompting (with contrasting good/bad few-shot examples).
   - Two-step structured extraction (extract observable preconditions, postconditions, state mutations, side effects, and failure modes → realize into concise XML prose).
3. **Generator–Critic / Cheap-Judge + Bounded-Regen patterns:**
   - Evidence from systems like CODEDOC (2026), Self-Refine, and multi-aspect LLM-as-a-judge evaluations.
   - Per-dimension binary/categorical judging (`PASS / FAIL` + one-line critique per rubric dimension) vs. single holistic judge prompt: precision, self-bias (same model vs. cheap distinct model), failure modes (nitpicking, verbosity creep, or inventing details to satisfy the judge), and convergence within 1–2 retries.

## Part 3: Hands-On Spike & Experiment

Build a small experiment on ~12–15 diverse C# members (reusing or seeding the Problem 2 evaluation suite), including:
- Data-processing methods with internal helpers, LINQ, and caching
- Stateful coordinators with external side effects / injected interfaces
- Thin wrappers and explicit interface implementations
- Properties, indexers, constructors, and `async Task` / `Task<T>` methods
- Edge-case boundary/validation methods (e.g., inclusive bounds, null handling, exceptions)

### Compare Three Generation Pipelines

| Pipeline | Mechanism |
|---|---|
| **A. Single-pass rubric prompt** | One call with the quality rubric + contrasting good/bad C# examples. |
| **B. Two-step effect extraction** | Step 1: extract observable effects/contracts as structured JSON (ignoring mechanics). Step 2: draft concise XML doc from those effects. |
| **C. Generate + Cheap Per-Dimension Judge + Bounded Regen** | Generate (A), then run a fast/cheap judge model checking **each rubric dimension** (`PASS / FAIL` + short reason). If any dimension fails, regenerate with the specific failed dimensions + critiques fed back (capped at **max 1–2 regens**). |

### Measurements & Technical Questions to Answer

1. **Quality outcomes (human review + Problem 2 suite metrics):**
   - Claim coverage (key behavioral claims captured)
   - Unnecessary / implementation-detail claims (count)
   - Incorrect or invented claims (count — check whether regen ever *causes* hallucinated guarantees!)
   - Conciseness (claim coverage per 100 tokens)
   - Downstream black-box testability (can a test-writing agent catch a planted defect from signature + generated doc alone?)
2. **Judge & regen mechanics (technical edification):**
   - **First-pass pass rate:** How often does Pipeline A already pass all rubric dimensions?
   - **Per-dimension failure breakdown:** Which rubric dimensions fail most often on pass 1 (e.g., implementation-detail leakage vs. missing edge case vs. signature restatement)?
   - **Regen effectiveness:** When a regen triggers, what fraction genuinely improves vs. stays flat vs. regresses? Does regen #2 add value over regen #1?
   - **Judge reliability:** How well does the cheap judge agree with human judgment on each dimension? (False fails = wasted regens; false passes = missed low-quality docs.)
   - **Cost & latency overhead:** Total tokens and wall-clock time per member for A vs. B vs. C (and whether per-dimension judging should be batched into one structured cheap-model call vs. parallel single-dimension calls).

## Exit Outcome

1. A finalized **V1 Documentation Quality Rubric** (dimensions + concrete pass/fail examples).
2. A clear decision memo recommending the V1 generation pipeline (A, B, C, or a hybrid) backed by measured quality, latency, and cost data — ready to record as **Agreed (V1)** under Problem 14 in [hard_problems.md](hard_problems.md).
