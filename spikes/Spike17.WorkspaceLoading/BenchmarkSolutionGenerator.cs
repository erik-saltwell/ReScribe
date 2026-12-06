using System.Text;

namespace Spike17.WorkspaceLoading;

/// <summary>
/// Generates a realistic 20-project, ~240-file .NET 11 synthetic solution (BenchSolution.slnx)
/// with layered ProjectReferences, NuGet packages (DI + Logging.Abstractions), and BCL source generators
/// ([GeneratedRegex] and [JsonSerializable]).
/// </summary>
public static class BenchmarkSolutionGenerator
{
    public sealed record ProjectSpec(
        string Name,
        string Folder,
        string[] ProjectRefs,
        bool UseDi = false,
        bool UseLogging = false,
        bool UseRegexGen = false,
        bool UseJsonGen = false);

    public static readonly ProjectSpec[] Projects =
    [
        // Layer 0: Foundation
        new("Bench.Primitives", "src", []),
        new("Bench.Contracts", "src", ["Bench.Primitives"]),
        new("Bench.Observability", "src", ["Bench.Primitives"], UseLogging: true),
        new("Bench.Validation", "src", ["Bench.Primitives", "Bench.Contracts"], UseRegexGen: true),

        // Layer 1: Domain
        new("Bench.Domain.Catalog", "src", ["Bench.Primitives", "Bench.Contracts", "Bench.Validation"]),
        new("Bench.Domain.Customers", "src", ["Bench.Primitives", "Bench.Contracts", "Bench.Validation"]),
        new("Bench.Domain.Orders", "src", ["Bench.Primitives", "Bench.Contracts", "Bench.Validation", "Bench.Domain.Customers"]),
        new("Bench.Domain.Billing", "src", ["Bench.Primitives", "Bench.Contracts", "Bench.Domain.Orders"]),

        // Layer 2: Infrastructure
        new("Bench.Infra.Serialization", "src", ["Bench.Primitives", "Bench.Contracts", "Bench.Domain.Orders"], UseJsonGen: true),
        new("Bench.Infra.Caching", "src", ["Bench.Primitives", "Bench.Observability"], UseDi: true),
        new("Bench.Infra.Messaging", "src", ["Bench.Primitives", "Bench.Contracts", "Bench.Observability"], UseDi: true),
        new("Bench.Infra.Persistence", "src", ["Bench.Primitives", "Bench.Domain.Catalog", "Bench.Domain.Customers", "Bench.Domain.Orders", "Bench.Domain.Billing"]),

        // Layer 3: Application Services
        new("Bench.App.CatalogService", "src", ["Bench.Domain.Catalog", "Bench.Infra.Caching", "Bench.Observability"], UseDi: true),
        new("Bench.App.OrderService", "src", ["Bench.Domain.Orders", "Bench.Domain.Billing", "Bench.Infra.Serialization", "Bench.Observability", "Bench.Validation"], UseDi: true, UseRegexGen: true),
        new("Bench.App.BillingService", "src", ["Bench.Domain.Billing", "Bench.Infra.Messaging", "Bench.Infra.Persistence"], UseDi: true),
        new("Bench.App.ReportingService", "src", ["Bench.Domain.Catalog", "Bench.Domain.Orders", "Bench.Infra.Caching", "Bench.Observability"], UseRegexGen: true),

        // Layer 4: Hosts & Tests
        new("Bench.WebApi", "src", ["Bench.App.CatalogService", "Bench.App.OrderService", "Bench.App.BillingService", "Bench.App.ReportingService", "Bench.Infra.Persistence", "Bench.Infra.Messaging"], UseDi: true),
        new("Bench.Worker", "src", ["Bench.App.OrderService", "Bench.App.BillingService", "Bench.Infra.Messaging"], UseDi: true),
        new("Bench.UnitTests", "tests", ["Bench.Domain.Catalog", "Bench.Domain.Customers", "Bench.Domain.Orders", "Bench.Domain.Billing", "Bench.App.CatalogService", "Bench.App.OrderService", "Bench.App.BillingService", "Bench.App.ReportingService"]),
        new("Bench.IntegrationTests", "tests", ["Bench.WebApi", "Bench.Worker", "Bench.Infra.Persistence"])
    ];

