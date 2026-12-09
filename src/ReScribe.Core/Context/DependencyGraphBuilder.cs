using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReScribe.Core.Models;

namespace ReScribe.Core.Context;

public sealed record DependencyWavePlan(
    IReadOnlyList<IReadOnlyList<TargetMember>> Waves,
    IReadOnlyList<IReadOnlyList<string>> StronglyConnectedComponents,
    IReadOnlyDictionary<string, IReadOnlyList<string>> DirectDependencies);

/// <summary>
/// Builds the in-scope call/reference graph across target members, computes strongly connected
/// components (SCCs) via Tarjan's algorithm, and partitions members into bottom-up topological
/// waves (callees in Wave 0..k-1 before callers in Wave k; cycles ordered deterministically by
/// ascending Roslyn DocId).
/// </summary>
public sealed class DependencyGraphBuilder
{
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
