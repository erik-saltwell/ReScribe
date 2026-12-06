using System.Diagnostics;

namespace Spike17.WorkspaceLoading;

/// <summary>
/// Generates isolated fixture workspaces for Problem 10 edge cases E1-E6 under fixtures/edge-cases/.
/// Drops a clean Directory.Build.props and global.json in the fixtures root so the repo's root
/// Directory.Build.props (TargetFramework=net11.0) never interferes with multi-targeted fixtures.
/// </summary>
public static class EdgeCaseFixtures
{
    public static string GenerateAll(string fixturesRoot)
    {
        var edgeRoot = Path.Combine(fixturesRoot, "edge-cases");
        if (Directory.Exists(edgeRoot))
            Directory.Delete(edgeRoot, recursive: true);

        Directory.CreateDirectory(edgeRoot);

        // Isolate from parent repo Directory.Build.props
        File.WriteAllText(Path.Combine(edgeRoot, "Directory.Build.props"), "<Project />\n");
        File.WriteAllText(Path.Combine(edgeRoot, "global.json"), """
            {
              "sdk": {
                "version": "11.0.100",
                "rollForward": "latestPatch"
              }
            }
            """);

        CreateE1(Path.Combine(edgeRoot, "E1_Slnx"));
        CreateE2(Path.Combine(edgeRoot, "E2_MultiTarget"));
        CreateE3(Path.Combine(edgeRoot, "E3_SourceGen"));
        CreateE4(Path.Combine(edgeRoot, "E4_LinkedFile"));
        CreateE5(Path.Combine(edgeRoot, "E5_Unrestored"));
        CreateE6(Path.Combine(edgeRoot, "E6_PartialFailure"));

        // Restore E1, E2, E3, E4, and E6 HealthyApp (not E5, and not E6 Broken!)
        RunDotnetRestore(Path.Combine(edgeRoot, "E1_Slnx", "E1.slnx"));
        RunDotnetRestore(Path.Combine(edgeRoot, "E2_MultiTarget", "E2.slnx"));
        RunDotnetRestore(Path.Combine(edgeRoot, "E3_SourceGen", "E3.SourceGen.csproj"));
        RunDotnetRestore(Path.Combine(edgeRoot, "E4_LinkedFile", "E4.slnx"));
        RunDotnetRestore(Path.Combine(edgeRoot, "E6_PartialFailure", "HealthyApp", "E6.HealthyApp.csproj"));
        // Note: E5 intentionally has NO dotnet restore (no obj/project.assets.json).

        return edgeRoot;
    }

