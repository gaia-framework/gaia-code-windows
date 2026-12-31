using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private bool useRepository;

    private bool CanAttachRepository => access != null && access.CanAttachRepository(detail);

    private bool ChoosingRepository => (detail == null || CanAttachRepository) &&
        (access is not { RepositoryOptional: true } || useRepository);

    private bool ChatWithoutRepository => detail == null && access is { RepositoryOptional: true } && !ChoosingRepository;

    private bool CanSendToSelection => ChoosingRepository ? Target.SelectedItem is CodeTarget :
        ChatWithoutRepository || detail is { CanContinue: true } or { CanQueue: true };

    private bool WorkspaceMedia => !ChatWithoutRepository && detail is not { ChatOnly: true };

    private void FitRepositoryOptions(object sender, SizeChangedEventArgs args)
    {
        if (!closed && sender is StackPanel panel)
            panel.Orientation = args.NewSize.Width < 365 ? Orientation.Vertical : Orientation.Horizontal;
    }

    private void ChooseRepository(object sender, RoutedEventArgs args)
    {
        useRepository = !useRepository;
        TaskBranch.Text = "";
        Target.SelectedItem = null;
        Checkout.Clear();
        Render();
        if (ChoosingRepository) Target.IsDropDownOpen = true;
    }

    private void RenderRepositoryPicker(bool create, CodeSession? session)
    {
        var hasTargets = access is { Targets.Length: > 0 };
        var optional = access is { RepositoryOptional: true };
        var choosing = ChoosingRepository;
        var manage = access is { CanManageRepositories: true };
        var suggestImport = manage && session is { ChatOnly: true, CanContinue: true };
        StartPanel.Visibility = Show((create || manage) && (session == null || CanAttachRepository || suggestImport));
        StartLogo.Visibility = StartHeading.Visibility = Show(session == null);
        RepositoryRow.Visibility = TargetDescription.Visibility = Show(choosing);
        RepositoryHeading.Visibility = Show(!optional);
        ChatOptions.Visibility = Show(optional || manage);
        ImportGitHub.Visibility = Show(manage);
        UseRepository.Visibility = Show(optional && (hasTargets || choosing));
        RepositoryIcon.Glyph = choosing ? "\uE711" : "\uE8B7";
        RepositoryLabel.Text = choosing ? "Remove selection" : "Choose repository";
        ChatHint.Text = optional ? ChatDescription(session, choosing) : "";
        ChatHint.Visibility = Show(ChatHint.Text.Length != 0);
        RefreshBranchOptions();
    }

    private string ChatDescription(CodeSession? session, bool choosing)
    {
        if (choosing) return session == null ? "" : "Sending attaches this repository to the conversation.";
        if (session == null) return access?.Targets?.Length > 0
            ? "Start with a question. You can add a repository later." : "Ask a question without opening a repository.";
        var suggestion = access?.Targets?.FirstOrDefault(item => item.Id == session.SuggestedTargetId);
        return suggestion != null ? $"Suggested repository · {suggestion.Caption}" : "";
    }
}