    public static string Generate(string fixturesRoot, bool forceRegenerate = false)
    {
        var benchRoot = Path.Combine(fixturesRoot, "bench-20proj");
        var slnxPath = Path.Combine(benchRoot, "BenchSolution.slnx");
        if (!forceRegenerate && File.Exists(slnxPath))
            return benchRoot;

        if (Directory.Exists(benchRoot))
            Directory.Delete(benchRoot, recursive: true);

        Directory.CreateDirectory(benchRoot);

        // Isolate from parent repo Directory.Build.props
        File.WriteAllText(Path.Combine(benchRoot, "Directory.Build.props"), """
            <Project>
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <LangVersion>15.0</LangVersion>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(benchRoot, "global.json"), """
            {
              "sdk": {
                "version": "11.0.100",
                "rollForward": "latestPatch"
              }
            }
            """);

        var projectDirMap = Projects.ToDictionary(p => p.Name, p => Path.Combine(benchRoot, p.Folder, p.Name));

        foreach (var spec in Projects)
        {
            var projDir = projectDirMap[spec.Name];
            Directory.CreateDirectory(projDir);
            WriteCsproj(spec, projDir, projectDirMap);
            WriteProjectSources(spec, projDir);
        }

        // Write BenchSolution.slnx
        var slnx = new StringBuilder();
        slnx.AppendLine("<Solution>");
        slnx.AppendLine("  <Folder Name=\"/src/\">");
        foreach (var p in Projects.Where(x => x.Folder == "src"))
            slnx.AppendLine($"    <Project Path=\"src/{p.Name}/{p.Name}.csproj\" />");
        slnx.AppendLine("  </Folder>");
        slnx.AppendLine("  <Folder Name=\"/tests/\">");
        foreach (var p in Projects.Where(x => x.Folder == "tests"))
            slnx.AppendLine($"    <Project Path=\"tests/{p.Name}/{p.Name}.csproj\" />");
        slnx.AppendLine("  </Folder>");
        slnx.AppendLine("</Solution>");
        File.WriteAllText(slnxPath, slnx.ToString());

        // Restore once cleanly
        EdgeCaseFixtures.RunDotnetRestore(slnxPath);
        return benchRoot;
    }

    private static void WriteCsproj(ProjectSpec spec, string projDir, Dictionary<string, string> projectDirMap)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<Project Sdk=\"Microsoft.NET.Sdk\">");

        if (spec.UseDi || spec.UseLogging)
        {
            sb.AppendLine("  <ItemGroup>");
            if (spec.UseDi)
                sb.AppendLine("    <PackageReference Include=\"Microsoft.Extensions.DependencyInjection\" Version=\"11.0.0\" />");
            if (spec.UseLogging)
                sb.AppendLine("    <PackageReference Include=\"Microsoft.Extensions.Logging.Abstractions\" Version=\"11.0.0\" />");
            sb.AppendLine("  </ItemGroup>");
        }

        if (spec.ProjectRefs.Length > 0)
        {
            sb.AppendLine("  <ItemGroup>");
            foreach (var r in spec.ProjectRefs)
            {
                var targetCsproj = Path.Combine(projectDirMap[r], $"{r}.csproj");
                var rel = Path.GetRelativePath(projDir, targetCsproj);
                sb.AppendLine($"    <ProjectReference Include=\"{rel}\" />");
            }
            sb.AppendLine("  </ItemGroup>");
        }

        sb.AppendLine("</Project>");
        File.WriteAllText(Path.Combine(projDir, $"{spec.Name}.csproj"), sb.ToString());
    }

    private static void WriteProjectSources(ProjectSpec spec, string projDir)
    {
        // Write specialized rich source files for key projects so cross-project Problem 3 packets are realistic
        switch (spec.Name)
        {
            case "Bench.Primitives":
                WritePrimitivesSources(projDir);
                WriteFillerClasses(spec, projDir, startIndex: 3, totalFiles: 12);
                return;
            case "Bench.Contracts":
                WriteContractsSources(projDir);
                WriteFillerClasses(spec, projDir, startIndex: 3, totalFiles: 12);
                return;
            case "Bench.Domain.Orders":
                WriteDomainOrdersSources(projDir);
                WriteFillerClasses(spec, projDir, startIndex: 3, totalFiles: 12);
                return;
            case "Bench.Infra.Serialization":
                WriteInfraSerializationSources(projDir);
                WriteFillerClasses(spec, projDir, startIndex: 3, totalFiles: 12);
                return;
            case "Bench.App.OrderService":
                WriteOrderServiceSources(projDir);
                WriteFillerClasses(spec, projDir, startIndex: 5, totalFiles: 12);
                return;
            case "Bench.App.ReportingService":
                WriteReportingServiceSources(projDir);
                WriteFillerClasses(spec, projDir, startIndex: 4, totalFiles: 12);
                return;
            default:
                WriteFillerClasses(spec, projDir, startIndex: 1, totalFiles: 12);
                return;
        }
    }

    private static void WritePrimitivesSources(string dir)
    {
        File.WriteAllText(Path.Combine(dir, "Money.cs"), """
            namespace Bench.Primitives;

            /// <summary>Represents a non-negative monetary amount in a specific ISO currency.</summary>
            public readonly record struct Money(decimal Amount, string Currency)
            {
                /// <summary>Adds two monetary amounts of the same currency.</summary>
                public Money Add(Money other)
                {
                    if (!string.Equals(Currency, other.Currency, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Currency mismatch: {Currency} vs {other.Currency}");
                    return new Money(Amount + other.Amount, Currency);
                }
            }
            """);

        File.WriteAllText(Path.Combine(dir, "EntityId.cs"), """
            namespace Bench.Primitives;

            /// <summary>Strongly typed identifier for domain entities.</summary>
            public readonly record struct EntityId(string Value)
            {
                /// <summary>Returns true when the identifier is non-empty.</summary>
                public bool IsValid => !string.IsNullOrWhiteSpace(Value);
            }
            """);
    }

    private static void WriteContractsSources(string dir)
    {
        File.WriteAllText(Path.Combine(dir, "IOrderHandler.cs"), """
            using Bench.Primitives;

            namespace Bench.Contracts;

            /// <summary>Handles incoming purchase order commands and produces receipts.</summary>
            public interface IOrderHandler
            {
                /// <summary>Validates and submits an order, returning the normalized receipt code.</summary>
                string SubmitOrder(string orderCode, Money subtotal, decimal discountRate);
            }
            """);

        File.WriteAllText(Path.Combine(dir, "IOrderSerializer.cs"), """
            namespace Bench.Contracts;

            /// <summary>Serializes order payloads for downstream consumers.</summary>
            public interface IOrderSerializer
            {
                /// <summary>Serializes an order summary payload into UTF-8 JSON text.</summary>
                string SerializeReceipt(string orderCode, decimal totalAmount);
            }
            """);
    }

    private static void WriteDomainOrdersSources(string dir)
    {
        File.WriteAllText(Path.Combine(dir, "Order.cs"), """
            using Bench.Primitives;

            namespace Bench.Domain.Orders;

            /// <summary>Aggregate root representing a customer purchase order.</summary>
            public sealed class Order
            {
                public Order(EntityId id, string code, Money total)
                {
                    Id = id;
                    Code = code;
                    Total = total;
                }

                public EntityId Id { get; }
                public string Code { get; }
                public Money Total { get; private set; }

                /// <summary>Applies a fractional discount in [0, 0.5] inclusive and updates the order total.</summary>
                public Money ApplyDiscount(decimal rate)
                {
                    if (rate < 0m || rate > 0.5m)
                        throw new ArgumentOutOfRangeException(nameof(rate), "Discount rate must be between 0 and 0.5 inclusive.");
                    var discounted = Math.Round(Total.Amount * (1m - rate), 2, MidpointRounding.AwayFromZero);
                    Total = new Money(discounted, Total.Currency);
                    return Total;
                }
            }
            """);

        File.WriteAllText(Path.Combine(dir, "OrderLine.cs"), """
            using Bench.Primitives;

            namespace Bench.Domain.Orders;

            /// <summary>Single line item within a purchase order.</summary>
            public sealed record OrderLine(string Sku, int Quantity, Money UnitPrice)
            {
                /// <summary>Computes the extended price for the line item.</summary>
                public Money ExtendedPrice() => new(UnitPrice.Amount * Quantity, UnitPrice.Currency);
            }
            """);
    }

    private static void WriteInfraSerializationSources(string dir)
    {
        File.WriteAllText(Path.Combine(dir, "ReceiptPayload.cs"), """
            using System.Text.Json.Serialization;

            namespace Bench.Infra.Serialization;

            public sealed record ReceiptPayload(string OrderCode, decimal TotalAmount);

            [JsonSerializable(typeof(ReceiptPayload))]
            public partial class BenchJsonContext : JsonSerializerContext
            {
            }
            """);

        File.WriteAllText(Path.Combine(dir, "JsonOrderSerializer.cs"), """
            using System.Text.Json;
            using Bench.Contracts;

            namespace Bench.Infra.Serialization;

            /// <summary>System.Text.Json source-generated implementation of <see cref="IOrderSerializer"/>.</summary>
            public sealed class JsonOrderSerializer : IOrderSerializer
            {
                /// <inheritdoc/>
                public string SerializeReceipt(string orderCode, decimal totalAmount) =>
                    JsonSerializer.Serialize(new ReceiptPayload(orderCode, totalAmount), BenchJsonContext.Default.ReceiptPayload);
            }
            """);
    }

    private static void WriteOrderServiceSources(string dir)
    {
        File.WriteAllText(Path.Combine(dir, "OrderHandler.cs"), """
            using System.Text.RegularExpressions;
            using Bench.Contracts;
            using Bench.Domain.Orders;
            using Bench.Primitives;
            using Microsoft.Extensions.Logging;

            namespace Bench.App.OrderService;

            /// <summary>Coordinates validation, pricing, and receipt serialization for purchase orders.</summary>
            public sealed partial class OrderHandler : IOrderHandler
            {
                private readonly IOrderSerializer _serializer;
                private readonly ILogger<OrderHandler> _logger;
                private readonly OrderPricingService _pricing;

                public OrderHandler(IOrderSerializer serializer, ILogger<OrderHandler> logger, OrderPricingService pricing)
                {
                    _serializer = serializer;
                    _logger = logger;
                    _pricing = pricing;
                }

                [GeneratedRegex(@"^ORD-\d{6}$", RegexOptions.CultureInvariant)]
                private static partial Regex OrderCodeRegex();

                /// <summary>Validates and submits an order, returning the serialized receipt payload.</summary>
                public string SubmitOrder(string orderCode, Money subtotal, decimal discountRate)
                {
                    var normalized = NormalizeCode(orderCode);
                    if (!OrderCodeRegex().IsMatch(normalized))
                        throw new ArgumentException("Order code must match ORD-######.", nameof(orderCode));

                    var order = new Order(new EntityId(normalized), normalized, subtotal);
                    var net = _pricing.ComputeFinalTotal(order, discountRate);
                    _logger.LogInformation("Submitted order {Code} for {Amount}", normalized, net.Amount);
                    return _serializer.SerializeReceipt(normalized, net.Amount);
                }

                // Undocumented private helper (depth 1) calling another helper (depth 2) -> exercises Problem 3 expansion!
                private static string NormalizeCode(string raw)
                {
                    var trimmed = raw.Trim();
                    return UpperInvariant(trimmed);
                }

                private static string UpperInvariant(string value) => value.ToUpperInvariant();
            }
            """);

        File.WriteAllText(Path.Combine(dir, "OrderPricingService.cs"), """
            using Bench.Domain.Orders;
            using Bench.Primitives;

            namespace Bench.App.OrderService;

            /// <summary>Applies discounts and handling fees to calculate final order totals.</summary>
            public sealed class OrderPricingService
            {
                private const decimal HandlingFee = 2.50m;

                /// <summary>Applies the discount and adds the standard handling fee when subtotal is under 100.</summary>
                public Money ComputeFinalTotal(Order order, decimal discountRate)
                {
                    var discounted = order.ApplyDiscount(discountRate);
                    return discounted.Amount < 100m
                        ? discounted.Add(new Money(HandlingFee, discounted.Currency))
                        : discounted;
                }
            }
            """);

        File.WriteAllText(Path.Combine(dir, "OrderValidator.cs"), """
            using Bench.Domain.Orders;

            namespace Bench.App.OrderService;

            /// <summary>Validates purchase order invariants prior to submission.</summary>
            public sealed class OrderValidator
            {
                public bool IsAcceptable(Order order, IReadOnlyList<OrderLine> lines)
                {
                    if (!order.Id.IsValid || lines.Count == 0)
                        return false;
                    return ValidateLineQuantities(lines);
                }

                private static bool ValidateLineQuantities(IReadOnlyList<OrderLine> lines) =>
                    lines.All(l => l.Quantity > 0 && l.UnitPrice.Amount >= 0m);
            }
            """);

        File.WriteAllText(Path.Combine(dir, "OrderServiceRegistration.cs"), """
            using Bench.Contracts;
            using Bench.Infra.Serialization;
            using Microsoft.Extensions.DependencyInjection;

            namespace Bench.App.OrderService;

            /// <summary>Registers order processing services in a dependency injection container.</summary>
            public static class OrderServiceRegistration
            {
                public static IServiceCollection AddOrderServices(this IServiceCollection services)
                {
                    services.AddSingleton<IOrderSerializer, JsonOrderSerializer>();
                    services.AddSingleton<OrderPricingService>();
                    services.AddSingleton<OrderValidator>();
                    services.AddSingleton<IOrderHandler, OrderHandler>();
                    return services;
                }
            }
            """);
    }

    private static void WriteReportingServiceSources(string dir)
    {
        File.WriteAllText(Path.Combine(dir, "ReportGenerator.cs"), """
            using System.Text.RegularExpressions;
            using Bench.Domain.Orders;

            namespace Bench.App.ReportingService;

            /// <summary>Generates summary sales reports from settled orders.</summary>
            public sealed partial class ReportGenerator
            {
                private readonly ReportFormatter _formatter = new();

                [GeneratedRegex(@"^[A-Z]{3}$", RegexOptions.CultureInvariant)]
                private static partial Regex CurrencyCodeRegex();

                /// <summary>Aggregates order amounts for a single ISO currency and formats a summary line.</summary>
                public string SummarizeByCurrency(IEnumerable<Order> orders, string currency)
                {
                    if (!CurrencyCodeRegex().IsMatch(currency))
                        throw new ArgumentException("Currency must be a 3-letter uppercase ISO code.", nameof(currency));

                    var total = SumMatching(orders, currency);
                    return _formatter.FormatLine(currency, total);
                }

                private static decimal SumMatching(IEnumerable<Order> orders, string currency) =>
                    orders.Where(o => string.Equals(o.Total.Currency, currency, StringComparison.Ordinal)).Sum(o => o.Total.Amount);
            }
            """);

        File.WriteAllText(Path.Combine(dir, "ReportFormatter.cs"), """
            using System.Globalization;

            namespace Bench.App.ReportingService;

            /// <summary>Formats numeric totals for human-readable reports.</summary>
            public sealed class ReportFormatter
            {
                /// <summary>Formats a currency and total amount using invariant culture with two decimal places.</summary>
                public string FormatLine(string currency, decimal amount) =>
                    string.Create(CultureInfo.InvariantCulture, $"{currency}: {amount:F2}");
            }
            """);

        File.WriteAllText(Path.Combine(dir, "ReportBatchOptions.cs"), """
            namespace Bench.App.ReportingService;

            /// <summary>Configuration options for report batch execution.</summary>
            public sealed record ReportBatchOptions(int MaxOrdersPerBatch, bool IncludeZeroTotals);
            """);
    }

    private static void WriteFillerClasses(ProjectSpec spec, string dir, int startIndex, int totalFiles)
    {
        var ns = spec.Name;
        for (int i = startIndex; i <= totalFiles; i++)
        {
            var className = $"Component{i:D2}";
            var sb = new StringBuilder();
            if (spec.UseRegexGen && i == startIndex)
            {
                sb.AppendLine("using System.Text.RegularExpressions;");
                sb.AppendLine();
            }
            sb.AppendLine($"namespace {ns};");
            sb.AppendLine();
            sb.AppendLine($"/// <summary>Handles workflow step {i} within {ns}.</summary>");
            var partialKw = (spec.UseRegexGen && i == startIndex) ? "partial " : "";
            sb.AppendLine($"public sealed {partialKw}class {className}");
            sb.AppendLine("{");
            sb.AppendLine($"    private readonly int _seed = {i * 7};");
            sb.AppendLine();
            if (spec.UseRegexGen && i == startIndex)
            {
                sb.AppendLine("    [GeneratedRegex(@\"^[A-Za-z0-9_-]{3,32}$\", RegexOptions.CultureInvariant)]");
                sb.AppendLine("    private static partial Regex TokenPattern();");
                sb.AppendLine();
                sb.AppendLine("    /// <summary>Validates a component identifier token.</summary>");
                sb.AppendLine("    public bool IsValidToken(string token) => TokenPattern().IsMatch(token);");
                sb.AppendLine();
            }
            sb.AppendLine($"    /// <summary>Computes a deterministic score for the supplied input values.</summary>");
            sb.AppendLine("    public int ComputeScore(int input, int multiplier)");
            sb.AppendLine("    {");
            sb.AppendLine("        if (multiplier < 0) throw new ArgumentOutOfRangeException(nameof(multiplier));");
            sb.AppendLine("        return Mix(input, multiplier);");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    private int Mix(int a, int b) => (a * b) + _seed;");
            sb.AppendLine("}");

            File.WriteAllText(Path.Combine(dir, $"{className}.cs"), sb.ToString());
        }
    }
}