    private static void CreateE1(string dir)
    {
        var coreDir = Path.Combine(dir, "E1.Core");
        var appDir = Path.Combine(dir, "E1.App");
        Directory.CreateDirectory(coreDir);
        Directory.CreateDirectory(appDir);

        File.WriteAllText(Path.Combine(coreDir, "E1.Core.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <LangVersion>15.0</LangVersion>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(coreDir, "Calculator.cs"), """
            namespace E1.Core;

            /// <summary>Performs deterministic integer arithmetic.</summary>
            public sealed class Calculator
            {
                /// <summary>Adds two integers and returns the sum.</summary>
                public int Add(int left, int right) => checked(left + right);
            }
            """);

        File.WriteAllText(Path.Combine(appDir, "E1.App.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <LangVersion>15.0</LangVersion>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="..\E1.Core\E1.Core.csproj" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(appDir, "OrderTotalService.cs"), """
            using E1.Core;

            namespace E1.App;

            public sealed class OrderTotalService
            {
                private readonly Calculator _calc = new();

                public int ComputeTotal(int subtotal, int tax) => _calc.Add(subtotal, tax);
            }
            """);

        File.WriteAllText(Path.Combine(dir, "E1.slnx"), """
            <Solution>
              <Project Path="E1.Core/E1.Core.csproj" />
              <Project Path="E1.App/E1.App.csproj" />
            </Solution>
            """);

        // Also generate a classic .sln so we verify .slnx, .sln, and .csproj side-by-side
        File.WriteAllText(Path.Combine(dir, "E1.sln"), """
            Microsoft Visual Studio Solution File, Format Version 12.00
            # Visual Studio Version 17
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "E1.Core", "E1.Core\E1.Core.csproj", "{11111111-1111-1111-1111-111111111111}"
            EndProject
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "E1.App", "E1.App\E1.App.csproj", "{22222222-2222-2222-2222-222222222222}"
            EndProject
            Global
            	GlobalSection(SolutionConfigurationPlatforms) = preSolution
            		Debug|Any CPU = Debug|Any CPU
            	EndGlobalSection
            	GlobalSection(ProjectConfigurationPlatforms) = postSolution
            		{11111111-1111-1111-1111-111111111111}.Debug|Any CPU.ActiveCfg = Debug|Any CPU
            		{11111111-1111-1111-1111-111111111111}.Debug|Any CPU.Build.0 = Debug|Any CPU
            		{22222222-2222-2222-2222-222222222222}.Debug|Any CPU.ActiveCfg = Debug|Any CPU
            		{22222222-2222-2222-2222-222222222222}.Debug|Any CPU.Build.0 = Debug|Any CPU
            	EndGlobalSection
            EndGlobal
            """);
    }

    private static void CreateE2(string dir)
    {
        var mtDir = Path.Combine(dir, "E2.MultiTarget");
        var singleDir = Path.Combine(dir, "E2.SingleNet8");
        Directory.CreateDirectory(mtDir);
        Directory.CreateDirectory(singleDir);

        File.WriteAllText(Path.Combine(mtDir, "E2.MultiTarget.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net8.0;net10.0;net11.0</TargetFrameworks>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(mtDir, "PlatformFeature.cs"), """
            namespace E2.MultiTarget;

            public sealed class PlatformFeature
            {
                public string GetRuntimeTag()
                {
            #if NET11_0_OR_GREATER
                    return "net11";
            #elif NET10_0_OR_GREATER
                    return "net10";
            #else
                    return "net8";
            #endif
                }

            #if NET11_0_OR_GREATER
                public int Net11OnlyHelper(int x) => x * 11;
            #endif
            }
            """);

        // Also include a single-targeted net8.0 sibling in E2.slnx to test what happens if
        // someone passes global TargetFramework=net11.0 to OpenSolutionAsync!
        File.WriteAllText(Path.Combine(singleDir, "E2.SingleNet8.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(singleDir, "LegacyWidget.cs"), """
            namespace E2.SingleNet8;

            public sealed class LegacyWidget
            {
                public string Name => "Legacy";
            }
            """);

        File.WriteAllText(Path.Combine(dir, "E2.slnx"), """
            <Solution>
              <Project Path="E2.MultiTarget/E2.MultiTarget.csproj" />
              <Project Path="E2.SingleNet8/E2.SingleNet8.csproj" />
            </Solution>
            """);
    }

    private static void CreateE3(string dir)
    {
        Directory.CreateDirectory(dir);

        File.WriteAllText(Path.Combine(dir, "E3.SourceGen.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <LangVersion>15.0</LangVersion>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(dir, "OrderParser.cs"), """
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using System.Text.RegularExpressions;

            namespace E3.SourceGen;

            public sealed record OrderDto(string Code, decimal Amount);

            [JsonSerializable(typeof(OrderDto))]
            public partial class OrderJsonContext : JsonSerializerContext
            {
            }

            public partial class OrderParser
            {
                [GeneratedRegex(@"^ORD-\d{6}$", RegexOptions.CultureInvariant)]
                private static partial Regex OrderCodeRegex();

                public bool IsValidCode(string code) => OrderCodeRegex().IsMatch(code);

                public string Serialize(OrderDto dto) =>
                    JsonSerializer.Serialize(dto, OrderJsonContext.Default.OrderDto);
            }
            """);

        // Also include an auto-generated file on disk to test file-filter exclusion
        File.WriteAllText(Path.Combine(dir, "LegacyForm.Designer.cs"), """
            // <auto-generated>
            // This file was generated by a tool.
            // </auto-generated>
            namespace E3.SourceGen;

            public sealed class LegacyFormDesigner
            {
                public void InitializeComponent() { }
            }
            """);
    }

    private static void CreateE4(string dir)
    {
        var sharedDir = Path.Combine(dir, "Shared");
        var projADir = Path.Combine(dir, "E4.ProjA");
        var projBDir = Path.Combine(dir, "E4.ProjB");
        Directory.CreateDirectory(sharedDir);
        Directory.CreateDirectory(projADir);
        Directory.CreateDirectory(projBDir);

        File.WriteAllText(Path.Combine(sharedDir, "SharedUtil.cs"), """
            namespace E4.Shared;

            public static class SharedUtil
            {
                public static string GetMode()
                {
            #if FEATURE_A
                    return "A";
            #elif FEATURE_B
                    return "B";
            #else
                    return "NONE";
            #endif
                }
            }
            """);

        File.WriteAllText(Path.Combine(projADir, "E4.ProjA.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
                <DefineConstants>$(DefineConstants);FEATURE_A</DefineConstants>
              </PropertyGroup>
              <ItemGroup>
                <Compile Include="..\Shared\SharedUtil.cs" Link="SharedUtil.cs" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(projADir, "ServiceA.cs"), """
            using E4.Shared;
            namespace E4.ProjA;
            public sealed class ServiceA { public string Run() => SharedUtil.GetMode(); }
            """);

        File.WriteAllText(Path.Combine(projBDir, "E4.ProjB.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
                <DefineConstants>$(DefineConstants);FEATURE_B</DefineConstants>
              </PropertyGroup>
              <ItemGroup>
                <Compile Include="..\Shared\SharedUtil.cs" Link="SharedUtil.cs" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(projBDir, "ServiceB.cs"), """
            using E4.Shared;
            namespace E4.ProjB;
            public sealed class ServiceB { public string Run() => SharedUtil.GetMode(); }
            """);

        File.WriteAllText(Path.Combine(dir, "E4.slnx"), """
            <Solution>
              <Project Path="E4.ProjA/E4.ProjA.csproj" />
              <Project Path="E4.ProjB/E4.ProjB.csproj" />
            </Solution>
            """);
    }

    private static void CreateE5(string dir)
    {
        Directory.CreateDirectory(dir);

        File.WriteAllText(Path.Combine(dir, "E5.Unrestored.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Humanizer.Core" Version="2.14.1" />
                <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="11.0.0" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(dir, "DiBootstrapper.cs"), """
            using Humanizer;
            using Microsoft.Extensions.DependencyInjection;

            namespace E5.Unrestored;

            public static class DiBootstrapper
            {
                public static string Label(int count) => "order".ToQuantity(count);

                public static IServiceProvider Build()
                {
                    var services = new ServiceCollection();
                    return services.BuildServiceProvider();
                }
            }
            """);
    }

    private static void CreateE6(string dir)
    {
        var healthyDir = Path.Combine(dir, "HealthyApp");
        var brokenXmlDir = Path.Combine(dir, "BrokenXml");
        var missingImportDir = Path.Combine(dir, "MissingImport");
        var brokenCodeDir = Path.Combine(dir, "BrokenCode");
        Directory.CreateDirectory(healthyDir);
        Directory.CreateDirectory(brokenXmlDir);
        Directory.CreateDirectory(missingImportDir);
        Directory.CreateDirectory(brokenCodeDir);

        File.WriteAllText(Path.Combine(healthyDir, "E6.HealthyApp.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(healthyDir, "HealthyService.cs"), """
            namespace E6.HealthyApp;

            public sealed class HealthyService
            {
                public string Ping(string name) => $"Hello, {name}!";
            }
            """);

        // Broken sibling #1: malformed csproj XML (genuine MSBuild load error -> WorkspaceFailed)
        File.WriteAllText(Path.Combine(brokenXmlDir, "E6.BrokenXml.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup
            </Project>
            """);

        // Broken sibling #2: missing MSBuild <Import> (tests Roslyn IgnoreMissingImports behavior)
        File.WriteAllText(Path.Combine(missingImportDir, "E6.MissingImport.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
              <Import Project="DoesNotExist\Missing.targets" />
            </Project>
            """);

        // Broken sibling #3: C# syntax error + unrestored NuGet
        File.WriteAllText(Path.Combine(brokenCodeDir, "E6.BrokenCode.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Humanizer.Core" Version="2.14.1" />
              </ItemGroup>
            </Project>
            """);

        File.WriteAllText(Path.Combine(brokenCodeDir, "BrokenCode.cs"), """
            namespace E6.BrokenCode;
            public class Broken { public void Bad( { }
            """);

        File.WriteAllText(Path.Combine(dir, "E6.slnx"), """
            <Solution>
              <Project Path="HealthyApp/E6.HealthyApp.csproj" />
              <Project Path="BrokenXml/E6.BrokenXml.csproj" />
              <Project Path="MissingImport/E6.MissingImport.csproj" />
              <Project Path="BrokenCode/E6.BrokenCode.csproj" />
            </Solution>
            """);
    }

    public static void RunDotnetRestore(string targetPath)
    {
        var psi = new ProcessStartInfo("dotnet", $"restore \"{targetPath}\" --nologo -v quiet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet restore");
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"dotnet restore failed for {targetPath} (exit {p.ExitCode}):\n{stdout}\n{stderr}");
    }
}
