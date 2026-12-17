using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using OxyPlot;

namespace TopOptUI;

/// <summary>
///     Janela principal da aplicação WPF, responsável por orquestrar de forma independente as abas de
///     geração de malha por parâmetros e por envio de arquivo, atualizando o gráfico compartilhado no OxyPlot.
/// </summary>
public partial class MainWindow : Window
{
    private static readonly Brush VerdePrincipal = CriarBrush("#2F9E41");
    private static readonly Brush VerdeSuave = CriarBrush("#EEF7F0");
    private static readonly Brush VermelhoDestaque = CriarBrush("#E02041");
    private static readonly Brush VermelhoSuave = CriarBrush("#FDECEE");
    private static readonly Brush CinzaBorda = CriarBrush("#CCCCCC");

    private static readonly Brush CinzaFundo = CriarBrush("#F4F6F8");

    // Guarda um temporizador ativo por banner para cancelar o sumiço anterior quando uma nova mensagem aparece.
    private readonly Dictionary<Border, DispatcherTimer> _temporizadoresBanner = new();

    private FileMetadata? _arquivoSelecionado;
    private bool _temMalhaCarregada;

    /// <summary>
    ///     Inicializa os componentes visuais da janela e renderiza a malha inicial padrão sem disparar banners de execução.
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();

        // Assina TextChanged depois de InitializeComponent para ignorar o preenchimento inicial feito pelo XAML.
        TxtNelx.TextChanged += Parametro_TextChanged;
        TxtNely.TextChanged += Parametro_TextChanged;
        TxtLx.TextChanged += Parametro_TextChanged;
        TxtLy.TextChanged += Parametro_TextChanged;

