using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using OxyPlot;
using TopOptUI.Themes;

namespace TopOptUI;

/// <summary>
///     Janela principal da aplicação WPF, responsável por orquestrar de forma independente as abas de
///     geração de malha por parâmetros e por envio de arquivo, atualizando o gráfico compartilhado no OxyPlot.
/// </summary>
public partial class MainWindow : Window
{
    internal const string FiltroDialogoArquivos =
        "Malhas e parâmetros (*.msh;*.json;*.txt;*.csv)|*.msh;*.json;*.txt;*.csv|" +
        "Malha Gmsh (*.msh)|*.msh|" +
        "Parâmetros (*.json;*.txt;*.csv)|*.json;*.txt;*.csv|" +
        "Todos os arquivos (*.*)|*.*";

    private const string NelxPadrao = "30";
    private const string NelyPadrao = "10";
    private const string LxPadrao = "3,0";
    private const string LyPadrao = "1,0";
    private const double RaioSelecaoNoPx = 10.0;

    // Temporizadores por elemento de aviso e para expiração da barra de status (~4 s -> "Pronto").
    private readonly Dictionary<UIElement, DispatcherTimer> _temporizadoresAviso = new();
    private readonly DispatcherTimer _temporizadorStatusGlobal;

    private FileMetadata? _arquivoSelecionado;
    private OrigemMalha _origemMalha = OrigemMalha.Nenhuma;
    private bool _processandoParametros;
    private bool _processandoArquivo;
    private string _resumoGraficoAtual = string.Empty;
    private MalhaNodeSeries? _serieNosAtual;
    private MeshConfig? _configGradeAtual;
    private NoSelecionado? _noSelecionado;
    private UndoSnapshot? _ultimoUndo;
    private bool _temaEscuroAplicado;

    private bool EstaProcessando => _processandoParametros || _processandoArquivo;

    /// <summary>
    ///     Inicializa os componentes visuais da janela sem renderizar malha inicial no OxyPlot.
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();

        _temporizadorStatusGlobal = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _temporizadorStatusGlobal.Tick += (_, _) =>
        {
            _temporizadorStatusGlobal.Stop();
            if (!_processandoParametros && !_processandoArquivo)
                TxtStatusGlobal.Text = "Pronto";
        };

        // Assina TextChanged depois de InitializeComponent para ignorar o preenchimento inicial feito pelo XAML.
        TxtNelx.TextChanged += Parametro_TextChanged;
        TxtNely.TextChanged += Parametro_TextChanged;
        TxtLx.TextChanged += Parametro_TextChanged;
        TxtLy.TextChanged += Parametro_TextChanged;

        PlotView.Model = null;
        AtualizarVisibilidadeAreaArquivo(false);
        AtualizarEstadoGraficoEMenus();

