using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    private const string NelxPadrao = "30";
    private const string NelyPadrao = "10";
    private const string LxPadrao = "3,0";
    private const string LyPadrao = "1,0";
    private const int LimiteElementosUi = 500;

    // Constantes de tema sincronizadas com MainWindow.xaml
    private static readonly Brush VerdeFoco = CriarBrush("#1E5631");
    private static readonly Brush SucessoTexto = CriarBrush("#1E5631");
    private static readonly Brush SucessoFundo = CriarBrush("#F0F7F2");
    private static readonly Brush SucessoBorda = CriarBrush("#B5D6BE");
    private static readonly Brush ErroTexto = CriarBrush("#B91C1C");
    private static readonly Brush ErroFundo = CriarBrush("#FEF2F2");
    private static readonly Brush ErroBorda = CriarBrush("#E5A4A4");
    private static readonly Brush BordaSutil = CriarBrush("#D5DBE1");
    private static readonly Brush FundoDrop = CriarBrush("#FAFBFD");

    // Temporizadores por elemento de aviso e para expiração da barra de status (~4 s -> "Pronto").
    private readonly Dictionary<UIElement, DispatcherTimer> _temporizadoresAviso = new();
    private readonly DispatcherTimer _temporizadorStatusGlobal;

    private FileMetadata? _arquivoSelecionado;
    private bool _temMalhaCarregada;
    private bool _malhaMshCarregada;
    private bool _ultimaMalhaVeioDeParametros;
    private bool _processandoParametros;
    private bool _processandoArquivo;
    private string _resumoGraficoAtual = string.Empty;
    private UndoSnapshot? _ultimoUndo;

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

        if (_ultimaMalhaVeioDeParametros && PlotView.Model is not null)
            AtualizarStatusGlobal("Parâmetros alterados.");
    }

    // ========================================================================
    //  ATALHOS GLOBAIS DE TECLADO (MANTIDOS NOS MENUS E TOOLTIPS)
    // ========================================================================

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;

        if (key == Key.F1 && mods == ModifierKeys.None)
        {
            e.Handled = true;
            AbrirAjuda(abrirAbaFormatos: false);
            return;
        }

        if (key == Key.F1 && mods == ModifierKeys.Shift)
        {
            e.Handled = true;
            AbrirAjuda(abrirAbaFormatos: true);
            return;
        }

        if ((key == Key.F2 && mods == ModifierKeys.None) ||
            (mods == ModifierKeys.Control && (key == Key.D1 || key == Key.NumPad1)))
        {
            e.Handled = true;
            IrParaAbaParametros(focarCampo: true);
            return;
        }

        if ((key == Key.F3 && mods == ModifierKeys.None) ||
            (mods == ModifierKeys.Control && (key == Key.D2 || key == Key.NumPad2)))
        {
            e.Handled = true;
            IrParaAbaArquivo(focarAcaoPrincipal: true);
            return;
        }

        if ((key == Key.F4 && mods == ModifierKeys.None) ||
            (key == Key.O && mods == ModifierKeys.Control))
        {
            e.Handled = true;
            SelecionarOuSubstituirArquivoGlobal();
            return;
        }

        if ((key == Key.F5 && mods == ModifierKeys.None) ||
            (key == Key.Enter && mods == ModifierKeys.Control))
        {
            e.Handled = true;
            GerarMalhaAbaAtiva();
            return;
        }

        if (key == Key.F6 && mods == ModifierKeys.None)
        {
            e.Handled = true;
            AlternarFocoPainelGrafico();
            return;
        }

        if (key == Key.F8 && mods == ModifierKeys.None)
        {
            e.Handled = true;
            if (BtnLimparMalha.IsEnabled)
                ExecutarLimparMalha();
            return;
        }

        if (key == Key.Delete && mods == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (_arquivoSelecionado is not null && BtnRemoverArquivo.IsEnabled)
            {
                e.Handled = true;
                ExecutarRemoverArquivo();
            }

            return;
        }

        if (key == Key.R && mods == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            RestaurarParametrosPadrao();
            return;
        }

        // Ctrl+Z: desfaz limpeza/remoção quando não há edição pendente no TextBox focado.
        if (key == Key.Z && mods == ModifierKeys.Control && _ultimoUndo is not null &&
            !(Keyboard.FocusedElement is TextBox caixaFocada && caixaFocada.CanUndo))
        {
            e.Handled = true;
            DesfazerUltimaLimpeza();
            return;
        }

        if (mods == ModifierKeys.Control)
        {
            if (key == Key.OemPlus || key == Key.Add)
            {
                e.Handled = true;
                ZoomGrafico(1.25);
                return;
            }

            if (key == Key.OemMinus || key == Key.Subtract)
            {
                e.Handled = true;
                ZoomGrafico(0.8);
                return;
            }

            if (key == Key.D0 || key == Key.NumPad0)
            {
                e.Handled = true;
                ResetarZoomGrafico();
                return;
            }
        }

        if (key == Key.Escape && mods == ModifierKeys.None)
        {
            if (PlotView.IsKeyboardFocusWithin)
            {
                e.Handled = true;
                FocarPainelAtivo();
                return;
            }

            if (OcultarBannersVisiveis())
                e.Handled = true;
        }
    }

    // ========================================================================
    //  GERAÇÃO DE MALHA POR PARÂMETROS (ABA 1)
    // ========================================================================

    private async void BtnGerarMalhaParametros_Click(object sender, RoutedEventArgs e)
    {
        await GerarMalhaParametrosAsync();
    }

    private async Task GerarMalhaParametrosAsync()
    {
        if (_processandoParametros || _malhaMshCarregada)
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
            ConfigurarApresentacaoModelo(modelo);
            PlotView.Model = modelo;
            _temMalhaCarregada = false;
            _malhaMshCarregada = false;
            _ultimaMalhaVeioDeParametros = true;
            BtnLimparMalha.IsEnabled = false;
            _resumoGraficoAtual =
                $"Malha {validacao.Value.Nelx} × {validacao.Value.Nely} ({validacao.Value.Lx:G4} × {validacao.Value.Ly:G4})";

            AtualizarEstadoGraficoEMenus();
            AgendarEnquadramentoGrafico();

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

        if (!ValidarInteiroLimite(TxtNelx.Text))
        {
            TxtNelx.Tag = "Error";
            primeiroInvalido ??= TxtNelx;
        }

        if (!ValidarInteiroLimite(TxtNely.Text))
        {
            TxtNely.Tag = "Error";
            primeiroInvalido ??= TxtNely;
        }

        if (!ValidarNumeroPositivo(TxtLx.Text))
        {
            TxtLx.Tag = "Error";
            primeiroInvalido ??= TxtLx;
        }

        if (!ValidarNumeroPositivo(TxtLy.Text))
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

    private static bool ValidarInteiroLimite(string? texto)
    {
        return int.TryParse((texto ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var valor) &&
               valor >= 1 && valor <= LimiteElementosUi;
    }

    private static bool ValidarNumeroPositivo(string? texto)
    {
        var normalizado = (texto ?? "").Trim().Replace(',', '.');
        return double.TryParse(normalizado, NumberStyles.Float, CultureInfo.InvariantCulture, out var valor) &&
               valor > 0 && !double.IsNaN(valor) && !double.IsInfinity(valor);
    }

    private void RestaurarParametrosPadrao()
    {
        if (_malhaMshCarregada || _processandoParametros)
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
        if (_arquivoSelecionado is null)
            return;

        RegistrarUndo(new UndoSnapshot(
            _arquivoSelecionado,
            _temMalhaCarregada,
            _malhaMshCarregada,
            PlotView.Model,
            _resumoGraficoAtual,
            "Arquivo removido."));

        LimparEstadoArquivo();
        AtualizarEstadoGraficoEMenus();
        AtualizarStatusGlobal("Arquivo removido.");

        if (AbasLaterais.SelectedItem == TabArquivo)
            BtnSelecionarArquivo.Focus();
    }

    private void ExecutarLimparMalha()
    {
        if (_temMalhaCarregada || _arquivoSelecionado is not null)
        {
            RegistrarUndo(new UndoSnapshot(
                _arquivoSelecionado,
                _temMalhaCarregada,
                _malhaMshCarregada,
                PlotView.Model,
                _resumoGraficoAtual,
                "Malha removida."));
        }

        PlotView.Model = null;
        PlotView.InvalidatePlot(true);
        _temMalhaCarregada = false;
        _malhaMshCarregada = false;
        _ultimaMalhaVeioDeParametros = false;
        _resumoGraficoAtual = string.Empty;
        BtnLimparMalha.IsEnabled = false;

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
        if (_processandoArquivo)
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
        DefinirControlesArquivoHabilitados(false);
        try
        {
            AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Carregando,
                "Processando arquivo...");
            AtualizarStatusGlobal("Processando arquivo...", expirar: false);

            var caminho = _arquivoSelecionado.FullPath;

            if (caminho.EndsWith(".msh", StringComparison.OrdinalIgnoreCase))
            {
                var leitura = await Task.Run(() => MshParser.Ler(caminho));

                if (!leitura.Success || leitura.Value is null)
                {
                    var erroMsh = leitura.Error ?? "Erro ao ler arquivo .msh.";
                    AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Erro,
                        erroMsh);
                    AtualizarStatusGlobal(erroMsh);
                    return;
                }

                var modeloMsh = MshParser.CriarModelo(leitura.Value, _arquivoSelecionado.Name);
                ConfigurarApresentacaoModelo(modeloMsh);
                PlotView.Model = modeloMsh;
                _temMalhaCarregada = true;
                _malhaMshCarregada = true;
                _ultimaMalhaVeioDeParametros = false;
                _resumoGraficoAtual =
                    $"{_arquivoSelecionado.Name} ({leitura.Value.Nos.Count} nós, {leitura.Value.Elementos.Count} elementos)";

                AtualizarEstadoGraficoEMenus();
                AgendarEnquadramentoGrafico();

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
            ConfigurarApresentacaoModelo(modeloArq);
            PlotView.Model = modeloArq;
            _temMalhaCarregada = true;
            _malhaMshCarregada = false;
            _ultimaMalhaVeioDeParametros = false;
            _resumoGraficoAtual =
                $"{_arquivoSelecionado.Name} ({resultado.Value.Nelx} × {resultado.Value.Nely} elementos)";

            AtualizarEstadoGraficoEMenus();
            AgendarEnquadramentoGrafico();

            AtualizarBannerStatus(BannerStatusArquivo, ProgressArquivo, TxtStatusArquivo, StatusTipo.Sucesso,
                "Malha gerada.");
            AtualizarStatusGlobal("Malha gerada.");
        }
        finally
        {
            _processandoArquivo = false;
            DefinirControlesArquivoHabilitados(true);
            AtualizarEstadoGraficoEMenus();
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
            AplicarResultadoSelecao(Result<FileMetadata>.Fail("Nenhum arquivo válido."),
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
        if (_processandoArquivo)
            return;

        var dialog = new OpenFileDialog
        {
            Title = substituindo ? "Substituir Arquivo" : "Selecionar Arquivo",
            Filter = "Malha Gmsh (*.msh)|*.msh|Todos os arquivos (*.*)|*.*",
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
        if (_ultimoUndo is null)
            return;

        var snapshot = _ultimoUndo;
        InvalidarUndo();

        if (snapshot.Arquivo is not null)
            PreencherCartaoArquivo(snapshot.Arquivo);
        else
            LimparEstadoArquivo();

        PlotView.Model = snapshot.ModeloGrafico;
        _temMalhaCarregada = snapshot.TemMalhaCarregada;
        _malhaMshCarregada = snapshot.MalhaMshCarregada;
        _resumoGraficoAtual = snapshot.DescricaoStatusGrafico;
        BtnLimparMalha.IsEnabled = !_processandoArquivo && _temMalhaCarregada;

        AtualizarEstadoGraficoEMenus();
        if (PlotView.Model is not null)
            AgendarEnquadramentoGrafico();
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
                if (_malhaMshCarregada)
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
            if (_malhaMshCarregada)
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
        CardGrafico.BorderBrush = VerdeFoco;
    }

    private void PlotView_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        CardGrafico.BorderBrush = Brushes.Transparent;
    }

    private void PlotView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (PlotView.Model is null || Keyboard.Modifiers != ModifierKeys.None)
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
            case Key.Home:
            case Key.D0:
            case Key.NumPad0:
                ResetarZoomGrafico();
                e.Handled = true;
                break;
        }
    }

    private void ConfigurarApresentacaoModelo(PlotModel modelo)
    {
        // Remove título interno (nome/estatísticas ficam só no cabeçalho do painel) e impõe razão 1:1.
        modelo.Title = null;
        modelo.PlotType = PlotType.Cartesian;
        modelo.Padding = new OxyThickness(8, 12, 16, 12);
        modelo.PlotMargins = new OxyThickness(56, 14, 18, 44);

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

    private void AgendarEnquadramentoGrafico()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (PlotView.Model is null)
                return;

            PlotView.ResetAllAxes();
            PlotView.InvalidatePlot(true);
        });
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

        PlotView.ResetAllAxes();
        PlotView.InvalidatePlot(true);
        AtualizarStatusGlobal("Enquadrado.");
    }

    private void MenuSelecionarArquivo_Click(object sender, RoutedEventArgs e) => SelecionarOuSubstituirArquivoGlobal();
    private void MenuRemoverArquivo_Click(object sender, RoutedEventArgs e) => ExecutarRemoverArquivo();
    private void MenuDesfazer_Click(object sender, RoutedEventArgs e) => DesfazerUltimaLimpeza();
    private void MenuFechar_Click(object sender, RoutedEventArgs e) => Close();
    private void MenuGerarMalha_Click(object sender, RoutedEventArgs e) => GerarMalhaAbaAtiva();
    private void MenuLimparMalha_Click(object sender, RoutedEventArgs e) => ExecutarLimparMalha();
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
        var temGrafico = PlotView.Model is not null;
        PlotView.Visibility = temGrafico ? Visibility.Visible : Visibility.Collapsed;
        TxtLabelEixoY.Visibility = temGrafico ? Visibility.Visible : Visibility.Collapsed;
        OverlayGraficoVazio.Visibility = temGrafico ? Visibility.Collapsed : Visibility.Visible;
        TxtTituloGrafico.Text = temGrafico ? _resumoGraficoAtual : string.Empty;

        var parametrosHabilitados = !_malhaMshCarregada && !_processandoParametros;
        TxtNelx.IsEnabled = parametrosHabilitados;
        TxtNely.IsEnabled = parametrosHabilitados;
        TxtLx.IsEnabled = parametrosHabilitados;
        TxtLy.IsEnabled = parametrosHabilitados;
        BtnGerarMalhaParametros.IsEnabled = parametrosHabilitados;
        TxtAvisoMalhaImportada.Visibility = _malhaMshCarregada ? Visibility.Visible : Visibility.Collapsed;

        BtnZoomIn.IsEnabled = temGrafico;
        BtnZoomOut.IsEnabled = temGrafico;
        BtnResetarZoom.IsEnabled = temGrafico;
        MenuZoomIn.IsEnabled = temGrafico;
        MenuZoomOut.IsEnabled = temGrafico;
        MenuResetarZoom.IsEnabled = temGrafico;

        MenuLimparMalha.IsEnabled = BtnLimparMalha.IsEnabled;
        MenuRemoverArquivo.IsEnabled = _arquivoSelecionado is not null && BtnRemoverArquivo.IsEnabled;
        MenuDesfazer.IsEnabled = _ultimoUndo is not null;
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

        BannerFeedbackSelecao.Background = sucesso ? SucessoFundo : ErroFundo;
        BannerFeedbackSelecao.BorderBrush = sucesso ? SucessoBorda : ErroBorda;
        TxtFeedbackSelecao.Foreground = sucesso ? SucessoTexto : ErroTexto;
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

        var erro = tipo == StatusTipo.Erro;
        banner.Background = erro ? ErroFundo : SucessoFundo;
        banner.BorderBrush = erro ? ErroBorda : SucessoBorda;
        texto.Foreground = erro ? ErroTexto : SucessoTexto;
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
        DropZoneArquivo.Background = ativo ? SucessoFundo : FundoDrop;
        DropZoneArquivo.BorderBrush = ativo ? VerdeFoco : BordaSutil;
    }

    private static Brush CriarBrush(string hex)
    {
        var brush = (Brush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }

    private sealed record UndoSnapshot(
        FileMetadata? Arquivo,
        bool TemMalhaCarregada,
        bool MalhaMshCarregada,
        PlotModel? ModeloGrafico,
        string DescricaoStatusGrafico,
        string AcaoDescricao);

    private enum StatusTipo
    {
        Oculto,
        Carregando,
        Sucesso,
        Erro
    }
}
