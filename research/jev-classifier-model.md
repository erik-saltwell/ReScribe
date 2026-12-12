# Jev (TypeSafe AI): what it is, best practices, and use cases

Research date: 2026-12-09. Covers `jev-1.13.0`, the current pinned version as of these sources.

**Evidence caveat:** Most speed, cost, and accuracy figures come from TypeSafe itself or from third-party articles relaying vendor claims. The only independent evaluations found are two arXiv papers (2610.06625, 2610.17820), and only their abstracts were reviewed. Treat vendor numbers as unverified until measured on our own data.

## 1. What Jev is

Jev is a **classification model that does not generate text**, released by TypeSafe AI (San Francisco) in September 2026. TypeSafe calls it the first of its "System One" models: fast decision models meant to sit beside slower, generative LLMs.

- **Input:** a *state* (text, JSON, or images) plus a set of typed *questions* about that state.
- **Output:** one typed answer per question, each with probabilities. It never returns prose, explanations, or free-form JSON.
- **Architecture:** TypeSafe says it is transformer-based but not an LLM and not autoregressive. The architecture is otherwise unpublished. One paper reports a bidirectional encoder with marker tokens for state, options, and criteria, but this cannot be checked.
- **Training:** TypeSafe describes "reinforcement learning for calibrated decisions" (RLCD), aimed at making a stated probability match how often the answer is correct.
- **Parallel questions:** All questions in a request are evaluated independently and in parallel against the same state. TypeSafe says adding questions barely changes latency and that more questions do not degrade each other.

### Question types

| Type | Purpose | Criteria shape | Answer |
|---|---|---|---|
| `noul` | Yes/no | `{ true: "...", false: "..." }` | `noul`: the probability of yes (0–1). No separate `confidence`, because the probability *is* the answer. 0.5 means an even split, not "medium". |
| `choice` | Pick one of N labels (up to ~255; the cookbook says reliable to ~240) | Object mapping each label to a description | `choice`, `confidence`, and `probabilities` over all labels (sums to 1) |
| `score` | Position on an ordered scale | Ordered array of level descriptions | `score`, a probability-weighted position that can be fractional (e.g. 0.14/0.86 on levels 1/2 gives 1.86), plus `confidence`, `legend`, and `probabilities` |
| `box` | Find a region in an image (beta/experimental) | Instructions | `top`, `bottom`, `left`, `right` on a 0–1 scale, plus `confidence` |

`confidence` is **not** the top probability. It measures how decisive the model was among the options you gave it, not whether the answer is correct. Example responses show confidence 0.94 against a top probability of 0.95, and 0.8 against 0.87.

### API

- Endpoint: `POST https://api.typesafe.ai/v1/systemone`, with `Authorization: Bearer <API_KEY>`. There is also `GET /v1/models`. No OpenAI-compatible chat endpoint is documented.
- Request: `{ model, state, assets?, questions: { <id>: { type, instructions, criteria } } }`.
- Response: `{ model, answers: { <id>: ... }, usage: { input_tokens, output_tokens } }`.
- Images: PNG or JPEG as base64 or data URLs. Remote URLs are not downloaded.
- Model ids: aliases `jev-latest` and `jev-preview` (which runs ahead of latest), or a pinned version such as `jev-1.13.0`.
- Context: 32k tokens per Cloudflare's listing. Other sources say a request must fit in 64k (32k of state plus the longest question). The sources don't reconcile these.
- Rate limits: about 80 requests/s and 100k tokens/s (dynamic). HTTP 429 is retried by the official SDKs.
- Data handling: zero data retention per Cloudflare's listing. Everything sent as state, including tool arguments in agent integrations, goes to TypeSafe.

### Pricing

$0.042 per million **input** tokens. Output tokens and cached input are free.

### Availability and integrations

- Official SDKs: Python and JavaScript/TypeScript (`@typesafe-ai/sdk`) only.
- LangChain (`langchain-typesafe`): `TypeSafeClassifier`, plus beta middleware: `ModelRouterMiddleware` (routes a user message to a named model) and `AutoModeMiddleware` (blocks risky tool calls outright rather than asking for approval).
- Pydantic AI: model string `typesafe:jev-latest`. A `FallbackModel` hands uncertain decisions to an LLM, tuned with `decision_boolean_threshold` and `decision_route_threshold`.
- Cloudflare Workers AI and AI Gateway (`typesafe/jev`), and Vercel AI Gateway.
- New signups were reportedly paused in late October 2026 because of demand.

