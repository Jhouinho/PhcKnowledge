namespace PhcKnowledgeScanner.Desktop.Auth;

/// <summary>Credenciais partilhadas do Scanner (um login para todos os operadores).</summary>
public sealed class SharedLoginOptions
{
    public const string SectionName = "SharedLogin";

    public string Username { get; set; } = "Admin";

    public string Password { get; set; } = "Admin";
}
