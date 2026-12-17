// FILE: src/GreatEmailApp/Views/Dialogs/AddAccountDialog.xaml.cs
// Created: 2026-04-29 | Revised: 2026-12-17 | Rev: 3
// Changed by: Claude Opus 5.5 on behalf of James Reed
// Rev 3: the password form refuses an address that's already in the app, like
//        the sign-in buttons do (FIX-2026-12-17-004).
// Rev 2: Sign in with Microsoft / Google — browser sign-in, test, save (P3-4).

using System.Threading;
using System.Windows;
using GreatEmailApp.Core.Auth;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;
using GreatEmailApp.ViewModels;

namespace GreatEmailApp.Views.Dialogs;

public partial class AddAccountDialog : Window
{
    private readonly AddAccountViewModel _vm;
    private readonly ICredentialStore _creds;
    private readonly IAccountStore _accountStore;
    private CancellationTokenSource? _cts;

    /// <summary>The created Account on success, null if cancelled.</summary>
    public Account? Result { get; private set; }

    public AddAccountDialog(IImapService imap, ICredentialStore creds, IAccountStore accountStore)
    {
        InitializeComponent();
        _creds = creds;
        _accountStore = accountStore;
        _vm = new AddAccountViewModel(imap);
        DataContext = _vm;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        DialogResult = false;
        Close();
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_vm.ImapHost) || string.IsNullOrWhiteSpace(_vm.Username))
        {
            MessageBox.Show(this, "Fill in IMAP server and username first.", "Test Connection",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var pwd = PasswordBox.Password;
        if (string.IsNullOrEmpty(pwd))
        {
            MessageBox.Show(this, "Enter a password to test.", "Test Connection",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        TestBtn.IsEnabled = false;
        SaveBtn.IsEnabled = false;
        _cts?.Cancel();
        _cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await _vm.TestAsync(pwd, _cts.Token);
        }
        finally
        {
            TestBtn.IsEnabled = true;
            SaveBtn.IsEnabled = true;
            // NOTE: pwd reference is local; nothing else holds it. PasswordBox
            // keeps its own SecureString-backed copy until the window closes.
        }
    }

    private void MicrosoftSignIn_Click(object sender, RoutedEventArgs e) => _ = SignInAndAddAsync(MailAuthMethod.Microsoft);
    private void GoogleSignIn_Click(object sender, RoutedEventArgs e) => _ = SignInAndAddAsync(MailAuthMethod.Google);

    /// <summary>
    /// Browser sign-in → fill the form → test IMAP with the token → save the
    /// account. The refresh token is kept only if the test passes.
    /// </summary>
    private async Task SignInAndAddAsync(string method)
    {
        var name = MailAuthMethod.ProviderName(method);
        if (!App.MailOAuth.IsConfigured(method))
        {
            MessageBox.Show(this,
                $"{name} sign-in isn't set up in this copy of the app yet (it needs the app's {name} client ID in appsettings.json).",
                "Add Account", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SetBusy(true);
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Account? account = null;
        try
        {
            _vm.TestStatus = TestStatus.Testing;
            _vm.TestMessage = $"Waiting for you to sign in to {name} in your browser…";
            var hint = _vm.EmailAddress.Contains('@') ? _vm.EmailAddress : null;
            var signIn = await App.MailOAuth.SignInAsync(method, hint, ct);
            if (IsLoaded) Activate();   // bring the dialog back in front of the browser
            if (signIn is Result<MailSignInResult>.Fail sf)
            {
                _vm.TestStatus = TestStatus.Failed;
                _vm.TestMessage = sf.Error;
                return;
            }
            var result = ((Result<MailSignInResult>.Ok)signIn).Value;

            var already = Account.FindByEmail(_accountStore.LoadAll(), result.EmailAddress);
            if (already is not null)
            {
                _vm.TestStatus = TestStatus.Failed;
                _vm.TestMessage = $"{result.EmailAddress} is already in the app. To fix its sign-in, use \"Sign in again\" under it in the sidebar.";
                return;
            }

            _vm.ApplySignIn(result);
            account = _vm.ToAccount();   // one Id for the token file and the saved account
            App.MailOAuth.SaveSignIn(account.Id, result);

            var marker = MailAuthMethod.CredentialMarker(method);
            _vm.TestMessage = $"Signed in as {result.EmailAddress}. Checking the mailbox…";
            using var testCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            testCts.CancelAfter(TimeSpan.FromSeconds(30));
            var test = await App.Imap.TestConnectionAsync(account, marker, testCts.Token);
            if (test is Result<bool>.Fail tf)
            {
                App.MailOAuth.Forget(account.Id);
                account = null;
                _vm.ClearSignIn();
                _vm.TestStatus = TestStatus.Failed;
                _vm.TestMessage = tf.Error;
                return;
            }

            var existing = _accountStore.LoadAll().ToList();
            existing.Add(account);
            _accountStore.Save(existing);
            // A marker, not a password — keeps every "has credentials?" check working.
            // Not pushed to the password vault: a sign-in can't move between PCs.
            _creds.Save(account.Id, account.Username, marker);

            Result = account;
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            if (account is not null) App.MailOAuth.Forget(account.Id);
            _vm.ClearSignIn();
            _vm.TestStatus = TestStatus.Failed;
            _vm.TestMessage = ex is OperationCanceledException ? "Cancelled." : $"Sign-in failed: {ex.Message}";
        }
        finally
        {
            if (IsLoaded) SetBusy(false);
        }
    }

    private void ShowAlreadyAdded(string emailAddress) =>
        MessageBox.Show(this,
            $"{emailAddress.Trim()} is already in the app, so it wasn't added again.",
            "Add Account", MessageBoxButton.OK, MessageBoxImage.Information);

    private void SetBusy(bool busy)
    {
        MicrosoftBtn.IsEnabled = GoogleBtn.IsEnabled = TestBtn.IsEnabled = SaveBtn.IsEnabled = !busy;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_vm.EmailAddress))
        {
            MessageBox.Show(this, "Email address is required.", "Add Account",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (Account.FindByEmail(_accountStore.LoadAll(), _vm.EmailAddress) is not null)
        {
            ShowAlreadyAdded(_vm.EmailAddress);
            return;
        }

        var pwd = PasswordBox.Password;
        if (string.IsNullOrEmpty(pwd))
        {
            MessageBox.Show(this, "Enter the account password.", "Add Account",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Always test before saving — surface auth/host errors up front rather than
        // saving a broken account and confusing the user later.
        SaveBtn.IsEnabled = false;
        TestBtn.IsEnabled = false;
        _cts?.Cancel();
        _cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        try
        {
            var test = await _vm.TestAsync(pwd, _cts.Token);
            if (test is not Result<bool>.Ok)
            {
                MessageBox.Show(this,
                    $"Couldn't sign in: {_vm.TestMessage}\n\nFix the settings or click Test Connection to retry.",
                    "Connection failed",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var account = _vm.ToAccount();

            // Persist account config (no password), then password to credential store.
            var existing = _accountStore.LoadAll().ToList();
            // Checked again: a sync can add the account while the test runs.
            if (Account.FindByEmail(existing, account.EmailAddress) is not null)
            {
                ShowAlreadyAdded(account.EmailAddress);
                return;
            }
            existing.Add(account);
            _accountStore.Save(existing);
            _creds.Save(account.Id, account.Username, pwd);

            // Push the new password into the cloud vault if it's unlocked on this PC.
            // If it's locked or not set up yet, skip silently — the user can run
            // Settings → Sync → Set up / Unlock later, which sweeps in any missing
            // accounts at that point. Fire-and-forget; a failed push doesn't block save.
            if (App.Vault?.IsUnlocked == true)
                _ = App.Vault.UpsertPasswordAsync(account.Id, pwd);

            Result = account;
            DialogResult = true;
            Close();
        }
        finally
        {
            SaveBtn.IsEnabled = true;
            TestBtn.IsEnabled = true;
        }
    }
}
