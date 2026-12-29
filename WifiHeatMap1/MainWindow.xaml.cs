using System;
using System.IO;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Google.Apis.Auth.OAuth2;
using WifiHeatMap.Networking;

namespace WifiHeatMap1
{
    public partial class MainWindow : Window
    {
        private string _currentLang = "EN";

        private const string GoogleClientId = "493364826582-rtolus8ijpt1fv36f36lp7j3qeqe6cna.apps.googleusercontent.com";

        public MainWindow()
        {
            InitializeComponent();
            ApplyLanguage("EN");

            // Check if user is already logged in on this device
            Loaded += async (_, _) => await CheckAutoLoginAsync();
        }

        private async Task CheckAutoLoginAsync()
        {
            string? token = SessionService.GetSavedSession();
            if (token is null) return;

            IsEnabled = false;
            try
            {
                ProtocolResponse response = await NetworkClient.SendAsync("VERIFY_SESSION", token);
                if (response.Code == "ConnectionFailed")
                {
                    // When Visual Studio launches both projects, the server may start slightly later.
                    await Task.Delay(700);
                    response = await NetworkClient.SendAsync("VERIFY_SESSION", token);
                }
                if (response.Success && IsLoaded)
                {
                    SessionService.SaveSession(token);
                    OpenDashboard();
                }
                else if (response.Code == "InvalidSession")
                {
                    SessionService.ClearSession();
                }
            }
            finally { IsEnabled = true; }
        }

        private async void LoginButton_Click(object sender, RoutedEventArgs e)
        {
            LoginErrorText.Text = "";
            string email = LoginEmailTextBox.Text.Trim();
            string password = LoginPasswordBox.Password;

            if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            {
                LoginErrorText.Text = _currentLang == "RU" ? "Заполните все поля" : "Please fill in all fields";
                return;
            }

            ProtocolResponse response = await NetworkClient.SendAsync("LOGIN", email, password);

            if (response.Success && response.Token is not null)
            {
                SessionService.SaveSession(response.Token);
                OpenDashboard();
            }
            else if (response.Code is "TlsSetupRequired" or "TlsAuthenticationFailed")
            {
                LoginErrorText.Text = _currentLang == "RU" ? "Ошибка проверки сертификата TLS" : "Secure connection failed. Check the TLS setup.";
            }
            else if (response.Code is "ConnectionFailed" or "Timeout")
            {
                LoginErrorText.Text = _currentLang == "RU" ? "Сервер недоступен" : "Server unavailable. Please try again.";
            }
            else if (response.Code == "Locked")
            {
                LoginErrorText.Text = _currentLang == "RU" ? "Слишком много попыток. Подождите 5 минут." : "Too many attempts. Wait up to five minutes.";
            }
            else if (response.Code == "UseGoogleAuth")
            {
                LoginErrorText.Text = _currentLang == "RU" ? "Войдите через Google" : "Please log in using Google Auth";
            }
            else
            {
                LoginErrorText.Text = _currentLang == "RU" ? "Неверный логин или пароль" : "Invalid email or password";
            }
        }

        private async void SignUpButton_Click(object sender, RoutedEventArgs e)
        {
            SignUpErrorText.Text = "";
            string name = NameTextBox.Text.Trim();
            string email = SignUpEmailTextBox.Text.Trim();
            string password = SignUpPasswordBox.Password;
            string confirmPassword = ConfirmPasswordBox.Password;

            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Заполните все поля" : "Please fill in all fields";
                return;
            }

            if (password.Length < 8 || Encoding.UTF8.GetByteCount(password) > 72 ||
                !System.Net.Mail.MailAddress.TryCreate(email, out var parsed) || parsed.Address != email || !parsed.Host.Contains('.'))
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Проверьте email и длину пароля (8 символов, до 72 байт)." : "Enter a valid email and a password of at least 8 characters (up to 72 UTF-8 bytes).";
                return;
            }

