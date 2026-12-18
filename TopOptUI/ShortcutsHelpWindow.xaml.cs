using System.Windows;
using TopOptUI.Themes;

namespace TopOptUI;

/// <summary>
///     Diálogo de consulta rápida de atalhos de teclado (F1) e formatos de arquivo aceitos.
/// </summary>
public partial class ShortcutsHelpWindow : Window
{
    public ShortcutsHelpWindow(bool abrirAbaFormatos)
    {
        InitializeComponent();

        ListaAtalhosGlobais.ItemsSource = new ShortcutDocItem[]
        {
            new("Ctrl+1 / Ctrl+2", "Alternar entre Parâmetros de Execução e Envio de Arquivo"),
            new("Ctrl+O", "Selecionar ou substituir arquivo (.msh ou parâmetros)"),
            new("F5 / Enter", "Gerar malha na aba ativa (Enter nos campos de parâmetros)"),
            new("Ctrl+L", "Limpar malha exibida"),
            new("Ctrl+N", "Exibir ou ocultar nós da malha"),
            new("Ctrl+Z", "Desfazer última limpeza ou remoção (fora de edição de texto)"),
            new("Esc", "Desmarcar nó, sair do foco do gráfico, ocultar avisos ou fechar diálogos"),
            new("F1", "Abrir este guia de atalhos")
        };

        ListaAtalhosGrafico.ItemsSource = new ShortcutDocItem[]
        {
            new("Ctrl++ / Ctrl+-", "Aproximar ou afastar zoom"),
            new("Ctrl+0", "Enquadrar malha (resetar zoom e posição)"),
            new("Setas / + / - / 0", "Mover, dar zoom e enquadrar com o gráfico focado"),
            new("Mouse", "Roda: zoom · Botão direito arrastado: mover · Clique esquerdo (com Nós ligado): selecionar nó")
        };

        ListaTeclasAlt.ItemsSource = new ShortcutDocItem[]
        {
            new("Alt+A / M / V / J", "Abrir menus Arquivo, Malha, Visualizar e Ajuda"),
            new("Alt+F4", "Fechar o aplicativo")
        };

        if (abrirAbaFormatos)
            AbasAjuda.SelectedItem = TabFormatos;

        SourceInitialized += (_, _) => WindowTitleBarTheme.Apply(this, ThemeService.IsDarkActive);
        ThemeService.ThemeChanged += OnThemeChanged;
        Closed += (_, _) => ThemeService.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        WindowTitleBarTheme.Apply(this, ThemeService.IsDarkActive);
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        BtnFechar.Focus();
    }

    private void BtnFechar_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private sealed record ShortcutDocItem(string Tecla, string Descricao);
}
