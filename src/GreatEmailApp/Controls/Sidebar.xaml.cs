// FILE: src/GreatEmailApp/Controls/Sidebar.xaml.cs
// Created: 2026-04-29 | Revised: 2026-12-04 | Rev: 8
// Changed by: Claude Opus 5.5 on behalf of James Reed
// Rev 8: "Sign in with Microsoft / Google" again for OAuth accounts (P3-4).
// Rev 7: folder rows accept a dragged message (same account only) and move it (P1-4b).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GreatEmailApp.ViewModels;

namespace GreatEmailApp.Controls;

public partial class Sidebar : UserControl
{
    public Sidebar()
    {
        InitializeComponent();
    }

    private void AccountHeader_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is AccountViewModel acc)
        {
            acc.IsExpanded = !acc.IsExpanded;
            e.Handled = true;
        }
    }

    private void Priority_Click(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.ShowPriorityCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void Flagged_Click(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.ShowFlaggedCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void FolderRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is FolderViewModel folder
            && DataContext is MainViewModel vm)
        {
            vm.SelectFolderCommand.Execute(folder);
            e.Handled = true;
        }
    }

    // ----- Drop a message from the mail list onto a folder (P1-4b) ----- //

    /// <summary>The dragged message when <paramref name="folder"/> can take it; null otherwise.</summary>
    private static MessageViewModel? DroppableMessage(DragEventArgs e, FolderViewModel folder)
    {
        if (e.Data.GetData(MailList.MessageDragFormat) is not MessageViewModel msg) return null;
        if (string.IsNullOrEmpty(folder.Model.FullPath)) return null;              // Outbox: no IMAP folder
        if (folder.Model.AccountId != msg.Model.AccountId) return null;            // IMAP can't move across accounts
        if (folder.Model.FullPath == msg.Model.FolderId) return null;              // already there
        return msg;
    }

    private void FolderRow_DragOver(object sender, DragEventArgs e)
    {
        if (sender is Border row && row.Tag is FolderViewModel folder && DroppableMessage(e, folder) is not null)
        {
            e.Effects = DragDropEffects.Move;
            row.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void FolderRow_DragLeave(object sender, DragEventArgs e)
    {
        // Back to the template's transparent outline.
        if (sender is Border row) row.ClearValue(Border.BorderBrushProperty);
    }

    private void FolderRow_Drop(object sender, DragEventArgs e)
    {
        if (sender is not Border row || row.Tag is not FolderViewModel folder) return;
        row.ClearValue(Border.BorderBrushProperty);
        e.Handled = true;
        if (DroppableMessage(e, folder) is { } msg && DataContext is MainViewModel vm)
            vm.MoveToFolderCommand.Execute((msg, folder)); // same move as right-click → Move to
    }

    private void FolderRow_RightClick(object sender, MouseButtonEventArgs e)
    {
        // Select the folder before opening the menu so any actions act on it.
        if (sender is FrameworkElement fe && fe.Tag is FolderViewModel folder
            && DataContext is MainViewModel vm)
        {
            vm.SelectFolderCommand.Execute(folder);
        }
    }

    private void FolderCaret_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is FolderViewModel folder && folder.HasChildren)
        {
            folder.IsExpanded = !folder.IsExpanded;
            e.Handled = true;
        }
    }

    private void EnterPassword_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: AccountViewModel acc }
            || DataContext is not MainViewModel vm) return;

        if (acc.IsOAuth)
        {
            _ = SignInAgainAsync(acc, vm, (FrameworkElement)sender);
            return;
        }

        var dlg = new GreatEmailApp.Views.Dialogs.EnterPasswordDialog(acc.Model, App.Imap, App.Credentials)
        {
            Owner = Window.GetWindow(this),
        };
        if (dlg.ShowDialog() == true)
            vm.OnPasswordEntered(acc);
    }

    /// <summary>
    /// New PC, or the provider dropped the sign-in: browser sign-in for the
    /// account's own address, then reload it. A password vault can't carry an
    /// OAuth sign-in between PCs, so this happens once per PC.
    /// </summary>
    private async Task SignInAgainAsync(AccountViewModel acc, MainViewModel vm, FrameworkElement button)
    {
        var account = acc.Model;
        var name = Core.Auth.MailAuthMethod.ProviderName(account.AuthMethod);
        var owner = Window.GetWindow(this);
        button.IsEnabled = false;
        try
        {
            vm.StatusMessage = $"Waiting for you to sign in to {name} in your browser…";
            var r = await App.MailOAuth.SignInAsync(account.AuthMethod, account.EmailAddress);
            owner?.Activate();
            if (r is Core.Services.Result<Core.Auth.MailSignInResult>.Fail f)
            {
                vm.StatusMessage = f.Error;
                MessageBox.Show(owner!, f.Error, $"Sign in with {name}", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var signIn = ((Core.Services.Result<Core.Auth.MailSignInResult>.Ok)r).Value;
            if (!string.Equals(signIn.EmailAddress, account.EmailAddress, StringComparison.OrdinalIgnoreCase))
            {
                var msg = $"You signed in as {signIn.EmailAddress}, but this account is {account.EmailAddress}. Sign in again with {account.EmailAddress}.";
                vm.StatusMessage = msg;
                MessageBox.Show(owner!, msg, $"Sign in with {name}", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            App.MailOAuth.SaveSignIn(account.Id, signIn);
            App.Credentials.Save(account.Id, account.Username,
                Core.Auth.MailAuthMethod.CredentialMarker(account.AuthMethod));
            vm.OnPasswordEntered(acc);
        }
        finally { button.IsEnabled = true; }
    }

    private void AddAccount_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new GreatEmailApp.Views.Dialogs.AddAccountDialog(App.Imap, App.Credentials, App.Accounts)
        {
            Owner = Window.GetWindow(this),
        };
        if (dlg.ShowDialog() == true && dlg.Result is not null
            && DataContext is ViewModels.MainViewModel vm)
        {
            vm.OnAccountAdded(dlg.Result);
        }
    }

    // ── Folder context-menu helpers ──────────────────────────────────

    private static FolderViewModel? TargetOf(object sender)
    {
        if (sender is MenuItem mi
            && FindContextMenu(mi) is { PlacementTarget: FrameworkElement target }
            && target.Tag is FolderViewModel folder)
            return folder;
        return null;
    }

    private static ContextMenu? FindContextMenu(DependencyObject d)
    {
        while (d is not null)
        {
            if (d is ContextMenu cm) return cm;
            d = LogicalTreeHelper.GetParent(d) ?? System.Windows.Media.VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && TargetOf(sender) is FolderViewModel f)
            vm.SelectFolderCommand.Execute(f);
    }

    private void MarkFolderRead_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && TargetOf(sender) is FolderViewModel f)
            vm.MarkFolderReadCommand.Execute(f);
    }

    // Folder rules (roadmap P2-1c) — the senders/domains filed into this folder.
    private void FolderRules_Click(object sender, RoutedEventArgs e)
    {
        if (TargetOf(sender) is FolderViewModel f && !string.IsNullOrEmpty(f.Model.FullPath))
            new GreatEmailApp.Views.Dialogs.FolderRulesDialog(f.Model) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    // Run rules now, preset to just this folder (roadmap P2-1a).
    private void RunRulesOnFolder_Click(object sender, RoutedEventArgs e)
    {
        if (TargetOf(sender) is FolderViewModel f && !string.IsNullOrEmpty(f.Model.FullPath))
            new GreatEmailApp.Views.Dialogs.RunRulesDialog(f.Model.AccountId, f.Model.FullPath)
                { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void NewSubfolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && TargetOf(sender) is FolderViewModel f)
            vm.NewSubfolderCommand.Execute(f);
    }

    private void RenameFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && TargetOf(sender) is FolderViewModel f)
            vm.RenameFolderCommand.Execute(f);
    }

    private void DeleteFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && TargetOf(sender) is FolderViewModel f)
            vm.DeleteFolderCommand.Execute(f);
    }

    private void EmptyFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && TargetOf(sender) is FolderViewModel f)
            vm.EmptyFolderCommand.Execute(f);
    }

    // ── Account-header context menu ──────────────────────────────────

    private static AccountViewModel? AccountTargetOf(object sender)
    {
        if (sender is MenuItem mi
            && FindContextMenu(mi) is { PlacementTarget: FrameworkElement target }
            && target.Tag is AccountViewModel acc)
            return acc;
        return null;
    }

    private void NewTopLevelFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && AccountTargetOf(sender) is AccountViewModel acc)
            vm.NewTopLevelFolderCommand.Execute(acc);
    }
}
