using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Google.Apis.Auth.OAuth2;
using WifiHeatMap.Networking;

namespace WifiHeatMap1;

public partial class AccountSettingsWindow : Window
{
    private readonly string _token;
    private bool _google;
    private bool _busy;
    public bool RequiresSignIn { get; private set; }

    internal AccountSettingsWindow(string token)
    {
        _token = token;
        InitializeComponent();
        Loaded += async (_, _) => await ExecuteAsync(async () =>
        {
            var response = await NetworkClient.SendAsync("GET_ACCOUNT", _token);
            if (!response.Success) { SetStatus(response); return; }
            EmailText.Text = response.AccountEmail ?? "";
            NameBox.Text = response.AccountName ?? "";
            _google = response.GoogleAccount;
            PasswordPanel.Visibility = _google ? Visibility.Collapsed : Visibility.Visible;
            GoogleInfo.Visibility = _google ? Visibility.Visible : Visibility.Collapsed;
        });
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
    }

    private async Task ExecuteAsync(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        IsEnabled = false;
        try { await action(); }
        catch (Exception) { Status.Text = "The action could not be completed. Try again."; }
        finally
        {
            _busy = false;
            IsEnabled = true;
            if (RequiresSignIn) Close();
        }
    }

    private void SetStatus(ProtocolResponse response)
    {
        Status.Text = response.Code switch
        {
            "InvalidCredentials" => "Current password is incorrect.",
            "Locked" => "Too many attempts. Try again in five minutes.",
            "InvalidRegistration" => "New password must have 8 characters minimum and at most 72 UTF-8 bytes.",
            "InvalidGoogleToken" => "Google verification failed or the assertion was already used. Retry.",
            "InvalidSession" => "Session ended. Please sign in again.",
            "OK" => "Saved.",
            _ => "Action failed: " + response.Code
        };
        if (response.Code == "InvalidSession") RequiresSignIn = true;
    }

    private async void SaveName_Click(object sender, RoutedEventArgs e) =>
        await ExecuteAsync(async () => SetStatus(await NetworkClient.SendAsync("UPDATE_PROFILE", _token, NameBox.Text.Trim())));

    private async void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        if (NewPassword.Password != ConfirmPassword.Password || NewPassword.Password.Length < 8 ||
            Encoding.UTF8.GetByteCount(NewPassword.Password) > 72 || string.IsNullOrEmpty(CurrentPassword.Password))
        {
            Status.Text = "Check the current password, new password length and confirmation.";
            return;
        }
        if (MessageBox.Show("Changing the password signs you out. Make sure you have saved your work. Continue?",
            "Change password", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await ExecuteAsync(async () =>
        {
            var response = await NetworkClient.SendAsync("CHANGE_PASSWORD", _token, CurrentPassword.Password, NewPassword.Password);
            SetStatus(response);
            if (response.Success)
            {
                MessageBox.Show("Password updated. Please sign in again.", "Account");
                RequiresSignIn = true;
            }
        });
    }

    private async void DeleteAccount_Click(object sender, RoutedEventArgs e)
    {
        if (!_google && string.IsNullOrEmpty(CurrentPassword.Password))
        {
            Status.Text = "Enter your current password first.";
            return;
        }
        if (MessageBox.Show("Permanently delete this account and all its server projects? Save any unsaved work locally first.",
            "Delete account", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await ExecuteAsync(async () =>
        {
            string proof = CurrentPassword.Password;
            if (_google)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                var credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
                    new ClientSecrets { ClientId = "493364826582-rtolus8ijpt1fv36f36lp7j3qeqe6cna.apps.googleusercontent.com" },
                    new[] { "openid", "email", "profile" }, "account-confirmation", timeout.Token);
                await credential.RefreshTokenAsync(timeout.Token);
                proof = credential.Token.IdToken ?? "";
                if (string.IsNullOrWhiteSpace(proof)) { Status.Text = "Google did not provide an identity token."; return; }
            }
            var response = await NetworkClient.SendAsync("DELETE_ACCOUNT", _token, proof);
            SetStatus(response);
            if (response.Success)
            {
                MessageBox.Show("Your server account has been deleted.", "Account");
                RequiresSignIn = true;
            }
        });
    }
}