## 2. Performance

### Vendor claims

- Accuracy: 67% across four internal datasets (labeled by frontier LLMs), roughly equal to GPT-5.6 Terra and Claude Sonnet 5. Only internal datasets were used.
- Cost: about $0.0007 per example, against $0.06 (Terra) and $0.12 (Sonnet).
- Speed: about 194× faster than unspecified LLMs. End-to-end latency 70–500 ms depending on input length.

### Independent and practitioner evidence

- **Speed and cost in practice:** An analysis of 12,759 launch-week posts found a median user-reported speedup of **~7×**, median cost saving of **~30×**, and median latency of **~76 ms** (upper quartile 270 ms). A Vercel engineer reported a safety classifier running 5–18× faster than the LLM it replaced.
- **Political-science replications (arXiv 2610.06625):** Across seven tasks, Jev matched or came close to GPT-6 Luna and Qwen3.8-27B. There was **no cost advantage over GPT-6 Luna at OpenAI batch prices**. With each question asked once, Jev's probabilities were better calibrated than GPT-6 Luna's token probabilities, but not consistently better than Qwen3.8-27B's. The authors conclude that, unless speed matters, Jev's main advantage is that its probabilities are easy to read.
- **Adversarial comparison (arXiv 2610.17820):** Four tasks (input moderation, prompt-injection detection, routing, phishing), 50 attack variants from 13 families, compared with GPT and GLM judges, Llama Guard 3, and Prompt Guard 2.
  - Input moderation: the most robust system tested. None of 8 forgeries of its structured input bypassed it. A framing attack bypassed 9% of its blocks, against 56% for GPT-6 Astra.
  - Phishing: caught only 62% unattacked, against 77–81% for the GLM judges, and forgeries bypassed 19–29% of its flags.
  - Fastest judge tested, but the highest false-positive rate: 27% of benign requests flagged.
  - Conclusion: robust on tasks with a clear rule to check, weaker on tasks that need an overall judgment.
- **Practitioner reports:** One CTO found Gemini slightly more accurate on email classification but 10–20× more expensive, and valued Jev for being the only option that returns a real probability.

## 3. Strengths

1. **Typed output.** It cannot return an invalid type, so there is no JSON parsing, schema repair, or retry on malformed output.
2. **Usable probabilities.** Every answer carries a probability distribution, which makes thresholds, abstention, and cascades straightforward.
3. **Cheap to ask many questions.** Questions run in parallel and output is free, so asking ten questions costs about the same as asking one.
4. **Fast.** Tens to hundreds of milliseconds per request in practice.
5. **Robust on clear-rule tasks.** Strong resistance to prompt-style attacks on moderation-type checks.

## 4. Weaknesses and limitations

1. **No generation.** It cannot write, summarize, explain its reasoning, or plan. Every answer is an unexplained number.
2. **Weak at counting, arithmetic, and date comparison.** TypeSafe's own "jaggedness" page for jev-1.13 lists these. Dates are read as text.
3. **Weaker on holistic judgment.** Phishing results show lower recall and more exposure to attack than LLM judges on tasks without a crisp rule.
4. **Accuracy is mid-tier-LLM level, not better.** The advantage is speed, cost, and readable probabilities, not correctness.
5. **"Can't hallucinate" is overstated.** It can still return a *wrong* value of the *right* type. Deciding what to do with a 0.5 falls to the caller.
6. **Confidence needs calibrating on your own data.** `confidence` is not accuracy, and Noul thresholds don't carry over to an equivalent yes/no `choice`.
7. **Accuracy drops with more state.** Large, noisy inputs dilute it.
8. **English is primary.** Other languages work less well.
9. **A `choice` always picks something,** even when no label fits.
10. **Vendor risk.** A single young vendor, closed architecture, moving aliases, and paused signups.

## 5. Best practices

1. **One judgment per question.** Split compound questions and combine the answers in code. Avoid inverted phrasing such as "is this free of spam?".
2. **Ask everything at once.** Because questions run in parallel and output is free, put every question you might need about an item into one request, and ignore the answers you don't use.
3. **Pick the right type:**
   - multi-label tagging: one `noul` per tag, not one `choice`;
   - ordered judgments: `score`, not `noul`;
   - mutually exclusive categories: `choice`, always with an `other` label.