        PlotView.Model = CriarModeloInicial();
    }

    private void Parametro_TextChanged(object sender, TextChangedEventArgs e)
    {
        // Qualquer edição nos campos invalida o aviso anterior da aba de parâmetros.
        AtualizarBannerStatus(BannerStatusParametros, ProgressParametros, TxtStatusParametros, StatusTipo.Oculto, null);
    }

    // Cria uma nova instância do gráfico inicial padrão (a mesma exibida ao abrir o programa).
    // Devolve o PlotModel padrão ou null se os campos de parâmetros estiverem inválidos.
    private PlotModel? CriarModeloInicial()
    {
        var resultado = MeshHelper.ValidarParametros(TxtNelx.Text, TxtNely.Text, TxtLx.Text, TxtLy.Text);
        if (resultado is { Success: true, Value: not null })
            return MeshHelper.CriarModeloMalha(resultado.Value);

        return null;
    }

    private async void BtnGerarMalhaParametros_Click(object sender, RoutedEventArgs e)
    {
        var validacao = MeshHelper.ValidarParametros(TxtNelx.Text, TxtNely.Text, TxtLx.Text, TxtLy.Text);
        if (!validacao.Success || validacao.Value is null)
        {
            AtualizarBannerStatus(BannerStatusParametros, ProgressParametros, TxtStatusParametros, StatusTipo.Erro,
                validacao.Error);
            return;
        }

        BtnGerarMalhaParametros.IsEnabled = false;
        try
        {
            AtualizarBannerStatus(BannerStatusParametros, ProgressParametros, TxtStatusParametros,
                StatusTipo.Carregando, "Gerando malha a partir dos parâmetros...");
            await Task.Yield();

            PlotView.Model = MeshHelper.CriarModeloMalha(validacao.Value);
            _temMalhaCarregada = false;
            BtnLimparMalha.IsEnabled = false;
            AtualizarBannerStatus(BannerStatusParametros, ProgressParametros, TxtStatusParametros, StatusTipo.Sucesso,
                "Malha gerada com sucesso a partir dos parâmetros.");
        }
        finally
        {
            BtnGerarMalhaParametros.IsEnabled = true;
        }
    }

    private void BtnSelecionarArquivo_Click(object sender, RoutedEventArgs e)
    {
        SelecionarArquivoViaDialogo(_arquivoSelecionado is not null);
    }

    private void BtnSubstituirArquivo_Click(object sender, RoutedEventArgs e)
    {
        SelecionarArquivoViaDialogo(true);
    }

    private void BtnRemoverArquivo_Click(object sender, RoutedEventArgs e)
    {
        LimparEstadoArquivo();
    }

    // Restaura o gráfico OxyPlot ao estado inicial, limpa os textos de arquivo/status e desabilita o botão.
    // Não exibe diálogo de confirmação e não falha mesmo se nenhuma malha estiver carregada.
    private void BtnLimparMalha_Click(object sender, RoutedEventArgs e)
    {
        // Substitui por um novo PlotModel inicial para soltar a referência da malha anterior da memória.
        PlotView.Model = CriarModeloInicial();
        _temMalhaCarregada = false;
        BtnLimparMalha.IsEnabled = false;

        // Limpa seleção, metadados e banners de status da aba de arquivo.
        LimparEstadoArquivo();
    }

    // Zera o arquivo selecionado e oculta cartão e banners da aba de arquivo.
    private void LimparEstadoArquivo()
    {
        _arquivoSelecionado = null;
        TxtArquivoNome.Text = string.Empty;
        TxtArquivoNome.ToolTip = null;
        TxtArquivoExtensao.Text = string.Empty;
        TxtArquivoTamanho.Text = string.Empty;
        TxtArquivoStatus.Text = string.Empty;
        CardArquivoSelecionado.Visibility = Visibility.Collapsed;
        TxtNenhumArquivo.Visibility = Visibility.Visible;
        EsconderFeedbackSelecao();
        AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Oculto, null);
    }

    private async void BtnGerarMalhaArquivo_Click(object sender, RoutedEventArgs e)
    {
        // Limpa qualquer feedback de seleção anterior para não misturar erro e sucesso na mesma aba.
        EsconderFeedbackSelecao();

        if (_arquivoSelecionado is null)
        {
            AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Erro,
                "Selecione ou arraste um arquivo antes de gerar a malha.");
            return;
        }

        // Restaura o status do cartão caso o usuário tenha tentado uma nova seleção inválida antes de gerar com o arquivo anterior.
        TxtArquivoStatus.Text = "Pronto para gerar a malha.";

        DefinirControlesArquivoHabilitados(false);
        try
        {
            AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Carregando,
                "Processando arquivo e gerando malha...");

            var caminho = _arquivoSelecionado.FullPath;

            // Arquivos .msh trazem a malha pronta; os demais trazem apenas parâmetros.
            if (caminho.EndsWith(".msh", StringComparison.OrdinalIgnoreCase))
            {
                var leitura = await Task.Run(() => MshParser.Ler(caminho)); // lê sem travar a tela

                if (!leitura.Success || leitura.Value is null)
                {
                    AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Erro,
                        leitura.Error);
                    return;
                }

                PlotView.Model = MshParser.CriarModelo(leitura.Value, _arquivoSelecionado.Name);
                _temMalhaCarregada = true;
                AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Sucesso,
                    $"Malha carregada de \"{_arquivoSelecionado.Name}\".");
                return;
            }

            var resultado = await Task.Run(() => MeshHelper.LerParametrosArquivo(caminho));

            if (!resultado.Success || resultado.Value is null)
            {
                AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Erro,
                    resultado.Error ?? "Não foi possível gerar a malha a partir do arquivo.");
                return;
            }

            PlotView.Model = MeshHelper.CriarModeloMalha(resultado.Value);
            _temMalhaCarregada = true;
            AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Sucesso,
                $"Malha gerada com sucesso a partir de \"{_arquivoSelecionado.Name}\".");
        }
        finally
        {
            DefinirControlesArquivoHabilitados(true);
        }
    }

    private void DropZoneArquivo_DragEnterOrOver(object sender, DragEventArgs e)
    {
        var valido = e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = valido ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        AtualizarDestaqueDropZone(valido);
    }

    private void DropZoneArquivo_DragLeave(object sender, DragEventArgs e)
    {
        AtualizarDestaqueDropZone(false);
    }

    private void DropZoneArquivo_Drop(object sender, DragEventArgs e)
    {
        AtualizarDestaqueDropZone(false);
        e.Handled = true;

        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

        var arquivos = e.Data.GetData(DataFormats.FileDrop) as string[];
        if (arquivos is null || arquivos.Length == 0)
        {
            AplicarResultadoSelecao(Result<FileMetadata>.Fail("Nenhum arquivo válido foi solto na área de importação."),
                _arquivoSelecionado is not null);
            return;
        }

        if (arquivos.Length > 1)
        {
            AplicarResultadoSelecao(Result<FileMetadata>.Fail("Selecione apenas um arquivo por vez."),
                _arquivoSelecionado is not null);
            return;
        }

        AplicarResultadoSelecao(MeshHelper.LerMetadadosArquivo(arquivos[0]), _arquivoSelecionado is not null);
    }

    private void SelecionarArquivoViaDialogo(bool substituindo)
    {
        var dialog = new OpenFileDialog
        {
            Title = substituindo ? "Substituir Arquivo" : "Selecionar Arquivo",
            Filter = "Malha Gmsh (*.msh)|*.msh|Todos os arquivos (*.*)|*.*",
            Multiselect = false,
            CheckFileExists = true,
            CheckPathExists = true
        };

        if (dialog.ShowDialog() != true) return;

        AplicarResultadoSelecao(MeshHelper.LerMetadadosArquivo(dialog.FileName), substituindo);
    }

    private void AplicarResultadoSelecao(Result<FileMetadata> resultado, bool substituindo)
    {
        AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Oculto, null);

        if (!resultado.Success || resultado.Value is null)
        {
            if (_arquivoSelecionado is not null)
                TxtArquivoStatus.Text = "Erro na nova seleção. Arquivo anterior mantido.";

            MostrarFeedbackSelecao(false, resultado.Error ?? "Não foi possível carregar as informações do arquivo.");
            return;
        }

        _arquivoSelecionado = resultado.Value;
        TxtArquivoNome.Text = resultado.Value.Name;
        TxtArquivoNome.ToolTip = resultado.Value.FullPath;
        TxtArquivoExtensao.Text = resultado.Value.Extension;
        TxtArquivoTamanho.Text = resultado.Value.FormattedSize;
        TxtArquivoStatus.Text = "Pronto para gerar a malha.";

        CardArquivoSelecionado.Visibility = Visibility.Visible;
        TxtNenhumArquivo.Visibility = Visibility.Collapsed;

        var msg = substituindo
            ? $"Arquivo substituído com sucesso: {resultado.Value.Name}"
            : $"Arquivo selecionado com sucesso: {resultado.Value.Name}";
        MostrarFeedbackSelecao(true, msg);
    }

    private void MostrarFeedbackSelecao(bool sucesso, string mensagem)
    {
        PararTemporizadorBanner(BannerFeedbackSelecao);

        BannerFeedbackSelecao.Background = sucesso ? VerdeSuave : VermelhoSuave;
        BannerFeedbackSelecao.BorderBrush = sucesso ? VerdePrincipal : VermelhoDestaque;
        TxtFeedbackSelecao.Foreground = sucesso ? VerdePrincipal : VermelhoDestaque;
        TxtFeedbackSelecao.Text = mensagem;
        BannerFeedbackSelecao.Visibility = Visibility.Visible;

        if (sucesso)
            AgendarSumicoBanner(BannerFeedbackSelecao);
    }

    private void EsconderFeedbackSelecao()
    {
        PararTemporizadorBanner(BannerFeedbackSelecao);
        BannerFeedbackSelecao.Visibility = Visibility.Collapsed;
    }

    private void AtualizarBannerStatus(Border banner, ProgressBar progress, TextBlock texto, StatusTipo tipo,
        string? mensagem)
    {
        PararTemporizadorBanner(banner);

        if (tipo == StatusTipo.Oculto || string.IsNullOrWhiteSpace(mensagem))
        {
            banner.Visibility = Visibility.Collapsed;
            progress.Visibility = Visibility.Collapsed;
            return;
        }

        var erro = tipo == StatusTipo.Erro;
        banner.Background = erro ? VermelhoSuave : VerdeSuave;
        banner.BorderBrush = erro ? VermelhoDestaque : VerdePrincipal;
        texto.Foreground = erro ? VermelhoDestaque : VerdePrincipal;
        texto.Text = mensagem;
        progress.Visibility = tipo == StatusTipo.Carregando ? Visibility.Visible : Visibility.Collapsed;
        banner.Visibility = Visibility.Visible;

        if (tipo == StatusTipo.Sucesso)
            AgendarSumicoBanner(banner);
    }

    private void AgendarSumicoBanner(Border banner)
    {
        PararTemporizadorBanner(banner);

        // DispatcherTimer dispara na thread da interface gráfica após 4 segundos para ocultar o aviso de sucesso.
        var temporizador = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(4)
        };
        temporizador.Tick += (_, _) =>
        {
            PararTemporizadorBanner(banner);
            banner.Visibility = Visibility.Collapsed;
        };

        _temporizadoresBanner[banner] = temporizador;
        temporizador.Start();
    }

    private void PararTemporizadorBanner(Border banner)
    {
        if (_temporizadoresBanner.Remove(banner, out var temporizador))
            temporizador.Stop();
    }

    private void DefinirControlesArquivoHabilitados(bool habilitado)
    {
        DropZoneArquivo.AllowDrop = habilitado;
        BtnSelecionarArquivo.IsEnabled = habilitado;
        BtnSubstituirArquivo.IsEnabled = habilitado;
        BtnRemoverArquivo.IsEnabled = habilitado;
        BtnGerarMalhaArquivo.IsEnabled = habilitado;
        BtnLimparMalha.IsEnabled = habilitado && _temMalhaCarregada;
    }

    private void AtualizarDestaqueDropZone(bool ativo)
    {
        DropZoneArquivo.Background = ativo ? VerdeSuave : CinzaFundo;
        DropZoneArquivo.BorderBrush = ativo ? VerdePrincipal : CinzaBorda;
    }

    private static Brush CriarBrush(string hex)
    {
        var brush = (Brush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }

    private enum StatusTipo
    {
        Oculto,
        Carregando,
        Sucesso,
        Erro
    }
}