using ReScribe.Core.Affirmations;
using ReScribe.Core.Config;

namespace ReScribe.Core.Test.Affirmations;

public sealed class AffirmationsStoreTests
{
    [Fact]
    public async Task LoadAndSave_LazyCreation_DeterministicOrdinalSort_ZeroVolatileFields()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rescribe-aff-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var path = AffirmationsStore.ResolveFilePath(tempDir, tempDir);
            var store = AffirmationsStore.Load(path);
            Assert.False(store.ExistsOnDisk);
            Assert.False(File.Exists(path));
            Assert.Empty(store.Entries);

            store.Upsert(new AffirmationEntry(
                "M:Demo.Z.Run",
                "Returns   true   on success.",
                "abcd1234",
                "Verified externally."));
            store.Upsert(new AffirmationEntry(
                "M:Demo.A.Compute",
                "Clamps negative values to zero.",
                "sha256:9999eeee",
                null));
            store.Upsert(new AffirmationEntry(
                "M:Demo.A.Compute",
                "Allows zero.",
                "sha256:1111aaaa",
                "Zero is valid."));

            await store.SaveAsync();
            Assert.True(File.Exists(path));

            var text = await File.ReadAllTextAsync(path);
            Assert.StartsWith("schema_version = 1\n", text, StringComparison.Ordinal);
            Assert.DoesNotContain("timestamp", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("user", text, StringComparison.OrdinalIgnoreCase);

            // Reload and confirm deterministic ordinal sorting by (member, claim)
            var reloaded = AffirmationsStore.Load(path);
            Assert.Equal(3, reloaded.Entries.Count);
            Assert.Equal("M:Demo.A.Compute", reloaded.Entries[0].Member);
            Assert.Equal("Allows zero.", reloaded.Entries[0].Claim);
            Assert.Equal("M:Demo.A.Compute", reloaded.Entries[1].Member);
            Assert.Equal("Clamps negative values to zero.", reloaded.Entries[1].Claim);
            Assert.Equal("M:Demo.Z.Run", reloaded.Entries[2].Member);
            Assert.Equal("Returns true on success.", reloaded.Entries[2].Claim);
            Assert.Equal("sha256:abcd1234", reloaded.Entries[2].CodeHash);

            // Exact matching with whitespace and sha256: normalization
            Assert.True(reloaded.IsAffirmed("M:Demo.Z.Run", "  Returns\ttrue\non success.  ", "abcd1234"));
            Assert.True(reloaded.IsAffirmed("M:Demo.Z.Run", "Returns true on success.", "sha256:abcd1234"));
            Assert.False(reloaded.IsAffirmed("M:Demo.Z.Run", "Returns true on success.", "sha256:different"));
            Assert.False(reloaded.IsAffirmed("M:Demo.Z.Run", "Edited claim text.", "sha256:abcd1234"));

            // Expired reason injection when code hash changes
            Assert.Null(reloaded.GetExpiredAffirmationReason("M:Demo.Z.Run", "sha256:abcd1234"));
            var expiredReason = reloaded.GetExpiredAffirmationReason("M:Demo.Z.Run", "sha256:newcode");
            Assert.NotNull(expiredReason);
            Assert.Contains("Verified externally.", expiredReason, StringComparison.Ordinal);

            // Dead-member pruning
            var pruned = reloaded.PruneDeadMembers(id => id == "M:Demo.Z.Run");
            Assert.Equal(2, pruned);
            Assert.Single(reloaded.Entries);
            Assert.Equal("M:Demo.Z.Run", reloaded.Entries[0].Member);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("schema_version = 2\n")]
    [InlineData("unknown_root = true\nschema_version = 1\n")]
    [InlineData("schema_version = 1\n[[affirmation]]\nmember = \"M:X\"\nclaim = \"C\"\ncode_hash = \"sha256:1\"\nextra = 1\n")]
    [InlineData("schema_version = 1\n[[affirmation]]\nmember = \"M:X\"\n")]
    public void Parse_InvalidSchemaOrUnknownKeys_ThrowsRS9001(string badToml)
    {
        var ex = Assert.Throws<ConfigurationException>(() => AffirmationsStore.Parse(badToml, "/repo/.rescribe/affirmations.toml"));
        Assert.Equal("RS9001", ex.DiagnosticId);
    }
}