4. **Describe score levels as situations, not degrees.** Avoid "somewhat" and "very". In one example, bare "0/1/2" levels gave a score of 0.55 at 0.33 confidence, while levels describing situations gave 0.0 at 1.0 confidence.
5. **Write strong label descriptions.** Keep instructions and criteria consistent. For stubborn cases use structured label fields (`what`, `not_for`, `examples`). In TypeSafe's Score guide, adding one relevant example moved a result from 1.43 at 0.35 confidence to 1.03 at 0.96.
6. **Send only the state the questions need.** Less state means better accuracy.
7. **Keep math, counting, and date logic in code.** Where counting is needed, ask one `noul` per item and sum in code.
8. **Walk hierarchical taxonomies level by level,** with one `choice` per level (or beam search).
9. **Calibrate before trusting thresholds.** Hand-label 50–100 representative items, pin the version, measure accuracy at a range of confidence thresholds, and start conservatively.
10. **Pin the model version** (e.g. `jev-1.13.0`) once thresholds are tuned. `jev-latest` and `jev-preview` move.
11. **Scrub sensitive data** from state before sending it.

## 6. Use cases

### Good fits

- **Routing:** send a request to the right model, queue, team, or workflow.
- **Gating and guardrails:** input moderation, prompt-injection screening, risky tool-call blocking. These are clear-rule checks where the adversarial evidence is strongest.
- **Triage and tagging at volume:** support tickets, comments, filings, research-coding tasks such as the political-science replications.
- **Cascades:** Jev decides the easy, high-confidence cases; uncertain ones (by calibrated probability) go to an LLM.
- **Many cheap checks per item:** checklists of yes/no criteria evaluated in one call.
- **Grading and evaluation:** rubric scoring with `score` questions, where an explicit probability is useful.

### Poor fits

- Anything that needs generated text, explanations, or code.
- Holistic, judgment-heavy classification where no clear rule exists (phishing-like tasks), unless backed by an LLM or human.
- Tasks dominated by arithmetic, counting, or date comparison.
- Agentic, multi-step reasoning.
- Workloads where batch LLM pricing already makes cost a non-issue and speed doesn't matter.

## 7. Possible relevance to ReScribe

Some ReScribe decisions are already typed classifications:

- judging each documentation claim `Supported` / `Contradicted` / `Unverifiable`, which would be a `choice`;
- classifying proposed edits `safe_additive` / `safe_structural` / `contract_change`, another `choice`.

Calibrated probabilities would fit ReScribe's evidence-gated, abstain-when-unsure policy (see `05 Handling uncertainty and intent–implementation conflicts.md`). However:

- these judgments require reasoning about code behaviour, which is closer to the holistic tasks where Jev is weak than to clear-rule checks;
- Jev cannot draft XML documentation text or propose edits.

At most, Jev could serve as a cheap pre-filter or second opinion in front of the LLM, for example flagging members whose existing docs clearly need no change. It would not replace the LLM, and it would need a calibration set before any threshold is trusted. Any deterministic safety guard (such as `DeterministicEditGuard`) should stay authoritative regardless.

## Sources

- TypeSafe docs: https://docs.typesafe.ai/ (SDKs: https://docs.typesafe.ai/sdk.md; API: https://docs.typesafe.ai/api/system-one.md)
- LangChain TypeSafe provider: https://docs.langchain.com/oss/python/integrations/providers/typesafe
- Pydantic AI TypeSafe model: https://pydantic.dev/docs/ai/api/models/typesafe/
- Cloudflare Workers AI, Jev: https://developers.cloudflare.com/ai/models/typesafe/jev/
- Flavio Copes, "How to classify text with Jev" (third-party tutorial): https://flaviocopes.com/jev-classify-text/
- MindStudio, "What is the Jev classifier model" (third-party explainer): https://www.mindstudio.ai/blog/what-is-jev-classifier-model
- The Batch, "Models Built to Do One Thing Well" (2026-09-25): https://www.deeplearning.ai/the-batch/models-built-to-do-one-thing-well
- InfoQ, "TypeSafe AI Jev released" (2026-10-01): https://infoq.com/news/2026/10/typesafe-ai-jev-released
- Denney & DiGiuseppe, "JEV versus LLMs: Accuracy, Cost and Calibration on Seven Political Science Replications": https://arxiv.org/abs/2610.06625
- Li et al., "Same Attack, Different Judge": https://arxiv.org/abs/2610.17820
- Roitman, "The Hitchhiker's Guide to System 1 Models": https://arxiv.org/abs/2610.33775
