using OxyPlot;
using TopOptUI.Themes;

namespace TopOptUI;

internal enum OrigemMalha
{
    Nenhuma,
    Parametros,
    ArquivoParametros,
    ArquivoMsh
}

/// <summary>
///     Controlador puro de estado da sessão de malha, seleção de nós, câmera do OxyPlot e histórico de Desfazer,
///     desacoplado de controles WPF para permitir evolução segura rumo ao solver MEF e testes unitários rápidos.
/// </summary>
internal sealed class MeshSession
{
    private UndoSnapshot? _ultimoUndo;

    public FileMetadata? ArquivoSelecionado { get; private set; }

    public OrigemMalha Origem { get; private set; } = OrigemMalha.Nenhuma;

    public PlotModel? ModeloAtual { get; private set; }

    public MalhaNodeSeries? SerieNosAtual { get; private set; }

    public MeshConfig? ConfigGradeAtual { get; private set; }

    public bool ExibirNosAtivo { get; private set; }

    public NoSelecionado? NoSelecionado { get; private set; }

    public string ResumoGrafico { get; private set; } = string.Empty;

    public bool ProcessandoParametros { get; set; }

    public bool ProcessandoArquivo { get; set; }

    public string? DescricaoUndo => _ultimoUndo?.AcaoDescricao;

    public bool EstaProcessando => ProcessandoParametros || ProcessandoArquivo;

    public bool TemGrafico => ModeloAtual is not null && Origem != OrigemMalha.Nenhuma;

    public bool MshImportadoAtivo => Origem == OrigemMalha.ArquivoMsh;

    public bool ParametrosHabilitados => !MshImportadoAtivo && !EstaProcessando;

    public bool ArquivoHabilitado => !EstaProcessando;

    public bool PodeRemoverArquivo => ArquivoHabilitado && ArquivoSelecionado is not null;

    public bool PodeLimparParametros =>
        !EstaProcessando && TemGrafico && Origem is OrigemMalha.Parametros or OrigemMalha.ArquivoParametros;

    public bool PodeLimparArquivo =>
        !EstaProcessando && TemGrafico && Origem is OrigemMalha.ArquivoMsh or OrigemMalha.ArquivoParametros;

    public bool PodeExibirNos => TemGrafico && !EstaProcessando;

    public bool PodeDesfazer => !EstaProcessando && _ultimoUndo is not null;

    public void SelecionarArquivo(FileMetadata arquivo)
    {
        ArgumentNullException.ThrowIfNull(arquivo);
        InvalidarUndo();
        ArquivoSelecionado = arquivo;
    }

    public void AplicarMalhaParametrica(MeshConfig config, PlotModel modelo)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(modelo);

        InvalidarUndo();
        PrepararNosParaModelo(modelo, serieNos: null, configGrade: config);
        ConfigurarApresentacaoModelo(modelo);

