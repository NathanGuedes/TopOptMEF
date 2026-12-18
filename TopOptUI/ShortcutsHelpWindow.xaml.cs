using System.Windows;

namespace TopOptUI;

/// <summary>
///     Diálogo de consulta rápida de atalhos de teclado (F1) e formatos de arquivo aceitos (Shift+F1).
/// </summary>
public partial class ShortcutsHelpWindow : Window
{
    public ShortcutsHelpWindow(bool abrirAbaFormatos)
    {
        InitializeComponent();

        ListaAtalhosGlobais.ItemsSource = new ShortcutDocItem[]
        {
            new("F2 / Ctrl+1", "Ir para aba Parâmetros de Execução e focar nelx"),
            new("F3 / Ctrl+2", "Ir para aba Envio de Arquivo"),
            new("F4 / Ctrl+O", "Selecionar ou substituir arquivo (.msh ou parâmetros)"),
            new("F5 / Ctrl+Enter", "Gerar malha na aba ativa (Enter nos campos da Aba 1 também gera)"),
            new("F6", "Alternar foco entre o painel lateral e o gráfico"),
            new("F8", "Limpar malha carregada via arquivo (quando habilitado)"),
            new("Ctrl+Shift+Del", "Remover arquivo selecionado"),
            new("Ctrl+Z", "Desfazer última limpeza/remoção de arquivo ou malha (fora de campos de texto)"),
            new("Ctrl+Shift+R", "Restaurar parâmetros padrão (30 × 10, 3,0 × 1,0)"),
            new("Esc", "Sair do gráfico para o painel, ocultar avisos ou fechar diálogos"),
            new("F1 / Shift+F1", "Abrir este guia de atalhos / formatos de arquivo aceitos")
        };

        ListaAtalhosGrafico.ItemsSource = new ShortcutDocItem[]
        {
            new("Ctrl++ / Ctrl+-", "Aproximar ou afastar zoom do gráfico (de qualquer lugar)"),
            new("Ctrl+0", "Enquadrar malha (resetar zoom e posição)"),
            new("Setas (↑ ↓ ← →)", "Mover (pan) o gráfico quando o gráfico estiver focado (F6)"),
            new("+ / - / 0 ou Home", "Zoom e enquadramento direto quando o gráfico estiver focado"),
            new("Mouse", "Roda do mouse: zoom · Botão direito arrastado: mover · Botão Enquadrar: reset")
        };

        ListaTeclasAlt.ItemsSource = new ShortcutDocItem[]
        {
            new("Alt+A / M / V / J", "Abrir menus Arquivo, Malha, Visualizar e Ajuda (navegue pelas letras)"),
            new("Alt+P / Alt+E", "Alternar entre Parâmetros de Execução e Envio de Arquivo"),
            new("Alt+X / Y / C / L", "Focar diretamente os campos nelx, nely, Lx e Ly na aba Parâmetros"),
            new("Alt+G / Alt+L", "Acionar Gerar Malha (ambas abas) ou Limpar (aba Arquivo)"),
            new("Alt+S / Alt+R / Alt+D", "Selecionar/Substituir arquivo, Remover arquivo ou Desfazer")
        };

        if (abrirAbaFormatos)
            AbasAjuda.SelectedItem = TabFormatos;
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
