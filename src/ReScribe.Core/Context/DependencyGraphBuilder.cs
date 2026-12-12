using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReScribe.Core.Models;

namespace ReScribe.Core.Context;

/// <summary>
/// Represents an ordered dependency plan for a set of target members, grouping them into dependency waves, reporting strongly connected components, and exposing direct dependencies per member key.
/// </summary>
/// <param name="Waves">Groups of <see cref="TargetMember"/> entries ordered into dependency waves.</param>
/// <param name="StronglyConnectedComponents">
/// Groups of member identifiers that form strongly connected components in the dependency graph.
/// </param>
/// <param name="DirectDependencies">
/// Maps each member identifier to the identifiers of its direct dependencies.
/// </param>
public sealed record DependencyWavePlan(
    IReadOnlyList<IReadOnlyList<TargetMember>> Waves,
    IReadOnlyList<IReadOnlyList<string>> StronglyConnectedComponents,
    IReadOnlyDictionary<string, IReadOnlyList<string>> DirectDependencies);

/// <summary>
/// Builds a dependency wave plan for <paramref name="members"/> by extracting direct caller-to-callee references among in-scope target members, grouping strongly connected components, and ordering members into bottom-up waves in which each wave depends only on earlier waves. Throws <see cref="ArgumentNullException"/> if <paramref name="members"/> or <paramref name="getSemanticModel"/> is <see langword="null"/>.
/// </summary>
public sealed class DependencyGraphBuilder
{
    /// <summary>
    /// Groups <paramref name="members"/> into bottom-up dependency waves based on direct references among in-scope members, where wave 0 holds members with no dependencies on other strongly connected components. Members that share a DocId form one component and are placed in the same wave. Throws <see cref="ArgumentNullException"/> if <paramref name="members"/> or <paramref name="getSemanticModel"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="members">
    /// The target members to plan. An empty list yields a plan with no waves, no components, and no dependencies. Each wave is sorted by DocId, then FilePath, using ordinal comparison.
    /// </param>
    /// <param name="getSemanticModel">
    /// Supplies the semantic model for each member's syntax tree and is invoked for each member's tree during dependency extraction.
    /// </param>
    /// <param name="cancellationToken">
    /// Token observed during dependency extraction and symbol analysis. Cancellation stops the operation before a plan is returned.
    /// </param>
    /// <returns>
    /// A <see cref="DependencyWavePlan"/> containing the ordered waves of members, the strongly connected components, and the direct dependencies keyed by DocId.
    /// </returns>
    public DependencyWavePlan BuildWaves(
        IReadOnlyList<TargetMember> members,
        Func<SyntaxTree, SemanticModel> getSemanticModel,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(getSemanticModel);

        if (members.Count == 0)
        {
            return new DependencyWavePlan(
                [],
                [],
                new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal));
        }

        // Index in-scope members by DocId (deterministic order).
        var orderedMembers = members
            .OrderBy(m => m.DocId, StringComparer.Ordinal)
            .ThenBy(m => m.FilePath, StringComparer.Ordinal)
            .ToList();

        var membersByDocId = new Dictionary<string, List<TargetMember>>(StringComparer.Ordinal);
        foreach (var member in orderedMembers)
        {
            if (!membersByDocId.TryGetValue(member.DocId, out var list))
            {
                list = [];
                membersByDocId[member.DocId] = list;
            }

            list.Add(member);
        }

        var docIds = membersByDocId.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        var docIdSet = new HashSet<string>(docIds, StringComparer.Ordinal);

        // Extract direct edges caller -> callee among in-scope target members in parallel
        // into indexed slots so the resulting adjacency lists are 100% deterministic.
        var depsByIndex = new IReadOnlyList<string>[docIds.Count];
        Parallel.For(
            0,
            docIds.Count,
            new ParallelOptions { CancellationToken = cancellationToken },
            i =>
            {
                var docId = docIds[i];
                var deps = new SortedSet<string>(StringComparer.Ordinal);

                foreach (var member in membersByDocId[docId])
                {
                    var tree = member.DeclarationNode.SyntaxTree;
                    var model = getSemanticModel(tree);
                    CollectDirectInScopeReferences(member.DeclarationNode, model, docId, docIdSet, deps, cancellationToken);
                }

                depsByIndex[i] = deps.Count == 0 ? [] : deps.ToList();
            });

        var adjacency = new Dictionary<string, IReadOnlyList<string>>(docIds.Count, StringComparer.Ordinal);
        for (var i = 0; i < docIds.Count; i++)
        {
            adjacency[docIds[i]] = depsByIndex[i];
        }

        // Run Tarjan's SCC algorithm in deterministic DocId order.
        var sccs = ComputeTarjanSccs(docIds, adjacency);

