using System.Windows;
using System.Windows.Input;
using PhcKnowledgeScanner.Desktop.Auth;

namespace PhcKnowledgeScanner.Desktop;

public partial class LoginWindow : Window
{
    private readonly SharedLoginAuthenticator _authenticator;
    private bool _passwordVisible;

    public LoginWindow(SharedLoginAuthenticator authenticator)
    {
        _authenticator = authenticator;
        InitializeComponent();
        WindowChromeHelper.ApplyDarkTitleBar(this);
        Loaded += (_, _) => TxtUsername.Focus();
    }

    public bool IsAuthenticated { get; private set; }

    private void BtnEntrar_Click(object sender, RoutedEventArgs e) => TryLogin();

    private void Credential_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            TryLogin();
            e.Handled = true;
        }
    }

    private void TryLogin()
    {
        TxtError.Visibility = Visibility.Collapsed;
        var password = _passwordVisible ? TxtPasswordVisible.Text : PwdPassword.Password;
        if (!_authenticator.TryAuthenticate(TxtUsername.Text, password, out var error))
        {
            TxtError.Text = error ?? "Falha de autenticação.";
            TxtError.Visibility = Visibility.Visible;
            return;
        }

        IsAuthenticated = true;
        DialogResult = true;
        Close();
    }

    private static readonly System.Windows.Media.Geometry EyeOpenGeometry =
        System.Windows.Media.Geometry.Parse(
            "M12,4 C7,4 2.7,7.1 1,12 C2.7,16.9 7,20 12,20 C17,20 21.3,16.9 23,12 C21.3,7.1 17,4 12,4 Z M12,8 A4,4 0 1 1 12,16 A4,4 0 1 1 12,8 Z");

    private static readonly System.Windows.Media.Geometry EyeOffGeometry =
        System.Windows.Media.Geometry.Parse(
            "M3,4 L5,6 C3.4,7.5 2.1,9.5 1,12 C2.7,16.9 7,20 12,20 C14.1,20 16,19.5 17.6,18.6 L20,21 L21.4,19.6 L4.4,2.6 Z M12,8 A4,4 0 0 1 15.7,10.3 L13.9,12.1 A2,2 0 0 0 11.9,10.1 L12,8 Z M12,16 A4,4 0 0 1 8.3,13.7 L10.1,11.9 A2,2 0 0 0 12.1,13.9 L12,16 Z M23,12 C22.2,14.1 20.9,15.9 19.3,17.2 L17.5,15.4 C18.7,14.4 19.7,13.3 20.4,12 C18.7,7.1 14.9,4 12,4 C11.1,4 10.2,4.2 9.3,4.5 L7.4,2.6 C8.8,2.2 10.4,2 12,2 C17,2 21.3,5.1 23,12 Z");

    private void TogglePassword_Click(object sender, RoutedEventArgs e)
    {
        _passwordVisible = !_passwordVisible;
        if (_passwordVisible)
        {
            TxtPasswordVisible.Text = PwdPassword.Password;
            TxtPasswordVisible.Visibility = Visibility.Visible;
            PwdPassword.Visibility = Visibility.Collapsed;
            IconEye.Data = EyeOffGeometry;
            TxtPasswordVisible.Focus();
            TxtPasswordVisible.CaretIndex = TxtPasswordVisible.Text.Length;
        }
        else
        {
            PwdPassword.Password = TxtPasswordVisible.Text;
            PwdPassword.Visibility = Visibility.Visible;
            TxtPasswordVisible.Visibility = Visibility.Collapsed;
            IconEye.Data = EyeOpenGeometry;
            PwdPassword.Focus();
        }

        UpdatePasswordWatermark();
    }

    private void RecoverPassword_Click(object sender, MouseButtonEventArgs e)
    {
        MessageBox.Show(
            this,
            "Este Scanner usa um login partilhado.\nContacte o administrador PHC Knowledge para obter ou repor a palavra-passe.",
            "Recuperar palavra-passe",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void TxtUsername_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        => TxtUserWatermark.Visibility = string.IsNullOrEmpty(TxtUsername.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void PwdPassword_PasswordChanged(object sender, RoutedEventArgs e)
        => UpdatePasswordWatermark();

    private void TxtPasswordVisible_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        => UpdatePasswordWatermark();

    private void UpdatePasswordWatermark()
    {
        var empty = _passwordVisible
            ? string.IsNullOrEmpty(TxtPasswordVisible.Text)
            : string.IsNullOrEmpty(PwdPassword.Password);
        TxtPasswordWatermark.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
    }
}
