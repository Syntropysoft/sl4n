using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Sl4n.Analyzers;

/// <summary>
/// SL4N001: a message template names a placeholder after a field sl4n writes itself. At run time
/// the framework's value wins and the user's is dropped and reported; this catches the constant
/// templates before they run. Looks at the <c>ILogger</c> extension methods (<c>Log*</c>,
/// <c>BeginScope</c>), <c>LoggerMessage.Define*</c> and <c>[LoggerMessage]</c>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ReservedFieldAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "SL4N001";

    // The same list as Sl4n.Sl4nReservedFields.Names: a test keeps the two equal.
    internal static readonly ImmutableArray<string> ReservedNames = ImmutableArray.Create(
        "timestamp", "level", "category", "message", "exception",
        "retention", "retentionClass", "retentionDays", "retentionUntil");

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "A log placeholder uses a name sl4n reserves",
        messageFormat: "'{0}' is a field sl4n writes itself, so it is reserved and cannot be overlapped: " +
                       "the value logged under it would be dropped. Rename the placeholder. Reserved: {1}.",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "sl4n writes timestamp, level, category, message, exception and the retention fields " +
                     "into every entry. A placeholder with one of those names loses to the framework's " +
                     "value at run time, so the value would never reach the log.");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            INamedTypeSymbol? extensions = start.Compilation.GetTypeByMetadataName("Microsoft.Extensions.Logging.LoggerExtensions");
            INamedTypeSymbol? define     = start.Compilation.GetTypeByMetadataName("Microsoft.Extensions.Logging.LoggerMessage");
            INamedTypeSymbol? attribute  = start.Compilation.GetTypeByMetadataName("Microsoft.Extensions.Logging.LoggerMessageAttribute");
            if (extensions is null && define is null && attribute is null) return;

            start.RegisterOperationAction(op => AnalyzeInvocation(op, extensions, define), OperationKind.Invocation);
            if (attribute is not null)
                start.RegisterSymbolAction(sym => AnalyzeMethod(sym, attribute), SymbolKind.Method);
        });
    }

    private static readonly ImmutableHashSet<string> TemplateParameters =
        ImmutableHashSet.Create("message", "messageFormat", "formatString");

    private static void AnalyzeInvocation(OperationAnalysisContext context, INamedTypeSymbol? extensions, INamedTypeSymbol? define)
    {
        IInvocationOperation invocation = (IInvocationOperation)context.Operation;
        INamedTypeSymbol type = invocation.TargetMethod.ContainingType;
        if (!SymbolEqualityComparer.Default.Equals(type, extensions) && !SymbolEqualityComparer.Default.Equals(type, define))
            return;

        foreach (IArgumentOperation argument in invocation.Arguments)
        {
            if (argument.Parameter is null || !TemplateParameters.Contains(argument.Parameter.Name)) continue;
            if (argument.Value.ConstantValue is { HasValue: true, Value: string template })
                Report(template, argument.Value.Syntax.GetLocation(), context.ReportDiagnostic);
        }
    }

    private static void AnalyzeMethod(SymbolAnalysisContext context, INamedTypeSymbol attributeType)
    {
        foreach (AttributeData attribute in context.Symbol.GetAttributes())
        {
            if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, attributeType)) continue;

            string? template = attribute.NamedArguments.FirstOrDefault(a => a.Key == "Message").Value.Value as string;
            if (template is null && attribute.AttributeConstructor is { } ctor)
            {
                for (int i = 0; i < ctor.Parameters.Length && i < attribute.ConstructorArguments.Length; i++)
                    if (ctor.Parameters[i].Name == "message") template = attribute.ConstructorArguments[i].Value as string;
            }
            if (template is null) continue;

            Location location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
                                ?? context.Symbol.Locations.FirstOrDefault() ?? Location.None;
            Report(template, location, context.ReportDiagnostic);
        }
    }

    private static void Report(string template, Location location, System.Action<Diagnostic> report)
    {
        foreach (string name in Placeholders(template).Distinct())
            if (ReservedNames.Contains(name))
                report(Diagnostic.Create(Rule, location, name, string.Join(", ", ReservedNames)));
    }

    // The placeholder names of a MEL template, as LogValuesFormatter reads them: {{ and }} are
    // literal braces, and a name ends at ',' (alignment) or ':' (format).
    internal static IEnumerable<string> Placeholders(string template)
    {
        int i = 0;
        while (i < template.Length)
        {
            char c = template[i];
            if (c == '{' && i + 1 < template.Length && template[i + 1] == '{') { i += 2; continue; }
            if (c != '{') { i++; continue; }

            int close = template.IndexOf('}', i + 1);
            if (close < 0) yield break;
            string inner = template.Substring(i + 1, close - i - 1);
            int end = inner.IndexOfAny(new[] { ',', ':' });
            yield return end < 0 ? inner : inner.Substring(0, end);
            i = close + 1;
        }
    }
}
