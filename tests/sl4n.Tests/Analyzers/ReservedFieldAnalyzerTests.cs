using System.Collections.Immutable;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.Extensions.Logging;
using Sl4n.Analyzers;
using Xunit;

namespace Sl4n.Tests;

/// <summary>
/// SL4N001 (R11, review 2026-12-12): the build fails on a constant template that names a
/// placeholder after a field sl4n writes itself — the value would be dropped at run time.
/// </summary>
public sealed class ReservedFieldAnalyzerTests
{
    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string body)
    {
        string source = $$"""
            using Microsoft.Extensions.Logging;
            public static partial class Calls
            {
                {{body}}
            }
            """;
        IEnumerable<MetadataReference> references =
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(ILogger).Assembly.Location)
            .Distinct()
            .Select(p => MetadataReference.CreateFromFile(p));
        CSharpCompilation compilation = CSharpCompilation.Create("Consumer",
            [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        ImmutableArray<Diagnostic> all = await compilation
            .WithAnalyzers([new ReservedFieldAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();
        return all.Where(d => d.Id == ReservedFieldAnalyzer.DiagnosticId).ToImmutableArray();
    }

    [Theory]
    [InlineData("""static void M(ILogger l) => l.LogInformation("charged {level}", "gold");""", "level")]
    [InlineData("""static void M(ILogger l) => l.LogError("failed: {exception}", "x");""", "exception")]
    [InlineData("""static void M(ILogger l) => l.Log(LogLevel.Warning, "at {timestamp:O}", 1);""", "timestamp")]
    [InlineData("""static void M(ILogger l) => l.LogDebug(new EventId(1), "in {category,10}", "c");""", "category")]
    [InlineData("""static System.IDisposable? M(ILogger l) => l.BeginScope("for {message}", "m");""", "message")]
    [InlineData("""static readonly System.Action<ILogger, int, System.Exception?> D = LoggerMessage.Define<int>(LogLevel.Information, new EventId(1), "kept {retentionDays}");""", "retentionDays")]
    [InlineData("""[LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "charged {level}")] static partial void Charged(ILogger l, string level);""", "level")]
    [InlineData("""[LoggerMessage(1, LogLevel.Information, "class {retentionClass}")] static partial void Classed(ILogger l, string retentionClass);""", "retentionClass")]
    public async Task A_reserved_placeholder_fails_the_build(string call, string name)
    {
        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(call);

        Diagnostic diagnostic = diagnostics.Should().ContainSingle().Subject;
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
        diagnostic.GetMessage().Should().StartWith($"'{name}' is a field sl4n writes itself").And.Contain("reserved");
    }

    [Theory]
    [InlineData("""static void M(ILogger l) => l.LogInformation("tier {Level}", "gold");""")]                     // exact names only
    [InlineData("""static void M(ILogger l) => l.LogInformation("literal {{level}} braces");""")]                 // escaped
    [InlineData("""static void M(ILogger l, string t) => l.LogInformation(t, "gold");""")]                        // not a constant: the runtime net covers it
    [InlineData("""static void M(ILogger l) => l.LogInformation("charged {Amount} by {UserId}", 1, 2);""")]
    [InlineData("""static string M() => string.Format("{0} {level}", 1);""")]                                     // not a logging call
    public async Task Anything_else_is_left_alone(string call)
    {
        (await AnalyzeAsync(call)).Should().BeEmpty();
    }

    [Fact]
    public async Task Two_reserved_placeholders_are_two_diagnostics()
    {
        (await AnalyzeAsync("""static void M(ILogger l) => l.LogInformation("{level} {message}", 1, 2);"""))
            .Should().HaveCount(2);
    }

    [Fact]
    public void Placeholders_are_read_like_MEL_reads_them()
    {
        ReservedFieldAnalyzer.Placeholders("a {x} {{y}} {z,5} {w:N2} {v,-3:N} }}").Should().Equal("x", "z", "w", "v");
    }
}