        ModeloAtual = modelo;
        Origem = OrigemMalha.Parametros;
        ResumoGrafico = $"Malha {config.Nelx} × {config.Nely} ({config.Lx:G4} × {config.Ly:G4})";
    }

    public void AplicarMalhaArquivoParametros(string nomeArquivo, MeshConfig config, PlotModel modelo)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(modelo);

        InvalidarUndo();
        PrepararNosParaModelo(modelo, serieNos: null, configGrade: config);
        ConfigurarApresentacaoModelo(modelo);

        ModeloAtual = modelo;
        Origem = OrigemMalha.ArquivoParametros;
        ResumoGrafico = $"{nomeArquivo} ({config.Nelx} × {config.Nely} elementos)";
    }

    public void AplicarMalhaMsh(string nomeArquivo, int quantidadeNos, int quantidadeElementos, PlotModel modelo,
        MalhaNodeSeries serieNos)
    {
        ArgumentNullException.ThrowIfNull(modelo);
        ArgumentNullException.ThrowIfNull(serieNos);

        InvalidarUndo();
        PrepararNosParaModelo(modelo, serieNos, configGrade: null);
        ConfigurarApresentacaoModelo(modelo);

        ModeloAtual = modelo;
        Origem = OrigemMalha.ArquivoMsh;
        ResumoGrafico = $"{nomeArquivo} ({quantidadeNos} nós, {quantidadeElementos} elementos)";
    }

    public bool TentarRemoverArquivo()
    {
        if (!PodeRemoverArquivo)
            return false;

        _ultimoUndo = CriarSnapshotUndo("Arquivo removido.");
        ArquivoSelecionado = null;
        return true;
    }

    public bool TentarLimparMalhaParametros()
    {
        if (!PodeLimparParametros)
            return false;

        _ultimoUndo = CriarSnapshotUndo("Malha removida.");
        LimparGraficoENos();
        return true;
    }

    public bool TentarLimparMalhaArquivo()
    {
        if (EstaProcessando || (!PodeLimparArquivo && ArquivoSelecionado is null))
            return false;

        _ultimoUndo = CriarSnapshotUndo("Malha removida.");
        LimparGraficoENos();
        ArquivoSelecionado = null;
        return true;
    }

    public bool TentarDesfazer(out bool modeloSubstituido)
    {
        modeloSubstituido = false;
        if (!PodeDesfazer || _ultimoUndo is null)
            return false;

        var snapshot = _ultimoUndo;
        _ultimoUndo = null;
        ArquivoSelecionado = snapshot.Arquivo;

        if (!ReferenceEquals(ModeloAtual, snapshot.ModeloGrafico))
        {
            modeloSubstituido = true;
            Origem = snapshot.Origem;
            ConfigGradeAtual = snapshot.ConfigGrade;
            ResumoGrafico = snapshot.DescricaoStatusGrafico;

            if (snapshot.ModeloGrafico is not null)
            {
                ExibirNosAtivo = snapshot.ExibirNosAtivo;
                SerieNosAtual = snapshot.ModeloGrafico.Series.OfType<MalhaNodeSeries>().FirstOrDefault();

                if (SerieNosAtual is null && ExibirNosAtivo && ConfigGradeAtual is not null)
                {
                    SerieNosAtual = MalhaNodeSeries.CriarDeGrade(ConfigGradeAtual);
                    snapshot.ModeloGrafico.Series.Add(SerieNosAtual);
                }

                if (SerieNosAtual is not null)
                    SerieNosAtual.IsVisible = ExibirNosAtivo;

                ThemeService.ApplyToPlotModel(snapshot.ModeloGrafico);
                snapshot.ModeloGrafico.ResetAllAxes();
                ModeloAtual = snapshot.ModeloGrafico;
                DefinirNoSelecionado(ExibirNosAtivo ? snapshot.NoSelecionado : null);
            }
            else
            {
                LimparGraficoENos();
            }
        }

        return true;
    }

    public void InvalidarUndo()
    {
        _ultimoUndo = null;
    }

    public bool DefinirExibicaoNos(bool ativo)
    {
        ExibirNosAtivo = ativo;
        if (ModeloAtual is null)
            return false;

        if (ativo)
        {
            if (SerieNosAtual is null && ConfigGradeAtual is not null)
            {
                SerieNosAtual = MalhaNodeSeries.CriarDeGrade(ConfigGradeAtual);
                ModeloAtual.Series.Add(SerieNosAtual);
            }

            if (SerieNosAtual is not null)
            {
                ThemeService.ApplyToNodeSeries(SerieNosAtual);
                SerieNosAtual.IsVisible = true;
            }
        }
        else
        {
            DefinirNoSelecionado(null);
            if (SerieNosAtual is not null)
                SerieNosAtual.IsVisible = false;
        }

        return true;
    }

    public bool DefinirNoSelecionado(NoSelecionado? no)
    {
        if (NoSelecionado == no)
            return false;

        NoSelecionado = no;
        if (SerieNosAtual is not null)
            SerieNosAtual.IndiceSelecionado = no?.Indice;

        return true;
    }

    public bool ProcessarCliqueNo(ScreenPoint pontoTela, double raioMaximoPx)
    {
        if (!ExibirNosAtivo || SerieNosAtual is null || ModeloAtual is null)
            return false;

        if (SerieNosAtual.TentarEncontrarNoMaisProximo(pontoTela, raioMaximoPx, out var encontrado))
        {
            var alvo = NoSelecionado is { } atual && atual.Id == encontrado.Id ? (NoSelecionado?)null : encontrado;
            return DefinirNoSelecionado(alvo);
        }

        return NoSelecionado is not null && DefinirNoSelecionado(null);
    }

    public static void ConfigurarApresentacaoModelo(PlotModel modelo)
    {
        ArgumentNullException.ThrowIfNull(modelo);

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

    public static bool ZoomModelo(PlotModel? modelo, double fator)
    {
        if (modelo is null)
            return false;

        foreach (var eixo in modelo.Axes)
            eixo.ZoomAtCenter(fator);

        return true;
    }

    public static bool MoverModelo(PlotModel? modelo, double fracaoX, double fracaoY)
    {
        if (modelo is null)
            return false;

        var eixoX = modelo.DefaultXAxis ?? modelo.Axes.FirstOrDefault(a => a.IsHorizontal());
        if (fracaoX != 0 && eixoX is not null)
        {
            var passoX = (eixoX.ActualMaximum - eixoX.ActualMinimum) * fracaoX;
            eixoX.Zoom(eixoX.ActualMinimum + passoX, eixoX.ActualMaximum + passoX);
        }

        var eixoY = modelo.DefaultYAxis ?? modelo.Axes.FirstOrDefault(a => a.IsVertical());
        if (fracaoY != 0 && eixoY is not null)
        {
            var passoY = (eixoY.ActualMaximum - eixoY.ActualMinimum) * fracaoY;
            eixoY.Zoom(eixoY.ActualMinimum + passoY, eixoY.ActualMaximum + passoY);
        }

        return true;
    }

    private void PrepararNosParaModelo(PlotModel modelo, MalhaNodeSeries? serieNos, MeshConfig? configGrade)
    {
        DefinirNoSelecionado(null);
        SerieNosAtual = serieNos;
        ConfigGradeAtual = configGrade;

        if (SerieNosAtual is null && ExibirNosAtivo && ConfigGradeAtual is not null)
            SerieNosAtual = MalhaNodeSeries.CriarDeGrade(ConfigGradeAtual);

        if (SerieNosAtual is not null)
        {
            ThemeService.ApplyToNodeSeries(SerieNosAtual);
            SerieNosAtual.IsVisible = ExibirNosAtivo;
            modelo.Series.Add(SerieNosAtual);
        }
    }

    private void LimparGraficoENos()
    {
        DefinirNoSelecionado(null);
        ModeloAtual = null;
        SerieNosAtual = null;
        ConfigGradeAtual = null;
        ExibirNosAtivo = false;
        Origem = OrigemMalha.Nenhuma;
        ResumoGrafico = string.Empty;
    }

    private UndoSnapshot CriarSnapshotUndo(string descricao)
    {
        return new UndoSnapshot(
            ArquivoSelecionado,
            Origem,
            ModeloAtual,
            ConfigGradeAtual,
            ExibirNosAtivo,
            NoSelecionado,
            ResumoGrafico,
            descricao);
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
}
