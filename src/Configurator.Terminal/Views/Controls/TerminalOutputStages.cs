namespace Configurator.Terminal.Views.Controls;

using Configurator.Terminal.Views.Layout;
using global::Terminal.Gui.ViewBase;
using global::Terminal.Gui.Views;

/// <summary>Handles the review stage as one group of views attached to the workbench.</summary>
internal sealed class TerminalReviewStage
{
    internal required Label Summary { get; init; }
    internal required Button Jump { get; init; }
    internal required Button Find { get; init; }
    internal required Label ArtifactLabel { get; init; }
    internal required Button Artifact { get; init; }
    internal required Button SelectOutput { get; init; }
    internal required Label Comparison { get; init; }
    internal required Label FileLabel { get; init; }
    internal required TextField ImportPath { get; init; }
    internal required Button Import { get; init; }
    internal required Button FillImport { get; init; }
    internal required Button NextFinding { get; init; }

    internal void Attach(View owner) =>
        owner.Add(Summary, Jump, Find, ArtifactLabel, Artifact, SelectOutput, Comparison, FileLabel,
            ImportPath, Import, FillImport, NextFinding);

    internal void SetVisible(bool visible)
    {
        Summary.Visible = Jump.Visible = Find.Visible = visible;
        Artifact.Visible = SelectOutput.Visible = ArtifactLabel.Visible = visible;
        FileLabel.Visible = ImportPath.Visible = Import.Visible = FillImport.Visible = visible;
        NextFinding.Visible = Comparison.Visible = visible;
    }

    internal void Arrange(TerminalWorkbenchLayout layout)
    {
        layout.Row(Summary);
        layout.Buttons(Jump, Find);
        layout.Row(ArtifactLabel, 2);
        layout.Buttons(Artifact, SelectOutput);
        layout.ImportComparison(comparison: Comparison, fileLabel: FileLabel, ImportPath);
        layout.Buttons(Import, FillImport, NextFinding);
    }
}

/// <summary>Places publication actions, optional output guidance and settled receipts.</summary>
internal sealed class TerminalFilesStage
{
    internal required Label Summary { get; init; }
    internal required Button Validate { get; init; }
    internal required Button Prepare { get; init; }
    internal required Button Save { get; init; }
    internal required Button ClearPrivate { get; init; }
    internal required Button NextOutcome { get; init; }
    internal required Button NextAttempt { get; init; }
    internal required Label Receipt { get; init; }
    internal required Label NextActions { get; init; }

    internal void Attach(View owner)
    {
        NextOutcome.Enabled = NextAttempt.Enabled = false;
        owner.Add(Summary, Validate, Prepare, Save, ClearPrivate, NextOutcome, NextAttempt, Receipt, NextActions);
    }

    internal void SetVisible(bool visible, int proposalCount)
    {
        Summary.Visible = Validate.Visible = Prepare.Visible = Save.Visible = ClearPrivate.Visible = visible;
        NextOutcome.Visible = NextAttempt.Visible = Receipt.Visible = visible;
        NextActions.Visible = visible && proposalCount > 0;
    }

    internal void Arrange(TerminalWorkbenchLayout layout)
    {
        layout.Row(Summary, 2);
        layout.Gap();
        layout.Buttons(Validate, Prepare, Save, ClearPrivate);
        layout.Gap();
        layout.Buttons(NextOutcome, NextAttempt);
        layout.Receipt(actions: NextActions, receipt: Receipt);
    }
}