        _temaEscuroAplicado = ThemeService.IsDarkActive;
        AtualizarMenuTema();
        SourceInitialized += (_, _) => WindowTitleBarTheme.Apply(this, ThemeService.IsDarkActive);
        ThemeService.ThemeChanged += OnThemeChanged;
        Closed += (_, _) => ThemeService.ThemeChanged -= OnThemeChanged;
    }

    // ========================================================================
    //  CICLO DE VIDA E FOCO INTELIGENTE
    // ========================================================================

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            TxtNelx.Focus();
            TxtNelx.SelectAll();
        });
    }

    private void AbasLaterais_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, AbasLaterais) || !IsLoaded)
            return;

        AtualizarEstadoGraficoEMenus();
    }

    private void CampoParametro_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox campo)
            campo.SelectAll();
    }

    private void CampoParametro_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TextBox campo && !campo.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            campo.Focus();
        }
    }

    private void CampoParametro_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && BtnGerarMalhaParametros.IsEnabled)
        {
            e.Handled = true;
            _ = GerarMalhaParametrosAsync();
        }
    }

    private void Parametro_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox campo && Equals(campo.Tag, "Error"))
            campo.Tag = null;

        AtualizarBannerStatus(BannerStatusParametros, ProgressParametros, TxtStatusParametros, StatusTipo.Oculto, null);

        if (_origemMalha == OrigemMalha.Parametros && PlotView.Model is not null)
            AtualizarStatusGlobal("Parâmetros alterados.");
    }

    // ========================================================================
    //  ATALHOS GLOBAIS DE TECLADO (MANTIDOS NOS MENUS E TOOLTIPS)
    // ========================================================================

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;

        if (mods == ModifierKeys.None)
        {
            switch (key)
            {
                case Key.F1:
                    e.Handled = true;
                    AbrirAjuda(abrirAbaFormatos: false);
                    return;

                case Key.F5:
                    e.Handled = true;
                    GerarMalhaAbaAtiva();
                    return;

                case Key.Escape:
                    if (_noSelecionado is not null)
                    {
                        e.Handled = true;
                        DefinirNoSelecionado(null);
                    }
                    else if (PlotView.IsKeyboardFocusWithin)
                    {
                        e.Handled = true;
                        FocarPainelAtivo();
                    }
                    else if (OcultarBannersVisiveis())
                    {
                        e.Handled = true;
                    }

                    return;
            }

            return;
        }

        if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.OemPlus)
        {
            e.Handled = true;
            ZoomGrafico(1.25);
            return;
        }

        if (mods != ModifierKeys.Control)
            return;

        switch (key)
        {
            case Key.D1:
            case Key.NumPad1:
                e.Handled = true;
                IrParaAbaParametros(focarCampo: true);
                break;

            case Key.D2:
            case Key.NumPad2:
                e.Handled = true;
                IrParaAbaArquivo(focarAcaoPrincipal: true);
                break;

            case Key.O:
                e.Handled = true;
                SelecionarOuSubstituirArquivoGlobal();
                break;

            case Key.L:
                if (BtnLimparMalha.IsEnabled || BtnLimparMalhaParametros.IsEnabled)
                {
                    e.Handled = true;
                    ExecutarLimparMalhaAtiva();
                }

                break;

            case Key.N:
                if (BtnExibirNos.IsEnabled)
                {
                    e.Handled = true;
                    DefinirExibicaoNos(BtnExibirNos.IsChecked != true);
                }

                break;

            // Ctrl+Z: desfaz limpeza/remoção quando não há edição pendente no TextBox focado.
            case Key.Z when _ultimoUndo is not null &&
                            !(Keyboard.FocusedElement is TextBox caixaFocada && caixaFocada.CanUndo):
                e.Handled = true;
                DesfazerUltimaLimpeza();
                break;

            case Key.OemPlus:
            case Key.Add:
                e.Handled = true;
                ZoomGrafico(1.25);
                break;

            case Key.OemMinus:
            case Key.Subtract:
                e.Handled = true;
                ZoomGrafico(0.8);
                break;

            case Key.D0:
            case Key.NumPad0:
                e.Handled = true;
                ResetarZoomGrafico();
                break;
        }
    }

    // ========================================================================
    //  GERAÇÃO DE MALHA POR PARÂMETROS (ABA 1)
    // ========================================================================

    private async void BtnGerarMalhaParametros_Click(object sender, RoutedEventArgs e)
    {
        await GerarMalhaParametrosAsync();
    }

    private void BtnLimparMalhaParametros_Click(object sender, RoutedEventArgs e)
    {
        ExecutarLimparMalhaParametros();
    }

    private void ExecutarLimparMalhaParametros()
    {
        if (EstaProcessando ||
            _origemMalha is not (OrigemMalha.Parametros or OrigemMalha.ArquivoParametros) ||
            PlotView.Model is null)
            return;

        RegistrarUndo(CriarSnapshotUndo("Malha removida."));
        DefinirNoSelecionado(null, invalidar: false);

        PlotView.Model = null;
        _origemMalha = OrigemMalha.Nenhuma;
        _resumoGraficoAtual = string.Empty;
        LimparEstadoNos(desligarChave: true);

        AtualizarBannerStatus(BannerStatusParametros, ProgressParametros, TxtStatusParametros, StatusTipo.Oculto, null);
        AtualizarEstadoGraficoEMenus();
        AtualizarStatusGlobal("Malha removida (Ctrl+Z para desfazer).");

        if (AbasLaterais.SelectedItem == TabParametros)
        {
            TxtNelx.Focus();
            TxtNelx.SelectAll();
        }
    }

    private async Task GerarMalhaParametrosAsync()
    {
        if (EstaProcessando || _origemMalha == OrigemMalha.ArquivoMsh)
            return;

        LimparErrosCamposParametros();

        var validacao = MeshHelper.ValidarParametros(TxtNelx.Text, TxtNely.Text, TxtLx.Text, TxtLy.Text);
        if (!validacao.Success || validacao.Value is null)
        {
            AtualizarBannerStatus(BannerStatusParametros, ProgressParametros, TxtStatusParametros, StatusTipo.Erro,
                validacao.Error);
            AtualizarStatusGlobal(validacao.Error ?? "Parâmetros inválidos.");
            DestacarEFocarPrimeiroCampoInvalido();
            return;
        }

        InvalidarUndo();
        _processandoParametros = true;
        AtualizarEstadoGraficoEMenus();
        try
        {
            AtualizarBannerStatus(BannerStatusParametros, ProgressParametros, TxtStatusParametros,
                StatusTipo.Carregando, "Gerando malha...");
            AtualizarStatusGlobal("Gerando malha...", expirar: false);
            await Task.Yield();

            var modelo = MeshHelper.CriarModeloMalha(validacao.Value);
            PrepararNosParaModelo(modelo, serieNos: null, configGrade: validacao.Value);
            ConfigurarApresentacaoModelo(modelo);
            PlotView.Model = modelo;
            _origemMalha = OrigemMalha.Parametros;
            _resumoGraficoAtual =
                $"Malha {validacao.Value.Nelx} × {validacao.Value.Nely} ({validacao.Value.Lx:G4} × {validacao.Value.Ly:G4})";

            AtualizarEstadoGraficoEMenus();

            AtualizarBannerStatus(BannerStatusParametros, ProgressParametros, TxtStatusParametros, StatusTipo.Sucesso,
                "Malha gerada.");
            AtualizarStatusGlobal("Malha gerada.");
        }
        finally
        {
            _processandoParametros = false;
            AtualizarEstadoGraficoEMenus();
        }
    }

    private void LimparErrosCamposParametros()
    {
        TxtNelx.Tag = null;
        TxtNely.Tag = null;
        TxtLx.Tag = null;
        TxtLy.Tag = null;
    }

    private void DestacarEFocarPrimeiroCampoInvalido()
    {
        TextBox? primeiroInvalido = null;

        if (!MeshHelper.TryParseQuantidadeElementos(TxtNelx.Text, out _))
        {
            TxtNelx.Tag = "Error";
            primeiroInvalido ??= TxtNelx;
        }

        if (!MeshHelper.TryParseQuantidadeElementos(TxtNely.Text, out _))
        {
            TxtNely.Tag = "Error";
            primeiroInvalido ??= TxtNely;
        }

        if (!MeshHelper.TryParseDimensao(TxtLx.Text, out _))
        {
            TxtLx.Tag = "Error";
            primeiroInvalido ??= TxtLx;
        }

        if (!MeshHelper.TryParseDimensao(TxtLy.Text, out _))
        {
            TxtLy.Tag = "Error";
            primeiroInvalido ??= TxtLy;
        }

        if (primeiroInvalido is not null)
        {
            primeiroInvalido.Focus();
            primeiroInvalido.SelectAll();
        }
    }

    private void RestaurarParametrosPadrao()
    {
        if (EstaProcessando || _origemMalha == OrigemMalha.ArquivoMsh)
            return;

        IrParaAbaParametros(focarCampo: false);
        LimparErrosCamposParametros();

        TxtNelx.Text = NelxPadrao;
        TxtNely.Text = NelyPadrao;
        TxtLx.Text = LxPadrao;
        TxtLy.Text = LyPadrao;

        TxtNelx.Focus();
        TxtNelx.SelectAll();
        AtualizarStatusGlobal("Parâmetros restaurados.");
    }

    // ========================================================================
    //  IMPORTAÇÃO E GERAÇÃO DE MALHA POR ARQUIVO (ABA 2)
    // ========================================================================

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
        ExecutarRemoverArquivo();
    }

    private void BtnLimparMalha_Click(object sender, RoutedEventArgs e)
    {
        ExecutarLimparMalha();
    }

    private void ExecutarRemoverArquivo()
    {
        if (EstaProcessando || _arquivoSelecionado is null)
            return;

        RegistrarUndo(CriarSnapshotUndo("Arquivo removido."));

        LimparEstadoArquivo();
        AtualizarEstadoGraficoEMenus();
        AtualizarStatusGlobal("Arquivo removido.");

        if (AbasLaterais.SelectedItem == TabArquivo)
            BtnSelecionarArquivo.Focus();
    }

    private void ExecutarLimparMalha()
    {
        if (EstaProcessando)
            return;

        var temMalhaDeArquivo = _origemMalha is OrigemMalha.ArquivoMsh or OrigemMalha.ArquivoParametros;
        if (!temMalhaDeArquivo && _arquivoSelecionado is null)
            return;

        RegistrarUndo(CriarSnapshotUndo("Malha removida."));
        DefinirNoSelecionado(null, invalidar: false);

        PlotView.Model = null;
        _origemMalha = OrigemMalha.Nenhuma;
        _resumoGraficoAtual = string.Empty;
        LimparEstadoNos(desligarChave: true);

        LimparEstadoArquivo();
        AtualizarEstadoGraficoEMenus();
        AtualizarStatusGlobal("Malha removida.");

        if (AbasLaterais.SelectedItem == TabArquivo)
            BtnSelecionarArquivo.Focus();
    }

    private void LimparEstadoArquivo()
    {
        _arquivoSelecionado = null;
        TxtArquivoNome.Text = string.Empty;
        TxtArquivoNome.ToolTip = null;
        TxtArquivoTamanho.Text = string.Empty;
        CardArquivoSelecionado.Visibility = Visibility.Collapsed;
        TxtNenhumArquivo.Visibility = Visibility.Visible;
        AtualizarVisibilidadeAreaArquivo(false);
        EsconderFeedbackSelecao();
        AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Oculto, null);
    }

    private async void BtnGerarMalhaArquivo_Click(object sender, RoutedEventArgs e)
    {
        await GerarMalhaArquivoAsync();
    }

    private async Task GerarMalhaArquivoAsync()
    {
        if (EstaProcessando)
            return;

        EsconderFeedbackSelecao();

        if (_arquivoSelecionado is null)
        {
            const string aviso = "Selecione ou arraste um arquivo.";
            AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Erro, aviso);
            AtualizarStatusGlobal(aviso);
            BtnSelecionarArquivo.Focus();
            return;
        }

        InvalidarUndo();

        _processandoArquivo = true;
        AtualizarEstadoGraficoEMenus();
        try
        {
            AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Carregando,
                "Processando arquivo...");
            AtualizarStatusGlobal("Processando arquivo...", expirar: false);

            var caminho = _arquivoSelecionado.FullPath;
            var nomeArquivo = _arquivoSelecionado.Name;

            if (caminho.EndsWith(".msh", StringComparison.OrdinalIgnoreCase))
            {
                // Leitura, montagem do PlotModel e vetor compacto de nós (OxyPlot puro) rodam fora da thread de UI.
                var (leitura, modeloMsh, serieNosMsh) = await Task.Run(() =>
                {
                    var resultadoLeitura = MshParser.Ler(caminho);
                    if (!resultadoLeitura.Success || resultadoLeitura.Value is null)
                        return (resultadoLeitura, (PlotModel?)null, (MalhaNodeSeries?)null);

                    var modelo = MshParser.CriarModelo(resultadoLeitura.Value, nomeArquivo);
                    var serieNos = MalhaNodeSeries.CriarDeMalhaMsh(resultadoLeitura.Value.Nos);
                    return (resultadoLeitura, modelo, serieNos);
                });

                if (!leitura.Success || leitura.Value is null || modeloMsh is null || serieNosMsh is null)
                {
                    var erroMsh = leitura.Error ?? "Erro ao ler arquivo .msh.";
                    AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Erro,
                        erroMsh);
                    AtualizarStatusGlobal(erroMsh);
                    return;
                }

                PrepararNosParaModelo(modeloMsh, serieNosMsh, configGrade: null);
                ConfigurarApresentacaoModelo(modeloMsh);
                PlotView.Model = modeloMsh;
                _origemMalha = OrigemMalha.ArquivoMsh;
                _resumoGraficoAtual =
                    $"{nomeArquivo} ({leitura.Value.Nos.Count} nós, {leitura.Value.Elementos.Count} elementos)";

                AtualizarEstadoGraficoEMenus();

                AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Sucesso,
                    "Malha carregada.");
                AtualizarStatusGlobal("Malha carregada.");
                return;
            }

            var resultado = await Task.Run(() => MeshHelper.LerParametrosArquivo(caminho));

            if (!resultado.Success || resultado.Value is null)
            {
                var erro = resultado.Error ?? "Não foi possível ler os parâmetros do arquivo.";
                AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Erro, erro);
                AtualizarStatusGlobal(erro);
                return;
            }

            var modeloArq = MeshHelper.CriarModeloMalha(resultado.Value);
            PrepararNosParaModelo(modeloArq, serieNos: null, configGrade: resultado.Value);
            ConfigurarApresentacaoModelo(modeloArq);
            PlotView.Model = modeloArq;
            _origemMalha = OrigemMalha.ArquivoParametros;
            _resumoGraficoAtual =
                $"{nomeArquivo} ({resultado.Value.Nelx} × {resultado.Value.Nely} elementos)";

            AtualizarEstadoGraficoEMenus();

            AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Sucesso,
                "Malha gerada.");
            AtualizarStatusGlobal("Malha gerada.");
        }
        finally
        {
            _processandoArquivo = false;
            AtualizarEstadoGraficoEMenus();
        }
    }

    private void DropZoneArquivo_DragEnterOrOver(object sender, DragEventArgs e)
    {
        var valido = !EstaProcessando && e.Data.GetDataPresent(DataFormats.FileDrop);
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

        if (EstaProcessando || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;

        var arquivos = e.Data.GetData(DataFormats.FileDrop) as string[];
        if (arquivos is null || arquivos.Length == 0)
        {
            AplicarResultadoSelecao(Result.Fail<FileMetadata>("Nenhum arquivo válido."),
                _arquivoSelecionado is not null);
            return;
        }

        if (arquivos.Length > 1)
        {
            AplicarResultadoSelecao(Result.Fail<FileMetadata>("Selecione apenas um arquivo por vez."),
                _arquivoSelecionado is not null);
            return;
        }

        AplicarResultadoSelecao(MeshHelper.LerMetadadosArquivo(arquivos[0]), _arquivoSelecionado is not null);
    }

    private void SelecionarArquivoViaDialogo(bool substituindo)
    {
        if (EstaProcessando)
            return;

        var dialog = new OpenFileDialog
        {
            Title = substituindo ? "Substituir Arquivo" : "Selecionar Arquivo",
            Filter = FiltroDialogoArquivos,
            Multiselect = false,
            CheckFileExists = true,
            CheckPathExists = true
        };

        if (dialog.ShowDialog(this) != true) return;

        AplicarResultadoSelecao(MeshHelper.LerMetadadosArquivo(dialog.FileName), substituindo);
    }

    private void AplicarResultadoSelecao(Result<FileMetadata> resultado, bool substituindo)
    {
        AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Oculto, null);

        if (!resultado.Success || resultado.Value is null)
        {
            var erro = resultado.Error ?? "Não foi possível carregar o arquivo.";
            MostrarFeedbackSelecao(false, erro);
            AtualizarStatusGlobal(erro);
            return;
        }

        InvalidarUndo();
        PreencherCartaoArquivo(resultado.Value);

        var msg = substituindo ? "Arquivo substituído." : "Arquivo selecionado.";
        MostrarFeedbackSelecao(true, msg);
        AtualizarStatusGlobal(msg);
        AtualizarEstadoGraficoEMenus();

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => BtnGerarMalhaArquivo.Focus());
    }

    private void PreencherCartaoArquivo(FileMetadata arquivo)
    {
        _arquivoSelecionado = arquivo;
        TxtArquivoNome.Text = arquivo.Name;
        TxtArquivoNome.ToolTip = arquivo.FullPath;
        TxtArquivoTamanho.Text = arquivo.FormattedSize;

        CardArquivoSelecionado.Visibility = Visibility.Visible;
        TxtNenhumArquivo.Visibility = Visibility.Collapsed;
        AtualizarVisibilidadeAreaArquivo(true);
    }

    private void AtualizarVisibilidadeAreaArquivo(bool temArquivo)
    {
        BtnSelecionarArquivo.Visibility = temArquivo ? Visibility.Collapsed : Visibility.Visible;
        TxtDropZoneTitulo.Text = temArquivo
            ? "Arraste outro arquivo para substituir"
            : "Arraste um arquivo .msh ou de parâmetros";
        DropZoneArquivo.Padding = temArquivo ? new Thickness(10, 8, 10, 8) : new Thickness(12);
        MenuSelecionarArquivo.Header = temArquivo ? "_Substituir arquivo..." : "_Selecionar arquivo...";
    }

    // ========================================================================
    //  DESFAZER NÃO-BLOQUEANTE (CTRL+Z)
    // ========================================================================

    private void RegistrarUndo(UndoSnapshot snapshot)
    {
        _ultimoUndo = snapshot;
        TxtMensagemDesfazer.Text = snapshot.AcaoDescricao;
        BannerDesfazer.Visibility = Visibility.Visible;
        MenuDesfazer.IsEnabled = true;

        PararTemporizadorAviso(BannerDesfazer);
        var temporizador = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        temporizador.Tick += (_, _) =>
        {
            PararTemporizadorAviso(BannerDesfazer);
            BannerDesfazer.Visibility = Visibility.Collapsed;
        };
        _temporizadoresAviso[BannerDesfazer] = temporizador;
        temporizador.Start();
    }

    private void InvalidarUndo()
    {
        _ultimoUndo = null;
        PararTemporizadorAviso(BannerDesfazer);
        BannerDesfazer.Visibility = Visibility.Collapsed;
        MenuDesfazer.IsEnabled = false;
    }

    private void BtnDesfazer_Click(object sender, RoutedEventArgs e)
    {
        DesfazerUltimaLimpeza();
    }

    private void DesfazerUltimaLimpeza()
    {
        if (EstaProcessando || _ultimoUndo is null)
            return;

        var snapshot = _ultimoUndo;
        InvalidarUndo();

        if (snapshot.Arquivo is not null)
            PreencherCartaoArquivo(snapshot.Arquivo);
        else
            LimparEstadoArquivo();

        var modeloJaEstavaNaTela = ReferenceEquals(PlotView.Model, snapshot.ModeloGrafico);
        if (!modeloJaEstavaNaTela)
        {
            _origemMalha = snapshot.Origem;
            _configGradeAtual = snapshot.ConfigGrade;
            _resumoGraficoAtual = snapshot.DescricaoStatusGrafico;

            if (snapshot.ModeloGrafico is not null)
            {
                _serieNosAtual = snapshot.ModeloGrafico.Series.OfType<MalhaNodeSeries>().FirstOrDefault();
                BtnExibirNos.IsChecked = snapshot.ExibirNosAtivo;
                MenuExibirNos.IsChecked = snapshot.ExibirNosAtivo;

                if (_serieNosAtual is null && snapshot.ExibirNosAtivo && _configGradeAtual is not null)
                {
                    _serieNosAtual = MalhaNodeSeries.CriarDeGrade(_configGradeAtual);
                    snapshot.ModeloGrafico.Series.Add(_serieNosAtual);
                }

                if (_serieNosAtual is not null)
                    _serieNosAtual.IsVisible = snapshot.ExibirNosAtivo;

                ThemeService.ApplyToPlotModel(snapshot.ModeloGrafico);
                snapshot.ModeloGrafico.ResetAllAxes();
                PlotView.Model = snapshot.ModeloGrafico;
                DefinirNoSelecionado(snapshot.ExibirNosAtivo ? snapshot.NoSelecionado : null, invalidar: false);
                PlotView.InvalidatePlot(false);
            }
            else
            {
                PlotView.Model = null;
                LimparEstadoNos(desligarChave: true);
            }
        }

        AtualizarEstadoGraficoEMenus();
        AtualizarStatusGlobal("Restaurado.");

        if (AbasLaterais.SelectedItem == TabArquivo)
            BtnGerarMalhaArquivo.Focus();
    }

    // ========================================================================
    //  NAVEGAÇÃO, APRESENTAÇÃO DO GRÁFICO (1:1) E MENUS
    // ========================================================================

    private void IrParaAbaParametros(bool focarCampo)
    {
        AbasLaterais.SelectedItem = TabParametros;
        AtualizarEstadoGraficoEMenus();

        if (focarCampo)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (_origemMalha == OrigemMalha.ArquivoMsh)
                {
                    TabParametros.Focus();
                    return;
                }

                TxtNelx.Focus();
                TxtNelx.SelectAll();
            });
        }
    }

    private void IrParaAbaArquivo(bool focarAcaoPrincipal)
    {
        AbasLaterais.SelectedItem = TabArquivo;
        AtualizarEstadoGraficoEMenus();

        if (focarAcaoPrincipal)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (_arquivoSelecionado is null)
                    BtnSelecionarArquivo.Focus();
                else
                    BtnGerarMalhaArquivo.Focus();
            });
        }
    }

    private void SelecionarOuSubstituirArquivoGlobal()
    {
        if (AbasLaterais.SelectedItem != TabArquivo)
            AbasLaterais.SelectedItem = TabArquivo;

        SelecionarArquivoViaDialogo(_arquivoSelecionado is not null);
    }

    private void GerarMalhaAbaAtiva()
    {
        if (AbasLaterais.SelectedItem == TabParametros)
            _ = GerarMalhaParametrosAsync();
        else
            _ = GerarMalhaArquivoAsync();
    }

    private void AlternarFocoPainelGrafico()
    {
        if (PlotView.IsKeyboardFocusWithin)
        {
            FocarPainelAtivo();
            return;
        }

        if (PlotView.Model is null)
            return;

        PlotView.Focus();
    }

    private void FocarPainelAtivo()
    {
        if (AbasLaterais.SelectedItem == TabParametros)
        {
            if (_origemMalha == OrigemMalha.ArquivoMsh)
            {
                TabParametros.Focus();
                return;
            }

            TxtNelx.Focus();
            TxtNelx.SelectAll();
        }
        else if (_arquivoSelecionado is null)
        {
            BtnSelecionarArquivo.Focus();
        }
        else
        {
            BtnGerarMalhaArquivo.Focus();
        }
    }

    private void PlotView_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        CardGrafico.SetResourceReference(Border.BorderBrushProperty, "FieldFocusBorder");
    }

    private void PlotView_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        CardGrafico.BorderBrush = Brushes.Transparent;
    }

    private void BtnExibirNos_Click(object sender, RoutedEventArgs e)
    {
        DefinirExibicaoNos(BtnExibirNos.IsChecked == true);
    }

    private void MenuExibirNos_Click(object sender, RoutedEventArgs e)
    {
        DefinirExibicaoNos(MenuExibirNos.IsChecked);
    }

    private void DefinirExibicaoNos(bool ativo)
    {
        BtnExibirNos.IsChecked = ativo;
        MenuExibirNos.IsChecked = ativo;
        AplicarExibicaoNos(ativo);
    }

    private void PlotView_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (BtnExibirNos.IsChecked != true || _serieNosAtual is null || PlotView.Model is null ||
            Keyboard.Modifiers != ModifierKeys.None)
            return;

        var pos = e.GetPosition(PlotView);
        if (!PlotView.Model.PlotArea.Contains(pos.X, pos.Y))
            return;

        PlotView.Focus();
        e.Handled = true;

        if (_serieNosAtual.TentarEncontrarNoMaisProximo(new ScreenPoint(pos.X, pos.Y), RaioSelecaoNoPx, out var no))
        {
            if (_noSelecionado is { } atual && atual.Id == no.Id)
                DefinirNoSelecionado(null);
            else
                DefinirNoSelecionado(no);
        }
        else if (_noSelecionado is not null)
        {
            DefinirNoSelecionado(null);
        }
    }

    private void PrepararNosParaModelo(PlotModel modelo, MalhaNodeSeries? serieNos, MeshConfig? configGrade)
    {
        DefinirNoSelecionado(null, invalidar: false);
        _serieNosAtual = serieNos;
        _configGradeAtual = configGrade;

        var exibir = BtnExibirNos.IsChecked == true;
        if (_serieNosAtual is null && exibir && _configGradeAtual is not null)
            _serieNosAtual = MalhaNodeSeries.CriarDeGrade(_configGradeAtual);

        if (_serieNosAtual is not null)
        {
            ThemeService.ApplyToNodeSeries(_serieNosAtual);
            _serieNosAtual.IsVisible = exibir;
            modelo.Series.Add(_serieNosAtual);
        }
    }

    private void AplicarExibicaoNos(bool ativo)
    {
        var modelo = PlotView.Model;
        if (modelo is null)
            return;

        if (ativo)
        {
            // Para malhas paramétricas, constrói os vetores de nós só quando o usuário liga a chave pela primeira vez.
            if (_serieNosAtual is null && _configGradeAtual is not null)
            {
                _serieNosAtual = MalhaNodeSeries.CriarDeGrade(_configGradeAtual);
                modelo.Series.Add(_serieNosAtual);
            }

            if (_serieNosAtual is not null)
            {
                ThemeService.ApplyToNodeSeries(_serieNosAtual);
                _serieNosAtual.IsVisible = true;
            }

            AtualizarStatusGlobal("Exibição de nós ativada. Clique em um nó para selecionar.");
        }
        else
        {
            DefinirNoSelecionado(null, invalidar: false);
            if (_serieNosAtual is not null)
                _serieNosAtual.IsVisible = false;

            AtualizarStatusGlobal("Exibição de nós desativada.");
        }

        PlotView.InvalidatePlot(true);
    }

    private void DefinirNoSelecionado(NoSelecionado? no, bool invalidar = true)
    {
        if (_noSelecionado == no)
            return;

        _noSelecionado = no;
        if (_serieNosAtual is not null)
            _serieNosAtual.IndiceSelecionado = no?.Indice;

        if (no is { } selecionado)
        {
            TxtNoSelecionado.Text = $"Nó #{selecionado.Id} ({selecionado.X:G5}; {selecionado.Y:G5})";
            BadgeNoSelecionado.ToolTip =
                $"Nó {selecionado.Id}\nX = {selecionado.X:G10}\nY = {selecionado.Y:G10}\nClique novamente, fora ou pressione Esc para desmarcar";
            BadgeNoSelecionado.Visibility = Visibility.Visible;
            if (invalidar)
                AtualizarStatusGlobal($"Nó {selecionado.Id} selecionado ({selecionado.X:G5}; {selecionado.Y:G5}).");
        }
        else
        {
            TxtNoSelecionado.Text = string.Empty;
            BadgeNoSelecionado.ToolTip = null;
            BadgeNoSelecionado.Visibility = Visibility.Collapsed;
            if (invalidar)
                AtualizarStatusGlobal("Seleção de nó removida.");
        }

        if (invalidar && PlotView.Model is not null)
            PlotView.InvalidatePlot(false);
    }

    private void LimparEstadoNos(bool desligarChave)
    {
        DefinirNoSelecionado(null, invalidar: false);
        _serieNosAtual = null;
        _configGradeAtual = null;
        if (desligarChave)
        {
            BtnExibirNos.IsChecked = false;
            MenuExibirNos.IsChecked = false;
        }
    }

    private UndoSnapshot CriarSnapshotUndo(string descricao)
    {
        return new UndoSnapshot(
            _arquivoSelecionado,
            _origemMalha,
            PlotView.Model,
            _configGradeAtual,
            BtnExibirNos.IsChecked == true,
            _noSelecionado,
            _resumoGraficoAtual,
            descricao);
    }

    private void ExecutarLimparMalhaAtiva()
    {
        if (AbasLaterais.SelectedItem == TabArquivo && BtnLimparMalha.IsEnabled)
            ExecutarLimparMalha();
        else if (BtnLimparMalhaParametros.IsEnabled)
            ExecutarLimparMalhaParametros();
        else if (BtnLimparMalha.IsEnabled)
            ExecutarLimparMalha();
    }

    private void PlotView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (PlotView.Model is null)
            return;

        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.Shift && e.Key == Key.OemPlus)
        {
            ZoomGrafico(1.25);
            e.Handled = true;
            return;
        }

        if (mods != ModifierKeys.None)
            return;

        switch (e.Key)
        {
            case Key.Left:
                MoverGrafico(-0.12, 0);
                e.Handled = true;
                break;
            case Key.Right:
                MoverGrafico(0.12, 0);
                e.Handled = true;
                break;
            case Key.Up:
                MoverGrafico(0, 0.12);
                e.Handled = true;
                break;
            case Key.Down:
                MoverGrafico(0, -0.12);
                e.Handled = true;
                break;
            case Key.OemPlus:
            case Key.Add:
                ZoomGrafico(1.25);
                e.Handled = true;
                break;
            case Key.OemMinus:
            case Key.Subtract:
                ZoomGrafico(0.8);
                e.Handled = true;
                break;
            case Key.D0:
            case Key.NumPad0:
                ResetarZoomGrafico();
                e.Handled = true;
                break;
        }
    }

    private static void ConfigurarApresentacaoModelo(PlotModel modelo)
    {
        // Remove título interno (nome/estatísticas ficam só no cabeçalho do painel) e impõe razão 1:1.
        ThemeService.ApplyToPlotModel(modelo);
        modelo.Title = null;
        modelo.PlotType = PlotType.Cartesian;
        modelo.Padding = new OxyThickness(8, 12, 16, 12);
        modelo.PlotMargins = new OxyThickness(64, 14, 18, 44);

        var eixoX = modelo.Axes.FirstOrDefault(a => a.IsHorizontal());
        if (eixoX is not null)
        {
            eixoX.Title = "x";
            eixoX.AxisTitleDistance = 10;
            eixoX.ClipTitle = false;
            eixoX.TitleFontSize = 12;
            eixoX.MinimumPadding = 0.05;
            eixoX.MaximumPadding = 0.05;
            eixoX.Minimum = double.NaN;
            eixoX.Maximum = double.NaN;
        }

        var eixoY = modelo.Axes.FirstOrDefault(a => a.IsVertical());
        if (eixoY is not null)
        {
            // Evita rotação -90° e recorte do label "y" no OxyPlot; exibido horizontalmente via TxtLabelEixoY.
            eixoY.Title = null;
            eixoY.AxisTickToLabelDistance = 6;
            eixoY.MinimumPadding = 0.05;
            eixoY.MaximumPadding = 0.05;
            eixoY.Minimum = double.NaN;
            eixoY.Maximum = double.NaN;
        }
    }

    private void ZoomGrafico(double fator)
    {
        if (PlotView.Model is null)
            return;

        foreach (var eixo in PlotView.Model.Axes)
            eixo.ZoomAtCenter(fator);

        PlotView.InvalidatePlot(false);
        AtualizarStatusGlobal(fator > 1 ? "Zoom aproximado." : "Zoom afastado.");
    }

    private void MoverGrafico(double fracaoX, double fracaoY)
    {
        if (PlotView.Model is null)
            return;

        var eixoX = PlotView.Model.DefaultXAxis ?? PlotView.Model.Axes.FirstOrDefault(a => a.IsHorizontal());
        if (fracaoX != 0 && eixoX is not null)
        {
            var passoX = (eixoX.ActualMaximum - eixoX.ActualMinimum) * fracaoX;
            eixoX.Zoom(eixoX.ActualMinimum + passoX, eixoX.ActualMaximum + passoX);
        }

        var eixoY = PlotView.Model.DefaultYAxis ?? PlotView.Model.Axes.FirstOrDefault(a => a.IsVertical());
        if (fracaoY != 0 && eixoY is not null)
        {
            var passoY = (eixoY.ActualMaximum - eixoY.ActualMinimum) * fracaoY;
            eixoY.Zoom(eixoY.ActualMinimum + passoY, eixoY.ActualMaximum + passoY);
        }

        PlotView.InvalidatePlot(false);
    }

    private void ResetarZoomGrafico()
    {
        if (PlotView.Model is null)
            return;

        // ResetAllAxes já atualiza os eixos e agenda um único redesenho sem reprocessar os dados.
        PlotView.ResetAllAxes();
        AtualizarStatusGlobal("Enquadrado.");
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        AtualizarMenuTema();
        if (_temaEscuroAplicado == ThemeService.IsDarkActive)
            return;

        _temaEscuroAplicado = ThemeService.IsDarkActive;
        WindowTitleBarTheme.Apply(this, ThemeService.IsDarkActive);
        if (PlotView.Model is not null)
        {
            ThemeService.ApplyToPlotModel(PlotView.Model);
            PlotView.InvalidatePlot(false);
        }
    }

    private void MenuTemaSistema_Click(object sender, RoutedEventArgs e) => SelecionarTema(AppTheme.System);
    private void MenuTemaClaro_Click(object sender, RoutedEventArgs e) => SelecionarTema(AppTheme.Light);
    private void MenuTemaEscuro_Click(object sender, RoutedEventArgs e) => SelecionarTema(AppTheme.Dark);

    private void SelecionarTema(AppTheme tema)
    {
        ThemeService.Apply(tema);
        AtualizarMenuTema();
    }

    private void AtualizarMenuTema()
    {
        MenuTemaSistema.IsChecked = ThemeService.CurrentTheme == AppTheme.System;
        MenuTemaClaro.IsChecked = ThemeService.CurrentTheme == AppTheme.Light;
        MenuTemaEscuro.IsChecked = ThemeService.CurrentTheme == AppTheme.Dark;
    }

    private void MenuSelecionarArquivo_Click(object sender, RoutedEventArgs e) => SelecionarOuSubstituirArquivoGlobal();
    private void MenuRemoverArquivo_Click(object sender, RoutedEventArgs e) => ExecutarRemoverArquivo();
    private void MenuDesfazer_Click(object sender, RoutedEventArgs e) => DesfazerUltimaLimpeza();
    private void MenuFechar_Click(object sender, RoutedEventArgs e) => Close();
    private void MenuGerarMalha_Click(object sender, RoutedEventArgs e) => GerarMalhaAbaAtiva();
    private void MenuLimparMalha_Click(object sender, RoutedEventArgs e) => ExecutarLimparMalhaAtiva();
    private void MenuIrParametros_Click(object sender, RoutedEventArgs e) => IrParaAbaParametros(focarCampo: true);
    private void MenuIrArquivo_Click(object sender, RoutedEventArgs e) => IrParaAbaArquivo(focarAcaoPrincipal: true);
    private void MenuRestaurarPadrao_Click(object sender, RoutedEventArgs e) => RestaurarParametrosPadrao();
    private void MenuZoomIn_Click(object sender, RoutedEventArgs e) => ZoomGrafico(1.25);
    private void MenuZoomOut_Click(object sender, RoutedEventArgs e) => ZoomGrafico(0.8);
    private void MenuResetarZoom_Click(object sender, RoutedEventArgs e) => ResetarZoomGrafico();
    private void MenuAlternarFoco_Click(object sender, RoutedEventArgs e) => AlternarFocoPainelGrafico();
    private void MenuAtalhos_Click(object sender, RoutedEventArgs e) => AbrirAjuda(abrirAbaFormatos: false);
    private void MenuFormatosAceitos_Click(object sender, RoutedEventArgs e) => AbrirAjuda(abrirAbaFormatos: true);

    private void AbrirAjuda(bool abrirAbaFormatos)
    {
        var focoAnterior = Keyboard.FocusedElement as UIElement;
        var ajuda = new ShortcutsHelpWindow(abrirAbaFormatos) { Owner = this };
        ajuda.ShowDialog();
        focoAnterior?.Focus();
    }

    // ========================================================================
    //  BANNERS, STATUS BAR COM EXPIRAÇÃO (4s) E SINCRONIZAÇÃO DE ESTADO
    // ========================================================================

    private void AtualizarEstadoGraficoEMenus()
    {
        var temGrafico = PlotView.Model is not null && _origemMalha != OrigemMalha.Nenhuma;
        var mshAtivo = _origemMalha == OrigemMalha.ArquivoMsh;
        var processando = EstaProcessando;

        PlotView.Visibility = temGrafico ? Visibility.Visible : Visibility.Collapsed;
        TxtLabelEixoY.Visibility = temGrafico ? Visibility.Visible : Visibility.Collapsed;
        OverlayGraficoVazio.Visibility = temGrafico ? Visibility.Collapsed : Visibility.Visible;
        TxtTituloGrafico.Text = temGrafico ? _resumoGraficoAtual : string.Empty;

        var parametrosHabilitados = !mshAtivo && !processando;
        TxtNelx.IsEnabled = parametrosHabilitados;
        TxtNely.IsEnabled = parametrosHabilitados;
        TxtLx.IsEnabled = parametrosHabilitados;
        TxtLy.IsEnabled = parametrosHabilitados;
        BtnGerarMalhaParametros.IsEnabled = parametrosHabilitados;
        BtnLimparMalhaParametros.IsEnabled =
            !processando && temGrafico && _origemMalha is OrigemMalha.Parametros or OrigemMalha.ArquivoParametros;
        TxtAvisoMalhaImportada.Visibility = mshAtivo ? Visibility.Visible : Visibility.Collapsed;

        var arquivoHabilitado = !processando;
        DropZoneArquivo.AllowDrop = arquivoHabilitado;
        BtnSelecionarArquivo.IsEnabled = arquivoHabilitado;
        BtnSubstituirArquivo.IsEnabled = arquivoHabilitado;
        BtnRemoverArquivo.IsEnabled = arquivoHabilitado && _arquivoSelecionado is not null;
        BtnGerarMalhaArquivo.IsEnabled = arquivoHabilitado;
        BtnLimparMalha.IsEnabled =
            !processando && temGrafico && _origemMalha is OrigemMalha.ArquivoMsh or OrigemMalha.ArquivoParametros;

        var exibirNosHabilitado = temGrafico && !processando;
        BtnExibirNos.IsEnabled = exibirNosHabilitado;
        MenuExibirNos.IsEnabled = exibirNosHabilitado;

        BtnZoomIn.IsEnabled = temGrafico;
        BtnZoomOut.IsEnabled = temGrafico;
        BtnResetarZoom.IsEnabled = temGrafico;
        MenuZoomIn.IsEnabled = temGrafico;
        MenuZoomOut.IsEnabled = temGrafico;
        MenuResetarZoom.IsEnabled = temGrafico;

        MenuSelecionarArquivo.IsEnabled = arquivoHabilitado;
        MenuLimparMalha.IsEnabled = BtnLimparMalha.IsEnabled || BtnLimparMalhaParametros.IsEnabled;
        MenuRemoverArquivo.IsEnabled = BtnRemoverArquivo.IsEnabled;
        MenuDesfazer.IsEnabled = !processando && _ultimoUndo is not null;
        MenuGerarMalha.IsEnabled = AbasLaterais.SelectedItem == TabParametros
            ? BtnGerarMalhaParametros.IsEnabled
            : BtnGerarMalhaArquivo.IsEnabled;
        MenuRestaurarPadrao.IsEnabled = parametrosHabilitados;
    }

    private void AtualizarStatusGlobal(string mensagem, bool expirar = true)
    {
        _temporizadorStatusGlobal.Stop();
        TxtStatusGlobal.Text = mensagem;

        if (expirar && !string.Equals(mensagem, "Pronto", StringComparison.Ordinal))
            _temporizadorStatusGlobal.Start();
    }

    private bool OcultarBannersVisiveis()
    {
        var ocultouAlgum = false;

        if (BannerStatusParametros.Visibility == Visibility.Visible && ProgressParametros.Visibility != Visibility.Visible)
        {
            AtualizarBannerStatus(BannerStatusParametros, ProgressParametros, TxtStatusParametros, StatusTipo.Oculto, null);
            ocultouAlgum = true;
        }

        if (BannerFeedbackSelecao.Visibility == Visibility.Visible)
        {
            EsconderFeedbackSelecao();
            ocultouAlgum = true;
        }

        if (BannerStatusArquivo.Visibility == Visibility.Visible && ProgressArquivo.Visibility != Visibility.Visible)
        {
            AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Oculto, null);
            ocultouAlgum = true;
        }

        if (BannerDesfazer.Visibility == Visibility.Visible)
        {
            PararTemporizadorAviso(BannerDesfazer);
            BannerDesfazer.Visibility = Visibility.Collapsed;
            ocultouAlgum = true;
        }

        return ocultouAlgum;
    }

    private void MostrarFeedbackSelecao(bool sucesso, string mensagem)
    {
        PararTemporizadorAviso(BannerFeedbackSelecao);

        AplicarTemaBanner(BannerFeedbackSelecao, TxtFeedbackSelecao, erro: !sucesso);
        TxtFeedbackSelecao.Text = mensagem;
        BannerFeedbackSelecao.Visibility = Visibility.Visible;

        if (sucesso)
            AgendarSumicoAviso(BannerFeedbackSelecao);
    }

    private void EsconderFeedbackSelecao()
    {
        PararTemporizadorAviso(BannerFeedbackSelecao);
        BannerFeedbackSelecao.Visibility = Visibility.Collapsed;
    }

    private void AtualizarBannerStatus(Border banner, ProgressBar progress, TextBlock texto, StatusTipo tipo,
        string? mensagem)
    {
        PararTemporizadorAviso(banner);

        if (tipo == StatusTipo.Oculto || string.IsNullOrWhiteSpace(mensagem))
        {
            banner.Visibility = Visibility.Collapsed;
            progress.Visibility = Visibility.Collapsed;
            return;
        }

        AplicarTemaBanner(banner, texto, erro: tipo == StatusTipo.Erro);
        texto.Text = mensagem;
        progress.Visibility = tipo == StatusTipo.Carregando ? Visibility.Visible : Visibility.Collapsed;
        banner.Visibility = Visibility.Visible;

        if (tipo == StatusTipo.Sucesso)
            AgendarSumicoAviso(banner);
    }

    private void AgendarSumicoAviso(UIElement elemento)
    {
        PararTemporizadorAviso(elemento);

        var temporizador = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        temporizador.Tick += (_, _) =>
        {
            PararTemporizadorAviso(elemento);
            elemento.Visibility = Visibility.Collapsed;
        };

        _temporizadoresAviso[elemento] = temporizador;
        temporizador.Start();
    }

    private void PararTemporizadorAviso(UIElement elemento)
    {
        if (_temporizadoresAviso.Remove(elemento, out var temporizador))
            temporizador.Stop();
    }

    private void AtualizarDestaqueDropZone(bool ativo)
    {
        DropZoneArquivo.SetResourceReference(Border.BackgroundProperty, ativo ? "SuccessBackground" : "SurfaceSubtle");
        DropZoneArquivo.SetResourceReference(Border.BorderBrushProperty, ativo ? "FieldFocusBorder" : "Border");
    }

    private static void AplicarTemaBanner(Border banner, TextBlock texto, bool erro)
    {
        banner.SetResourceReference(Border.BackgroundProperty, erro ? "DangerBackground" : "SuccessBackground");
        banner.SetResourceReference(Border.BorderBrushProperty, erro ? "DangerBorder" : "SuccessBorder");
        texto.SetResourceReference(TextBlock.ForegroundProperty, erro ? "Danger" : "Success");
    }

    private sealed record UndoSnapshot(
        FileMetadata? Arquivo,
        OrigemMalha Origem,
        PlotModel? ModeloGrafico,
        MeshConfig? ConfigGrade,
        bool ExibirNosAtivo,
        NoSelecionado? NoSelecionado,
        string DescricaoStatusGrafico,
        string AcaoDescricao);

    internal enum OrigemMalha
    {
        Nenhuma,
        Parametros,
        ArquivoParametros,
        ArquivoMsh
    }

    private enum StatusTipo
    {
        Oculto,
        Carregando,
        Sucesso,
        Erro
    }
}
