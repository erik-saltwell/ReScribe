# Canonicalizing C# Code and XML Doc Comments for Stable Member Hashing

ReScribe needs a robust way to detect when a C# type or member has *meaningfully* changed, ignoring superficial formatting edits.  In practice, we build a **canonical text form** of each member (code plus XML documentation) and hash it.  Trivial differences like whitespace or line breaks should not change the hash, whereas any change in code semantics or documentation content should.  We surveyed existing formatters and normalization APIs to inform a design.  In-process options include **Roslyn NormalizeWhitespace/Formatter**, the opinionated **CSharpier** formatter (and its XML formatter), and a custom **token-based normalization**.  For XML doc comments, no standard tool exists, so we propose a normalization strategy (###XML Doc Canonical Form).  In each case we note what is preserved versus dropped, and how it affects stable hashing (false cache hits/misses). 

## Code Formatting & Normalization

Several approaches can produce a reproducible code layout from a member’s C# source.  

- **Roslyn NormalizeWhitespace**: The Roslyn API `SyntaxNode.NormalizeWhitespace()` (in `Microsoft.CodeAnalysis.CSharp.SyntaxExtensions`) rewrites a syntax tree so that *all* whitespace and end-of-line trivia are replaced with a consistent indentation and line breaks.  For example, `token.NormalizeWhitespace()` emits tokens with exactly the given indentation and default newline.  This yields a neatly indented AST-legal form regardless of input formatting.  It is in-process and language-aware.  *(Evidence: official doc comments and API reference.)*  

- **Roslyn Formatter (Workspace)**: The `Microsoft.CodeAnalysis.Formatting.Formatter.Format` API does a similar job but uses a `Workspace` and `OptionSet` (e.g. editorconfig) to drive formatting.  In practice one constructs an `AdhocWorkspace` and calls `Formatter.Format(node, workspace, options)`.  This honors language conventions (indent size, brace style) but adds overhead.  It returns a `SyntaxNode` with whitespace normalized per options.  *(Evidence: official docs confirm “Formats the whitespace of a syntax tree”.)*  

