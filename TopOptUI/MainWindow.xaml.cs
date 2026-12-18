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
///     Janela principal da aplicação WPF, responsável pelos eventos visuais, foco, menus e temporizadores de banners,
///     delegando o estado da malha, histórico de Desfazer e câmera do OxyPlot para <see cref="MeshSession" />.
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

    private readonly MeshSession _sessao = new();
    private readonly Dictionary<UIElement, DispatcherTimer> _temporizadoresAviso = new();
    private readonly DispatcherTimer _temporizadorStatusGlobal;
    private bool _temaEscuroAplicado;

    public MainWindow()
    {
        InitializeComponent();

        _temporizadorStatusGlobal = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _temporizadorStatusGlobal.Tick += (_, _) =>
        {
            _temporizadorStatusGlobal.Stop();
            if (!_sessao.EstaProcessando)
                TxtStatusGlobal.Text = "Pronto";
        };

        // Assina TextChanged depois de InitializeComponent para ignorar o preenchimento inicial feito pelo XAML.
        TxtNelx.TextChanged += Parametro_TextChanged;
        TxtNely.TextChanged += Parametro_TextChanged;
        TxtLx.TextChanged += Parametro_TextChanged;
        TxtLy.TextChanged += Parametro_TextChanged;

        PlotView.Model = null;
        SincronizarCartaoArquivo();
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

        if (_sessao.Origem == OrigemMalha.Parametros && _sessao.TemGrafico)
            AtualizarStatusGlobal("Parâmetros alterados.");
    }

    // ========================================================================
    //  ATALHOS GLOBAIS DE TECLADO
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
                    if (_sessao.NoSelecionado is not null)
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
                    DefinirExibicaoNos(!_sessao.ExibirNosAtivo);
                }

                break;

            // Ctrl+Z: desfaz limpeza/remoção quando não há edição pendente no TextBox focado.
            case Key.Z when _sessao.PodeDesfazer &&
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
        if (!_sessao.TentarLimparMalhaParametros())
            return;

        PlotView.Model = null;
        SincronizarEstadoNosVisual();
        ExibirBannerUndo();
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
        if (!_sessao.ParametrosHabilitados)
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

        OcultarEInvalidarUndo();
        _sessao.ProcessandoParametros = true;
        AtualizarEstadoGraficoEMenus();
        try
        {
            AtualizarBannerStatus(BannerStatusParametros, ProgressParametros, TxtStatusParametros,
                StatusTipo.Carregando, "Gerando malha...");
            AtualizarStatusGlobal("Gerando malha...", expirar: false);
            await Task.Yield();

            var modelo = MeshHelper.CriarModeloMalha(validacao.Value);
            _sessao.AplicarMalhaParametrica(validacao.Value, modelo);
            PlotView.Model = modelo;
            SincronizarEstadoNosVisual();
            AtualizarEstadoGraficoEMenus();

            AtualizarBannerStatus(BannerStatusParametros, ProgressParametros, TxtStatusParametros, StatusTipo.Sucesso,
                "Malha gerada.");
            AtualizarStatusGlobal("Malha gerada.");
        }
        finally
        {
            _sessao.ProcessandoParametros = false;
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
        if (!_sessao.ParametrosHabilitados)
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
        SelecionarArquivoViaDialogo(_sessao.ArquivoSelecionado is not null);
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
        if (!_sessao.TentarRemoverArquivo())
            return;

        SincronizarCartaoArquivo();
        ExibirBannerUndo();
        AtualizarEstadoGraficoEMenus();
        AtualizarStatusGlobal("Arquivo removido.");

        if (AbasLaterais.SelectedItem == TabArquivo)
            BtnSelecionarArquivo.Focus();
    }

    private void ExecutarLimparMalha()
    {
        if (!_sessao.TentarLimparMalhaArquivo())
            return;

        PlotView.Model = null;
        SincronizarEstadoNosVisual();
        SincronizarCartaoArquivo();
        ExibirBannerUndo();
        AtualizarEstadoGraficoEMenus();
        AtualizarStatusGlobal("Malha removida.");

        if (AbasLaterais.SelectedItem == TabArquivo)
            BtnSelecionarArquivo.Focus();
    }

    private async void BtnGerarMalhaArquivo_Click(object sender, RoutedEventArgs e)
    {
        await GerarMalhaArquivoAsync();
    }

    private async Task GerarMalhaArquivoAsync()
    {
        if (_sessao.EstaProcessando)
            return;

        EsconderFeedbackSelecao();

        if (_sessao.ArquivoSelecionado is not { } arquivo)
        {
            const string aviso = "Selecione ou arraste um arquivo.";
            AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Erro, aviso);
            AtualizarStatusGlobal(aviso);
            BtnSelecionarArquivo.Focus();
            return;
        }

        OcultarEInvalidarUndo();

        _sessao.ProcessandoArquivo = true;
        AtualizarEstadoGraficoEMenus();
        try
        {
            AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Carregando,
                "Processando arquivo...");
            AtualizarStatusGlobal("Processando arquivo...", expirar: false);

            var caminho = arquivo.FullPath;
            var nomeArquivo = arquivo.Name;

            if (caminho.EndsWith(".msh", StringComparison.OrdinalIgnoreCase))
            {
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

                _sessao.AplicarMalhaMsh(nomeArquivo, leitura.Value.Nos.Count, leitura.Value.Elementos.Count, modeloMsh,
                    serieNosMsh);
                PlotView.Model = modeloMsh;
                SincronizarEstadoNosVisual();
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
            _sessao.AplicarMalhaArquivoParametros(nomeArquivo, resultado.Value, modeloArq);
            PlotView.Model = modeloArq;
            SincronizarEstadoNosVisual();
            AtualizarEstadoGraficoEMenus();

            AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Sucesso,
                "Malha gerada.");
            AtualizarStatusGlobal("Malha gerada.");
        }
        finally
        {
            _sessao.ProcessandoArquivo = false;
            AtualizarEstadoGraficoEMenus();
        }
    }

    private void DropZoneArquivo_DragEnterOrOver(object sender, DragEventArgs e)
    {
        var valido = !_sessao.EstaProcessando && e.Data.GetDataPresent(DataFormats.FileDrop);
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

        if (_sessao.EstaProcessando || !e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        var substituindo = _sessao.ArquivoSelecionado is not null;
        var arquivos = e.Data.GetData(DataFormats.FileDrop) as string[];
        if (arquivos is null || arquivos.Length == 0)
        {
            AplicarResultadoSelecao(Result.Fail<FileMetadata>("Nenhum arquivo válido."), substituindo);
            return;
        }

        if (arquivos.Length > 1)
        {
            AplicarResultadoSelecao(Result.Fail<FileMetadata>("Selecione apenas um arquivo por vez."), substituindo);
            return;
        }

        AplicarResultadoSelecao(MeshHelper.LerMetadadosArquivo(arquivos[0]), substituindo);
    }

    private void SelecionarArquivoViaDialogo(bool substituindo)
    {
        if (_sessao.EstaProcessando)
            return;

        var dialog = new OpenFileDialog
        {
            Title = substituindo ? "Substituir Arquivo" : "Selecionar Arquivo",
            Filter = FiltroDialogoArquivos,
            Multiselect = false,
            CheckFileExists = true,
            CheckPathExists = true
        };

        if (dialog.ShowDialog(this) != true)
            return;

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

        OcultarEInvalidarUndo();
        _sessao.SelecionarArquivo(resultado.Value);
        SincronizarCartaoArquivo();

        var msg = substituindo ? "Arquivo substituído." : "Arquivo selecionado.";
        MostrarFeedbackSelecao(true, msg);
        AtualizarStatusGlobal(msg);
        AtualizarEstadoGraficoEMenus();

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => BtnGerarMalhaArquivo.Focus());
    }

    private void SincronizarCartaoArquivo()
    {
        if (_sessao.ArquivoSelecionado is { } arquivo)
        {
            TxtArquivoNome.Text = arquivo.Name;
            TxtArquivoNome.ToolTip = arquivo.FullPath;
            TxtArquivoTamanho.Text = arquivo.FormattedSize;
            CardArquivoSelecionado.Visibility = Visibility.Visible;
            TxtNenhumArquivo.Visibility = Visibility.Collapsed;
            BtnSelecionarArquivo.Visibility = Visibility.Collapsed;
            TxtDropZoneTitulo.Text = "Arraste outro arquivo para substituir";
            DropZoneArquivo.Padding = new Thickness(10, 8, 10, 8);
            MenuSelecionarArquivo.Header = "_Substituir arquivo...";
            return;
        }

        TxtArquivoNome.Text = string.Empty;
        TxtArquivoNome.ToolTip = null;
        TxtArquivoTamanho.Text = string.Empty;
        CardArquivoSelecionado.Visibility = Visibility.Collapsed;
        TxtNenhumArquivo.Visibility = Visibility.Visible;
        BtnSelecionarArquivo.Visibility = Visibility.Visible;
        TxtDropZoneTitulo.Text = "Arraste um arquivo .msh ou de parâmetros";
        DropZoneArquivo.Padding = new Thickness(12);
        MenuSelecionarArquivo.Header = "_Selecionar arquivo...";
        EsconderFeedbackSelecao();
        AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Oculto, null);
    }

    // ========================================================================
    //  DESFAZER NÃO-BLOQUEANTE (CTRL+Z)
    // ========================================================================

    private void ExibirBannerUndo()
    {
        if (_sessao.DescricaoUndo is not { } descricao)
            return;

        TxtMensagemDesfazer.Text = descricao;
        BannerDesfazer.Visibility = Visibility.Visible;
        MenuDesfazer.IsEnabled = _sessao.PodeDesfazer;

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

    private void OcultarEInvalidarUndo()
    {
        _sessao.InvalidarUndo();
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
        if (!_sessao.TentarDesfazer(out var modeloSubstituido))
            return;

        PararTemporizadorAviso(BannerDesfazer);
        BannerDesfazer.Visibility = Visibility.Collapsed;

        SincronizarCartaoArquivo();
        if (modeloSubstituido)
        {
            PlotView.Model = _sessao.ModeloAtual;
            SincronizarEstadoNosVisual();
            PlotView.InvalidatePlot(false);
        }

        AtualizarEstadoGraficoEMenus();
        AtualizarStatusGlobal("Restaurado.");

        if (AbasLaterais.SelectedItem == TabArquivo)
            BtnGerarMalhaArquivo.Focus();
    }

    // ========================================================================
    //  NAVEGAÇÃO, SELEÇÃO DE NÓS, CÂMERA DO GRÁFICO E MENUS
    // ========================================================================

    private void IrParaAbaParametros(bool focarCampo)
    {
        AbasLaterais.SelectedItem = TabParametros;
        AtualizarEstadoGraficoEMenus();

        if (focarCampo)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (_sessao.MshImportadoAtivo)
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
                if (_sessao.ArquivoSelecionado is null)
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

        SelecionarArquivoViaDialogo(_sessao.ArquivoSelecionado is not null);
    }

    private void GerarMalhaAbaAtiva()
    {
        if (AbasLaterais.SelectedItem == TabParametros)
            _ = GerarMalhaParametrosAsync();
        else
            _ = GerarMalhaArquivoAsync();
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

    private void AlternarFocoPainelGrafico()
    {
        if (PlotView.IsKeyboardFocusWithin)
        {
            FocarPainelAtivo();
            return;
        }

        if (!_sessao.TemGrafico)
            return;

        PlotView.Focus();
    }

    private void FocarPainelAtivo()
    {
        if (AbasLaterais.SelectedItem == TabParametros)
        {
            if (_sessao.MshImportadoAtivo)
            {
                TabParametros.Focus();
                return;
            }

            TxtNelx.Focus();
            TxtNelx.SelectAll();
        }
        else if (_sessao.ArquivoSelecionado is null)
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
        var atualizouModelo = _sessao.DefinirExibicaoNos(ativo);
        SincronizarEstadoNosVisual();

        if (!atualizouModelo)
            return;

        AtualizarStatusGlobal(ativo
            ? "Exibição de nós ativada. Clique em um nó para selecionar."
            : "Exibição de nós desativada.");
        PlotView.InvalidatePlot(true);
    }

    private void DefinirNoSelecionado(NoSelecionado? no, bool invalidar = true)
    {
        if (!_sessao.DefinirNoSelecionado(no))
            return;

        SincronizarBadgeNoSelecionado();
        if (!invalidar)
            return;

        AtualizarStatusGlobal(no is { } sel
            ? $"Nó {sel.Id} selecionado ({sel.X:G5}; {sel.Y:G5})."
            : "Seleção de nó removida.");

        if (PlotView.Model is not null)
            PlotView.InvalidatePlot(false);
    }

    private void SincronizarEstadoNosVisual()
    {
        BtnExibirNos.IsChecked = _sessao.ExibirNosAtivo;
        MenuExibirNos.IsChecked = _sessao.ExibirNosAtivo;
        SincronizarBadgeNoSelecionado();
    }

    private void SincronizarBadgeNoSelecionado()
    {
        if (_sessao.NoSelecionado is { } selecionado)
        {
            TxtNoSelecionado.Text = $"Nó #{selecionado.Id} ({selecionado.X:G5}; {selecionado.Y:G5})";
            BadgeNoSelecionado.ToolTip =
                $"Nó {selecionado.Id}\nX = {selecionado.X:G10}\nY = {selecionado.Y:G10}\nClique novamente, fora ou pressione Esc para desmarcar";
            BadgeNoSelecionado.Visibility = Visibility.Visible;
            return;
        }

        TxtNoSelecionado.Text = string.Empty;
        BadgeNoSelecionado.ToolTip = null;
        BadgeNoSelecionado.Visibility = Visibility.Collapsed;
    }

    private void PlotView_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_sessao.ExibirNosAtivo || _sessao.SerieNosAtual is null || PlotView.Model is null ||
            Keyboard.Modifiers != ModifierKeys.None)
            return;

        var pos = e.GetPosition(PlotView);
        if (!PlotView.Model.PlotArea.Contains(pos.X, pos.Y))
            return;

        PlotView.Focus();
        e.Handled = true;

        if (!_sessao.ProcessarCliqueNo(new ScreenPoint(pos.X, pos.Y), RaioSelecaoNoPx))
            return;

        SincronizarBadgeNoSelecionado();
        AtualizarStatusGlobal(_sessao.NoSelecionado is { } sel
            ? $"Nó {sel.Id} selecionado ({sel.X:G5}; {sel.Y:G5})."
            : "Seleção de nó removida.");
        PlotView.InvalidatePlot(false);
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

    private void ZoomGrafico(double fator)
    {
        if (!MeshSession.ZoomModelo(PlotView.Model, fator))
            return;

        PlotView.InvalidatePlot(false);
        AtualizarStatusGlobal(fator > 1 ? "Zoom aproximado." : "Zoom afastado.");
    }

    private void MoverGrafico(double fracaoX, double fracaoY)
    {
        if (MeshSession.MoverModelo(PlotView.Model, fracaoX, fracaoY))
            PlotView.InvalidatePlot(false);
    }

    private void ResetarZoomGrafico()
    {
        if (PlotView.Model is null)
            return;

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
        var temGrafico = _sessao.TemGrafico;

        PlotView.Visibility = temGrafico ? Visibility.Visible : Visibility.Collapsed;
        TxtLabelEixoY.Visibility = temGrafico ? Visibility.Visible : Visibility.Collapsed;
        OverlayGraficoVazio.Visibility = temGrafico ? Visibility.Collapsed : Visibility.Visible;
        TxtTituloGrafico.Text = temGrafico ? _sessao.ResumoGrafico : string.Empty;

        var parametrosHabilitados = _sessao.ParametrosHabilitados;
        TxtNelx.IsEnabled = parametrosHabilitados;
        TxtNely.IsEnabled = parametrosHabilitados;
        TxtLx.IsEnabled = parametrosHabilitados;
        TxtLy.IsEnabled = parametrosHabilitados;
        BtnGerarMalhaParametros.IsEnabled = parametrosHabilitados;
        BtnLimparMalhaParametros.IsEnabled = _sessao.PodeLimparParametros;
        TxtAvisoMalhaImportada.Visibility = _sessao.MshImportadoAtivo ? Visibility.Visible : Visibility.Collapsed;

        var arquivoHabilitado = _sessao.ArquivoHabilitado;
        DropZoneArquivo.AllowDrop = arquivoHabilitado;
        BtnSelecionarArquivo.IsEnabled = arquivoHabilitado;
        BtnSubstituirArquivo.IsEnabled = arquivoHabilitado;
        BtnRemoverArquivo.IsEnabled = _sessao.PodeRemoverArquivo;
        BtnGerarMalhaArquivo.IsEnabled = arquivoHabilitado;
        BtnLimparMalha.IsEnabled = _sessao.PodeLimparArquivo;

        var exibirNosHabilitado = _sessao.PodeExibirNos;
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
        MenuDesfazer.IsEnabled = _sessao.PodeDesfazer;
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

    private enum StatusTipo
    {
        Oculto,
        Carregando,
        Sucesso,
        Erro
    }
}
