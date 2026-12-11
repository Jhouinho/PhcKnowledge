using System.IO;
using System.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PhcKnowledgeScanner.Application;
using PhcKnowledgeScanner.Desktop.Auth;

namespace PhcKnowledgeScanner.Desktop;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _services;

    private void Application_Startup(object sender, StartupEventArgs e)
    {
        // Evita Shutdown quando o diálogo de login fecha (antes da MainWindow existir).
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var configuration = BuildConfiguration();
        var loginOptions = new SharedLoginOptions();
        configuration.GetSection(SharedLoginOptions.SectionName).Bind(loginOptions);

        var services = new ServiceCollection();
        services.AddLogging(b =>
        {
            b.SetMinimumLevel(LogLevel.Information);
            b.AddDebug();
        });
        services.AddSingleton(loginOptions);
        services.AddSingleton<SharedLoginAuthenticator>();
        services.AddPhcKnowledgeScanner();
        services.AddTransient<LoginWindow>();
        services.AddSingleton<MainWindow>();
        _services = services.BuildServiceProvider();

        var login = _services.GetRequiredService<LoginWindow>();
        var ok = login.ShowDialog() == true && login.IsAuthenticated;
        if (!ok)
        {
            Shutdown();
            return;
        }

        var window = _services.GetRequiredService<MainWindow>();
        MainWindow = window;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }

    private static IConfiguration BuildConfiguration()
    {
        var basePath = AppContext.BaseDirectory;
        var builder = new ConfigurationBuilder()
            .SetBasePath(basePath)
            .AddJsonFile("appsettings.Desktop.json", optional: true, reloadOnChange: false)
            .AddJsonFile("appsettings.Desktop.Local.json", optional: true, reloadOnChange: false)
            .AddEnvironmentVariables(prefix: "PHC_SCANNER_");

        return builder.Build();
    }
}