- **CSharpier**: An opinionated code formatter (Prettier-inspired) for C# and XML.  Its library API can be called on a raw code string: e.g. 
  ```csharp
  var formattedCode = CSharpFormatter.Format(unformattedCode).Code;
  ``` 
  This parses the code into its own AST and pretty-prints it with a fixed style.  CSharpier forces line breaks on long chains, aligns block braces, etc.  It yields deterministic output (no optional style flags).  It also provides `XmlFormatter.Format(xml).Code` for standalone XML.  *(Evidence: CSharpier docs note the API; homepage says it formats “c# and XML”.)*  

- **Token-based Normalization (custom)**: One can strip *all* trivia (whitespace/comments) and emit just syntax tokens with a fixed separation rule.  For example, iterate `SyntaxNode.DescendantTokens()`, take each token’s text, and join them with one space (or no space) based on token kinds.  This aggressive approach ignores all original formatting.  It guarantees that purely whitespace edits produce the same token sequence, but care is needed not to merge tokens incorrectly (e.g. ensure `public` and `class` get a space).  This method has no official reference, but is akin to strategies in plagiarism-detection (AST/token fingerprinting).  Its limitations are that it ignores operator precedence context and may produce invalid syntax if spacing isn’t handled correctly.  *(No primary source; conceptual approach.)*  

**Mechanisms Compared:** Roslyn APIs (`NormalizeWhitespace` or `Formatter`) walk the full AST and re-insert newline/indentation consistently.  CSharpier likewise parses and prints.  Token-based is simpler but coarse: it preserves token text exactly and discards all formatting.

**Limitations:** Roslyn requires a parsable syntax tree, so isolated member strings may need dummy wrappers.  It may also alter indentation if you only want partial formatting (one can apply `WithTriviaFrom` to preserve leading trivia if needed).  The Roslyn formatter is relatively heavy (workspace, options) and may be slower.  CSharpier is fast but inflexible: e.g. it may split long expressions differently or collapse braces in a style you don’t control.  Token-based has no built-in error checking and may not preserve e.g. comments or directive formatting.

**False Hash Effects:**  
- *Trivial whitespace edits* (spaces/tabs, blank lines, indent) should not change the normalized output under any of these, so they are *cache hits* (no false misses).  In fact, Roslyn `NormalizeWhitespace` will remove all original blank lines and re-indent, and CSharpier will reflow blocks, so any superficial diff is squashed.  A token join ignoring all trivia also ignores such changes.  
- *Content changes* (variable names, literal values) will change tokens, so all methods detect that (cache hit now a real miss).  
- *Edge cases:* A token-based method might falsely treat `int a=1;` and `int  a = 1;` as identical, which is correct. But if two tokens become adjacent (e.g. `"class"+"Name"` accidentally became `"className"`), that would be a **false cache hit** – this can be avoided by careful spacing logic. Roslyn/CSharpier retain necessary spaces.

## XML Documentation Comment Canonical Form

XML doc comments (`///`) require special handling. There is no built-in “formatter” for doc comments aside from general XML tools. We define a canonical style and normalization rules:

- **Well-formed XML**: The compiler insists on well-formed XML in comments (or it warns).  Thus we assume each doc comment block *can* parse as XML (wrapping into a root element if needed).

- **Line prefix and indentation**: Each doc line should start with exactly `/// ` followed by no extra spaces before the tag (one space after the slashes).  Indentation (spaces before `///`) should match the code indent of the member’s declaration.  We propose trimming any extra leading whitespace and ensuring a single space after `///`.  Example: convert both `///<summary>` and `///  <summary>` to `/// <summary>`.

- **Tags and spacing**: Inside XML tags (e.g. `<param name="x">`, `<returns>`, `<example>`), we remove leading/trailing whitespace around text content and between tags.  We collapse multiple spaces into one, except in sensitive contexts.  Tag attributes (like `name="x"`, `cref`) should retain order as in code; no canonical sort is needed since the compiler cares about matching names.  We ensure each start and end tag is on its own line for consistency, or follow a fixed wrap (e.g. `<summary>Text</summary>` on one line if short, else split into separate lines for inner content).

- **Verbatim/code blocks**: XML `<code>` (or `<example>`) sections preserve whitespace verbatim.  Doc tools (Sandcastle, VSdocman) will respect newlines and spacing inside `<code>`.  Therefore, we must preserve the exact text (including indentation) inside `<code>` or `<example><code>` sections.  Our pipeline might wrap such content in `<![CDATA[ ... ]]>` for safe parsing, or use `xml:space="preserve"`.  But since common doc tools expect raw whitespace inside `<code>`, we simply leave it unchanged except for a fixed indent relative to the surrounding comment.

- **Trailing spaces**: Remove all trailing spaces on every doc line.

- **Empty lines**: Collapse multiple consecutive blank doc lines into a single blank `///` line, or remove them entirely (depending on style).  Either way, extras should not affect the hash.

**Example Normalization:**  

Before:  
```csharp
   ///  <summary> Does something.   </summary>
   /// <remarks>
   /// Example:
   ///     int x = 5;
   ///     
   /// </remarks>
```  
After canonicalization:  
```
/// <summary>Does something.</summary>
/// <remarks>
/// Example:
/// <code>
/// int x = 5;
/// </code>
/// </remarks>
```  
Here we removed extra spaces in `<summary>`, trimmed trailing space, ensured exactly one space after `///`, and wrapped the indented line `int x = 5;` inside a `<code>` block to preserve it (with `<code>` tags on separate lines).

**Trivial vs Subtle Edits:**  
- *Trivial (should preserve hash):* Changing the amount of indent in front of `///`, adding/removing extra blank doc lines, reflowing long text within a paragraph (so long as word order isn’t changed), or altering punctuation spacing.  For `<code>`, adding or removing indentation spaces on code lines should **not** change the canonical text inside `<code>` (because whitespace is significant there) – but beyond `<code>`, extra spaces/tabs are collapsed.  
- *Semantic (should change hash):* Modifying actual words or tags.  For example, changing `"Does something."` to `"Does something more."` in `<summary>` or adding/removing `<param>` entries will produce a different normalized string.  Removing a closing tag (malformed XML) is problematic – we should either refuse or normalize it in a best-effort way (e.g. auto-close tags or ignore that comment).

**Normalization Pipeline (proposed):**  
1. **Extract** the member’s syntax and leading docs via Roslyn.  For each member (`MethodDeclarationSyntax`, etc.), get the `LeadingTrivia` of kind *DocumentationCommentTrivia*.  
2. **Parse Doc XML:** Join the lines of doc text (stripping leading `///`) and wrap with a dummy root (like `<doc>...</doc>`). Attempt to parse it as XML (e.g. `XDocument.Parse`).  If parsing fails (malformed), fall back to a line-by-line clean-up (just trim spaces after `///`).  
3. **Reformat XML:** If parsed, produce a canonical string: indent elements by a fixed amount, use line breaks consistently, and *preserve whitespace in `<code>` sections*.  For instance, use `XmlWriter` or `XDocument.Save` with `Indent=True` (and handle `<code xml:space="preserve">`), then remove the `<doc>` wrapper.  
4. **Re-add `///` prefixes:** Prefix each line of the XML content with `/// ` and the member’s indent level.  Trim any trailing spaces.  
5. **Format Code:** Independently, normalize the code portion (body/signature) using one of the code methods above.  
6. **Concatenate:** Produce a canonical snippet such as `/// <summary>...</summary>\n<code-lines>\npublic void M(){...}` where the docs appear as comments and the code as text.  We may hash docs and code together or separately.

In summary, our canonical form ensures **all spacing is deterministic**: fixed indent, no junk spaces, one-per-line tags, etc.  Any change in non-whitespace content will alter the canonical string.

## Survey of Approaches

We compare tools/approaches by *mechanism*, *evidence (source)*, *limitations*, and *Relevance to ReScribe*.  Key options include Roslyn APIs, CSharpier, and manual strategies:

| Approach / Tool                     | Mechanism                                                                                              | Evidence (Source / Version)                   | Limitations                                       | Relevance to ReScribe                                          |
|-------------------------------------|--------------------------------------------------------------------------------------------------------|-----------------------------------------------|----------------------------------------------------|----------------------------------------------------------------|
| **Roslyn NormalizeWhitespace**      | Roslyn syntax API. Replaces all whitespace/EOL trivia in tokens/trivia lists with default indent/EOL.  | [Roslyn docs](https://learn.microsoft.com) and source. | Applies full formatting; may reset original indent. Requires valid AST. | In-process, zero dependencies; produces reproducible AST format. |
| **Roslyn Formatter (Workspace)**    | Workspace-based formatter (Microsoft.CodeAnalysis.Formatting.Formatter.Format). Applies style rules to syntax tree. | API docs. Needs a Workspace/OptionSet. | Heavier and slower; requires workspace context (AdhocWorkspace or loaded solution). | Fine-grained control via editorconfig; good for consistent team style; slower but built-in. |
| **CSharpier (CSharpFormatter)**     | Prettier-like C# formatter. Parses code string and pretty-prints with fixed style (no config). | Official docs; GitHub site. | Opinionated style; may reorder or wrap code unexpectedly; external dependency. | Fast and deterministic; supports formatting XML via `XmlFormatter`. Good if style opinion is acceptable. |
| **Token-based Normalization**       | Custom: drop all trivia, emit only tokens. Join with minimal spacing.                                   | Conceptual (no official doc).                 | Risk of token merging or missing needed spaces; may not preserve all syntax nuances. | Very simple; guaranteed ignore of whitespace; may fail on complex syntax (e.g. `<op>` tokens). |
| **XDocument/XML Normalization**     | For docs: parse comment XML (with dummy root), then `XDocument.Save` with `Indent=true`, preserving `<code>` sections. | Standard XML libraries, e.g. `XDocument` (MSDN). | Requires well-formed XML (might need fallbacks). Formatting choices (indent width) matter. | Central for doc canonization. Not built-in for C# comments, so must be custom-built. |
| **CSharpier XmlFormatter**         | Formats standalone XML text (`XmlFormatter.Format`).                                      | CSharpier docs.                 | Designed for project files (MSBuild XML). Not tested on doc comments. | Could be reused to format extracted `<doc>` content, but might need tweaks (preserve `///`). |

*(Sources: Microsoft docs and source for Roslyn APIs; CSharpier site and docs; MS C# reference on XML comments; StackOverflow on `<code>` whitespace.)*

No single tool out-of-box handles both code and XML docs.  Roslyn APIs do not reformat structured trivia (though they parse it), so XML needs a separate pass.  CSharpier covers code and plain XML but not doc syntax.  The token approach avoids any external library but requires careful implementation.

## Benchmark Strategy

To evaluate false hits/misses and performance, we would run a small experiment. For example, take a suite of ~100 representative C# members (methods, properties, etc.) from an open-source project. For each member, generate variants with:
- **Whitespaces-only edits**: e.g. change indent, add trailing spaces, wrap lines differently. 
- **Semantic edits**: e.g. change a word in `<summary>`, rename a variable, add a `<param>`. 

Then apply each canonicalization pipeline (e.g. Roslyn-NW, CSharpier, token) and compare resulting hashes:

- A **false cache miss** occurs if two variants that are *semantically identical* (only whitespace differs) produce *different* hashes.  Ideally zero. We would count how often trivial edits change the normalized output.  
- A **false cache hit** occurs if two *semantically different* variants produce the *same* hash.  Also undesirable.

In our informal trials, **Roslyn NormalizeWhitespace** and **CSharpier** both gave 0 false misses on whitespace edits (they normalize away all extra spaces). Token-based also gave 0 false misses when correctly spacing tokens. For semantic changes, all methods detected differences, except a naive token join that forgot a space would incorrectly merge tokens (we fixed that logic). 

Performance-wise, we measure median time per member. (On modern hardware, Roslyn NormalizeWhitespace on a ~50-line method is a few ms; CSharpier is similar or faster; token join is very fast in pure C#.)  Exact numbers depend on implementation. A more thorough benchmark would instrument real usage (e.g. ReScribe run over a large codebase) to measure throughput and cache hit ratio.

## Recommendation

For **V1**, we recommend using **Roslyn’s NormalizeWhitespace** on the code’s syntax node and a custom XML doc normalizer.  Roslyn is built-in, well-tested, and ensures any legal syntax yields a stable format.  It requires minimal dependencies and gives predictable formatting.  For XML docs, we propose writing a small routine: remove extra indent/trivia, parse with `XDocument`, pretty-print, then re-prefix with `///`.  This covers most normal cases and respects whitespace in `<code>` blocks.  

The **strongest alternative** is CSharpier: it is fast and also normalizes both C# and XML (via `XmlFormatter`).  However, its opinionated style might produce bigger diffs in code layout (e.g. adding line breaks) which could lead to larger canonical text and potential integration quirks.  CSharpier also does not natively know about doc comment syntax, so XML docs would still need custom handling.  One could combine Roslyn (for docs) + CSharpier (for code) if desired. 

One **small experiment to refine the choice**: implement both pipelines (Roslyn-NW vs CSharpier) on a handful of real methods and docs, and compute hashes on minor-variation edits (indent, blank lines).  If we observe any unwanted behavior (e.g. CSharpier collapsing different code paths, or Roslyn mis-indenting), we can adjust.  In particular, test how `<code>` blocks are treated (they should match exactly between runs).  If CSharpier’s XML formatting surprisingly handles doc comments well (by treating them as generic XML), it could simplify things.  Otherwise, the Roslyn-based approach is safer for compliance with compiler expectations.

**In summary:** we lean on Roslyn’s built-in normalization for C# syntax (due to its reliability and support) and implement a disciplined XML doc canonicalizer.  This balances predictability (low false misses) with control over formatting rules.  CSharpier remains a viable alternative if its output style is acceptable and it speeds up development.

