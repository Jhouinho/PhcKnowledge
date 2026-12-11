using System.Security.Cryptography;
using System.Text;

namespace PhcKnowledgeScanner.Desktop.Auth;

public sealed class SharedLoginAuthenticator(SharedLoginOptions options)
{
    public bool TryAuthenticate(string? username, string? password, out string? error)
    {
        error = null;
        var expectedUsername = (options.Username ?? string.Empty).Trim();
        var expectedPassword = options.Password ?? string.Empty;

        if (string.IsNullOrWhiteSpace(expectedUsername) || string.IsNullOrEmpty(expectedPassword))
        {
            error = "Credenciais partilhadas não estão configuradas.";
            return false;
        }

        var inputUsername = (username ?? string.Empty).Trim();
        var inputPassword = password ?? string.Empty;

        if (string.IsNullOrWhiteSpace(inputUsername) || string.IsNullOrEmpty(inputPassword))
        {
            error = "Indique o utilizador e a palavra-passe.";
            return false;
        }

        var usernameOk = FixedTimeEqualsUtf8(
            inputUsername.ToLowerInvariant(),
            expectedUsername.ToLowerInvariant());
        var passwordOk = FixedTimeEqualsUtf8(inputPassword, expectedPassword);
        if (usernameOk && passwordOk)
        {
            return true;
        }

        error = "Utilizador ou palavra-passe incorrectos.";
        return false;
    }

    private static bool FixedTimeEqualsUtf8(string left, string right)
    {
        var a = Encoding.UTF8.GetBytes(left);
        var b = Encoding.UTF8.GetBytes(right);
        if (a.Length != b.Length)
        {
            // Still compare to reduce trivial timing leaks on length.
            CryptographicOperations.FixedTimeEquals(a, a);
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(a, b);
    }
}
