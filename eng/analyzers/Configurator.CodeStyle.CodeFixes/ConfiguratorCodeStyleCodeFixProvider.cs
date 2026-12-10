using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;

namespace Configurator.CodeStyle.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ConfiguratorCodeStyleCodeFixProvider))]
[Shared]
public sealed class ConfiguratorCodeStyleCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ["CG0001", "CG0002", "CG0003", "CG0004"];

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (Diagnostic diagnostic in context.Diagnostics.Where(item => FixableDiagnosticIds.Contains(item.Id)))
        {
            ArgumentNameEdit? edit = await ArgumentNameEdit.TryCreateAsync(context.Document, diagnostic,
                context.CancellationToken).ConfigureAwait(false);
            if (edit is null)
                continue;

            string title = diagnostic.Id == "CG0004" ? "Remove redundant argument name" : "Name arguments";
            context.RegisterCodeFix(CodeAction.Create(title, _ => Task.FromResult(edit.Document), diagnostic.Id),
                diagnostic);
        }
    }
}
