using System.Windows;
using TopOptUI.Themes;

namespace TopOptUI;

/// <summary>
///     Ponto de entrada da aplicação WPF; inicializa o tema salvo antes de criar e exibir a janela principal.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ThemeService.Initialize();

        var janelaPrincipal = new MainWindow();
        MainWindow = janelaPrincipal;
        janelaPrincipal.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ThemeService.Shutdown();
        base.OnExit(e);
    }
}