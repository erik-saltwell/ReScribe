using System.Text;
using ReScribe.Spike13.Canonicalization.Canonicalizers;

namespace ReScribe.Spike13.Canonicalization.Corpus;

public static class RealisticMemberCorpus
{
    /// <summary>
    /// Builds a deterministic corpus of 100 realistic C# members spanning methods, async methods,
    /// LINQ queries, pattern matching, properties, indexers, constructors, generic helpers,
    /// raw/verbatim strings, preprocessor directives, and rich XML documentation comments.
    /// </summary>
    public static IReadOnlyList<ExtractedMember> Build100Members()
    {
        var sb = new StringBuilder();
        sb.AppendLine("#nullable enable");
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using System.Linq;");
        sb.AppendLine("using System.Threading;");
        sb.AppendLine("using System.Threading.Tasks;");
        sb.AppendLine();
        sb.AppendLine("namespace SpikeCorpus;");
        sb.AppendLine();
        sb.AppendLine("public sealed class OrderProcessor");
        sb.AppendLine("{");

        // 10 distinct realistic archetypes × 10 variations = 100 realistic members
        for (int i = 0; i < 10; i++)
        {
            // 1. Guarded calculation method with exceptions & summary
            sb.AppendLine($$"""
                /// <summary>
                /// Computes the discounted subtotal for order batch {{i}}, applying volume tiers
                /// and clamping negative adjustments to zero.
                /// </summary>
                /// <param name="unitPrices">The non-empty sequence of unit prices in minor currency units.</param>
                /// <param name="discountRate">A fractional discount in the inclusive range [0, 1].</param>
                /// <returns>The rounded non-negative subtotal.</returns>
                /// <exception cref="ArgumentNullException"><paramref name="unitPrices"/> is <see langword="null"/>.</exception>
                /// <exception cref="ArgumentOutOfRangeException"><paramref name="discountRate"/> is outside [0, 1].</exception>
                public decimal CalculateSubtotal{{i}}(IReadOnlyList<decimal> unitPrices, decimal discountRate)
                {
                    ArgumentNullException.ThrowIfNull(unitPrices);
                    if (discountRate < 0m || discountRate > 1m)
                    {
                        throw new ArgumentOutOfRangeException(nameof(discountRate));
                    }

                    decimal sum = 0m;
                    for (int idx = 0; idx < unitPrices.Count; idx++)
                    {
                        var price = unitPrices[idx];
                        if (price > 0m)
                        {
                            sum += price;
                        }
                    }

                    var discounted = sum * (1m - discountRate);
                    return Math.Max(0m, Math.Round(discounted, 2, MidpointRounding.AwayFromZero));
                }
            """);

            // 2. Async method with CancellationToken, LINQ, and remarks
            sb.AppendLine($$"""
                /// <summary>
                /// Asynchronously selects up to <paramref name="maxItems"/> active records for shard {{i}}.
                /// </summary>
                /// <param name="source">The upstream record sequence.</param>
                /// <param name="maxItems">Maximum number of records to return.</param>
                /// <param name="cancellationToken">Token used to cancel the operation.</param>
                /// <returns>A list of active record keys ordered ascending.</returns>
                /// <remarks>
                /// Preserves deterministic ordering even when duplicate keys are present.
                /// </remarks>
                public async Task<IReadOnlyList<string>> FetchActiveKeysAsync{{i}}(
                    IEnumerable<(string Key, bool Active, int Priority)> source,
                    int maxItems,
                    CancellationToken cancellationToken = default)
                {
                    await Task.Yield();
                    cancellationToken.ThrowIfCancellationRequested();

                    return source
                        .Where(item => item.Active && !string.IsNullOrWhiteSpace(item.Key))
                        .OrderBy(item => item.Priority)
                        .ThenBy(item => item.Key, StringComparer.Ordinal)
                        .Select(item => item.Key.Trim())
                        .Distinct(StringComparer.Ordinal)
                        .Take(Math.Max(0, maxItems))
                        .ToList();
                }
            """);

            // 3. Generic method with typeparam, constraints, and pattern matching
            sb.AppendLine($$"""
                /// <summary>
                /// Attempts to classify <paramref name="value"/> against bounds for bucket {{i}}.
                /// </summary>
                /// <typeparam name="T">Comparable value type.</typeparam>
                /// <param name="value">The value to classify.</param>
                /// <param name="low">Inclusive lower threshold.</param>
                /// <param name="high">Inclusive upper threshold.</param>
                /// <returns>A bucket label describing the relative position.</returns>
                public string ClassifyBound{{i}}<T>(T value, T low, T high) where T : struct, IComparable<T>
                {
                    if (low.CompareTo(high) > 0)
                    {
                        throw new ArgumentException("Lower bound must not exceed upper bound.", nameof(low));
                    }

                    return (value.CompareTo(low), value.CompareTo(high)) switch
                    {
                        (< 0, _) => "below",
                        (_, > 0) => "above",
                        (0, 0) => "exact",
                        _ => "within"
                    };
                }
            """);

            // 4. Property with summary & value
            sb.AppendLine($$"""
                /// <summary>Gets or sets the retry limit for pipeline stage {{i}}.</summary>
                /// <value>A non-negative integer; defaults to {{i + 3}}.</value>
                public int RetryLimit{{i}} { get; set; } = {{i + 3}};
            """);

            // 5. Method with multi-line raw string literal and XML <code> block
            sb.AppendLine($$$""""
                /// <summary>
                /// Builds a SQL projection template for report {{{i}}}.
                /// </summary>
                /// <remarks>
                /// Example usage:
                /// <code>
                ///   var sql = processor.BuildReportTemplate{{{i}}}("orders");
                ///   Console.WriteLine(sql);
                /// </code>
                /// </remarks>
                /// <param name="tableName">Target table identifier.</param>
                /// <returns>Formatted query string.</returns>
                public string BuildReportTemplate{{{i}}}(string tableName)
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
                    return $$"""
                        SELECT
                            id,
                            total_amount,
                            created_utc
                        FROM {{tableName}}
                        WHERE batch_id = {{{i}}}
                        """;
                }
            """");

            // 6. Method with preprocessor directives and verbatim string
            sb.AppendLine($$"""
                /// <summary>Formats a diagnostic path for subsystem {{i}}.</summary>
                /// <param name="segment">Relative path segment.</param>
                /// <returns>Normalized diagnostic path.</returns>
                public string FormatDiagPath{{i}}(string segment)
                {
            #if DEBUG
                    var prefix = @"debug\logs\sub{{i}}\";
            #else
                    var prefix = @"release\logs\sub{{i}}\";
            #endif
                    return prefix + segment.Trim();
                }
            """);

            // 7. Expression-bodied helper method with <inheritdoc/>
            sb.AppendLine($$"""
                /// <inheritdoc/>
                public bool IsEligible{{i}}(int score, bool isOverride) => isOverride || score >= {{i * 10 + 50}};
            """);

            // 8. Stateful dictionary aggregation method
            sb.AppendLine($$"""
                /// <summary>
                /// Aggregates item quantities by SKU for warehouse {{i}}, ignoring non-positive quantities.
                /// </summary>
                /// <param name="entries">Sequence of SKU and quantity pairs.</param>
                /// <returns>Case-insensitive map of SKU to summed quantity.</returns>
                public Dictionary<string, long> AggregateBySku{{i}}(IEnumerable<(string Sku, int Qty)> entries)
                {
                    var totals = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (sku, qty) in entries)
                    {
                        if (string.IsNullOrEmpty(sku) || qty <= 0)
                        {
                            continue;
                        }

                        totals.TryGetValue(sku, out var current);
                        totals[sku] = current + qty;
                    }
                    return totals;
                }
            """);

            // 9. Binary search / boundary-sensitive algorithm
            sb.AppendLine($$"""
                /// <summary>
                /// Finds the index of <paramref name="target"/> in sorted slice {{i}}, or -1 if absent.
                /// </summary>
                /// <param name="values">Ascending sorted values.</param>
                /// <param name="target">Target key to locate.</param>
                /// <returns>Zero-based index if found; otherwise <c>-1</c>.</returns>
                public int BinarySearchIndex{{i}}(ReadOnlySpan<int> values, int target)
                {
                    int lo = 0;
                    int hi = values.Length - 1;
                    while (lo <= hi)
                    {
                        int mid = lo + ((hi - lo) / 2);
                        int candidate = values[mid];
                        if (candidate == target) return mid;
                        if (candidate < target) lo = mid + 1;
                        else hi = mid - 1;
                    }
                    return -1;
                }
            """);

            // 10. Undocumented private helper (tests code-only / NONE doc path)
            sb.AppendLine($$"""
                private static string NormalizeTag{{i}}(string? raw)
                {
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        return "default-{{i}}";
                    }
                    return raw.Trim().ToLowerInvariant().Replace(' ', '-');
                }
            """);
        }

        sb.AppendLine("}");

        var all = RoslynMemberExtractor.ExtractAllMembers(sb.ToString());
        // Exclude the outer class declaration itself so we have exactly 100 members!
        return all.Where(m => m.Member is not Microsoft.CodeAnalysis.CSharp.Syntax.BaseTypeDeclarationSyntax).ToList();
    }
}