            if (password != confirmPassword)
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Пароли не совпадают" : "Passwords do not match";
                return;
            }

            ProtocolResponse response = await NetworkClient.SendAsync("SIGNUP", name, email, password);

            if (response.Success)
            {
                string successMsg = _currentLang == "RU" ? "Регистрация успешна! Войдите в аккаунт." : "Registration successful! Please sign in.";
                MessageBox.Show(successMsg, "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                ShowLogin_Click(sender, e);
            }
            else if (response.Code is "TlsSetupRequired" or "TlsAuthenticationFailed")
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Ошибка проверки сертификата TLS" : "Secure connection failed. Check the TLS setup.";
            }
            else if (response.Code is "ConnectionFailed" or "Timeout")
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Сервер недоступен" : "Server unavailable. Please try again.";
            }
            else if (response.Code == "InvalidRegistration")
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Пароль: от 8 символов до 72 байт." : "Enter a valid email, name, and password (8 characters minimum, 72 UTF-8 bytes maximum).";
            }
            else if (response.Code == "EmailAlreadyExists")
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Email уже зарегистрирован" : "Email is already registered";
            }
            else
            {
                SignUpErrorText.Text = _currentLang == "RU" ? "Ошибка регистрации" : "Registration failed";
            }
        }

        private async void GoogleSignIn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                UserCredential credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
                    new ClientSecrets { ClientId = GoogleClientId },
                    new[] { "openid", "email", "profile" },
                    "user",
                    CancellationToken.None
                );

                string idToken = credential.Token.IdToken;

                if (!string.IsNullOrEmpty(idToken))
                {
                    ProtocolResponse response = await NetworkClient.SendAsync("GOOGLE_AUTH", idToken);
                    if (response.Code == "GoogleTokenReused" && await credential.RefreshTokenAsync(CancellationToken.None)
                        && !string.IsNullOrWhiteSpace(credential.Token.IdToken))
                        response = await NetworkClient.SendAsync("GOOGLE_AUTH", credential.Token.IdToken);

                    if (response.Success && response.Token is not null)
                    {
                        SessionService.SaveSession(response.Token);
                        OpenDashboard();
                    }
                    else
                    {
                        string failMsg = _currentLang == "RU" ? "Ошибка авторизации Google на сервере." : "Google Sign-In failed on server.";
                        MessageBox.Show($"{failMsg}\nResponse: {response.Code}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Google Auth Error: {ex.Message}");
            }
        }

        private void OpenDashboard()
        {
            DashboardWindow dashboard = new DashboardWindow();
            dashboard.Show();
            this.Close();
        }

        private void SwitchLang_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string lang)
            {
                _currentLang = lang;
                ApplyLanguage(_currentLang);
            }
        }

        private void ApplyLanguage(string lang)
        {
            if (lang == "RU")
            {
                LoginTitleText.Text = "Вход";
                LoginSubtext.Text = "Войдите в свой аккаунт WiFi Heat Map";
                GoogleLoginText.Text = "Войти через Google";
                LoginOrText.Text = "или";
                LoginEmailLabel.Text = "Электронная почта";
                LoginPasswordLabel.Text = "Пароль";
                LoginBtn.Content = "Продолжить";
                NoAccountText.Text = "Нет аккаунта?";
                ShowSignUpBtn.Content = "Создать аккаунт";

                SignUpTitleText.Text = "Создать аккаунт";
                SignUpSubtext.Text = "Создайте аккаунт WiFi Heat Map";
                GoogleSignUpText.Text = "Зарегистрироваться через Google";
                SignUpOrText.Text = "или";
                NameLabel.Text = "Имя";
                SignUpEmailLabel.Text = "Электронная почта";
                SignUpPasswordLabel.Text = "Пароль";
                ConfirmPasswordLabel.Text = "Подтвердите пароль";
                SignUpBtn.Content = "Создать аккаунт";
                AlreadyAccountText.Text = "Уже есть аккаунт?";
                ShowLoginBtn.Content = "Войти";
            }
            else
            {
                LoginTitleText.Text = "Sign in";
                LoginSubtext.Text = "Log in to your WiFi Heat Map account";
                GoogleLoginText.Text = "Sign in with Google";
                LoginOrText.Text = "or";
                LoginEmailLabel.Text = "Email address";
                LoginPasswordLabel.Text = "Password";
                LoginBtn.Content = "Continue";
                NoAccountText.Text = "Don't have an account?";
                ShowSignUpBtn.Content = "Create account";

                SignUpTitleText.Text = "Create account";
                SignUpSubtext.Text = "Create your WiFi Heat Map account";
                GoogleSignUpText.Text = "Sign up with Google";
                SignUpOrText.Text = "or";
                NameLabel.Text = "Name";
                SignUpEmailLabel.Text = "Email address";
                SignUpPasswordLabel.Text = "Password";
                ConfirmPasswordLabel.Text = "Confirm Password";
                SignUpBtn.Content = "Create account";
                AlreadyAccountText.Text = "Already have an account?";
                ShowLoginBtn.Content = "Sign in";
            }
        }

        private void ShowSignUp_Click(object sender, RoutedEventArgs e)
        {
            LoginPanel.Visibility = Visibility.Collapsed;
            SignUpPanel.Visibility = Visibility.Visible;
            LoginErrorText.Text = "";
        }

        private void ShowLogin_Click(object sender, RoutedEventArgs e)
        {
            SignUpPanel.Visibility = Visibility.Collapsed;
            LoginPanel.Visibility = Visibility.Visible;
            SignUpErrorText.Text = "";
        }
    }
}