        // Map each DocId to its SCC index.
        var sccIndexByNode = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < sccs.Count; i++)
        {
            foreach (var node in sccs[i])
            {
                sccIndexByNode[node] = i;
            }
        }

        // Compute bottom-up wave index per SCC:
        // Wave 0 = SCCs with no outgoing edges to other SCCs (leaves / callees).
        // Wave k = 1 + max(Wave[depScc]) over all depScc != scc.
        var sccWaves = new int[sccs.Count];
        Array.Fill(sccWaves, -1);

        int ComputeSccWave(int sccId)
        {
            if (sccWaves[sccId] >= 0)
            {
                return sccWaves[sccId];
            }

            var maxDepWave = -1;
            foreach (var node in sccs[sccId])
            {
                foreach (var dep in adjacency[node])
                {
                    var depScc = sccIndexByNode[dep];
                    if (depScc != sccId)
                    {
                        var w = ComputeSccWave(depScc);
                        if (w > maxDepWave)
                        {
                            maxDepWave = w;
                        }
                    }
                }
            }

            sccWaves[sccId] = maxDepWave + 1;
            return sccWaves[sccId];
        }

        var maxWave = 0;
        for (var i = 0; i < sccs.Count; i++)
        {
            var w = ComputeSccWave(i);
            if (w > maxWave)
            {
                maxWave = w;
            }
        }

        var waveBuckets = new List<TargetMember>[maxWave + 1];
        for (var w = 0; w <= maxWave; w++)
        {
            waveBuckets[w] = [];
        }

        for (var i = 0; i < sccs.Count; i++)
        {
            var wave = sccWaves[i];
            foreach (var docId in sccs[i])
            {
                waveBuckets[wave].AddRange(membersByDocId[docId]);
            }
        }

        var waves = new List<IReadOnlyList<TargetMember>>(waveBuckets.Length);
        foreach (var bucket in waveBuckets)
        {
            bucket.Sort((a, b) =>
            {
                var cmp = StringComparer.Ordinal.Compare(a.DocId, b.DocId);
                return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.FilePath, b.FilePath);
            });
            waves.Add(bucket);
        }

        return new DependencyWavePlan(waves, sccs, adjacency);
    }

    private static void CollectDirectInScopeReferences(
        SyntaxNode declarationNode,
        SemanticModel model,
        string selfDocId,
        HashSet<string> inScopeDocIds,
        SortedSet<string> deps,
        CancellationToken cancellationToken)
    {
        // For type declarations, avoid descending into nested member bodies (each member is its own node).
        IEnumerable<SyntaxNode> nodesToInspect = declarationNode switch
        {
            TypeDeclarationSyntax typeDecl => EnumerateTypeHeaderNodes(typeDecl),
            EnumDeclarationSyntax => [],
            _ => declarationNode.DescendantNodes()
        };

        foreach (var node in nodesToInspect)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (node is not (InvocationExpressionSyntax
                or ObjectCreationExpressionSyntax
                or ImplicitObjectCreationExpressionSyntax
                or MemberAccessExpressionSyntax
                or IdentifierNameSyntax
                or ElementAccessExpressionSyntax))
            {
                continue;
            }

            // Skip RHS identifier of a MemberAccessExpression (a.B) because the parent MemberAccessExpression
            // already resolves to the exact same symbol.
            if (node is IdentifierNameSyntax &&
                node.Parent is MemberAccessExpressionSyntax parentMa &&
                ReferenceEquals(parentMa.Name, node))
            {
                continue;
            }

            var info = model.GetSymbolInfo(node, cancellationToken);
            var sym = info.Symbol;
            if (sym is null)
            {
                continue;
            }

            var normalized = sym.OriginalDefinition;
            var targetDocId = normalized.GetDocumentationCommentId();
            if (!string.IsNullOrEmpty(targetDocId) &&
                !string.Equals(targetDocId, selfDocId, StringComparison.Ordinal) &&
                inScopeDocIds.Contains(targetDocId))
            {
                deps.Add(targetDocId);
            }
        }
    }

    private static IEnumerable<SyntaxNode> EnumerateTypeHeaderNodes(TypeDeclarationSyntax typeDecl)
    {
        if (typeDecl.BaseList is not null)
        {
            foreach (var n in typeDecl.BaseList.DescendantNodesAndSelf())
            {
                yield return n;
            }
        }

        if (typeDecl.ParameterList is not null)
        {
            foreach (var n in typeDecl.ParameterList.DescendantNodesAndSelf())
            {
                yield return n;
            }
        }
    }

    private static List<IReadOnlyList<string>> ComputeTarjanSccs(
        IReadOnlyList<string> vertices,
        IReadOnlyDictionary<string, IReadOnlyList<string>> adjacency)
    {
        var index = 0;
        var indices = new Dictionary<string, int>(StringComparer.Ordinal);
        var lowLink = new Dictionary<string, int>(StringComparer.Ordinal);
        var onStack = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<string>();
        var sccs = new List<IReadOnlyList<string>>();

        void StrongConnect(string v)
        {
            indices[v] = index;
            lowLink[v] = index;
            index++;
            stack.Push(v);
            onStack.Add(v);

            foreach (var w in adjacency[v])
            {
                if (!indices.TryGetValue(w, out var wIndex))
                {
                    StrongConnect(w);
                    lowLink[v] = Math.Min(lowLink[v], lowLink[w]);
                }
                else if (onStack.Contains(w))
                {
                    lowLink[v] = Math.Min(lowLink[v], wIndex);
                }
            }

            if (lowLink[v] == indices[v])
            {
                var component = new List<string>();
                while (true)
                {
                    var w = stack.Pop();
                    onStack.Remove(w);
                    component.Add(w);
                    if (string.Equals(w, v, StringComparison.Ordinal))
                    {
                        break;
                    }
                }

                // Break cycles deterministically by ascending Roslyn DocId.
                component.Sort(StringComparer.Ordinal);
                sccs.Add(component);
            }
        }

        foreach (var v in vertices)
        {
            if (!indices.ContainsKey(v))
            {
                StrongConnect(v);
            }
        }

        return sccs;
    }
}
