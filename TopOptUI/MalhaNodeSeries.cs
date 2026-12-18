using OxyPlot;
using OxyPlot.Series;
using TopOptUI.Themes;

namespace TopOptUI;

internal readonly record struct NoSelecionado(int Indice, int Id, double X, double Y);

// Série discreta de nós da malha desenhada em lotes via DrawRectangles (4 vértices por nó,
// bem abaixo do limite de 65.535 vértices/índices de 16 bits do pipeline Direct3D 9 do WPF).
// Fica oculta por padrão (IsVisible = false) e só é desenhada quando o usuário liga a chave.
internal sealed class MalhaNodeSeries : XYAxisSeries
{
    internal const int MaxNosPorLote = 2_000;
    private const double TamanhoPontoPx = 3.0;
    private const double MeioPontoPx = TamanhoPontoPx / 2.0;
    private const double DiametroSelecionadoPx = 9.0;
    private const double RaioSelecionadoPx = DiametroSelecionadoPx / 2.0;

    private readonly int[] _ids;
    private readonly double[] _xs;
    private readonly double[] _ys;
    private readonly List<OxyRect> _bufferTela = [];
    private readonly double _minX;
    private readonly double _maxX;
    private readonly double _minY;
    private readonly double _maxY;
    private int? _indiceSelecionado;

    public MalhaNodeSeries(int[] ids, double[] xs, double[] ys)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(xs);
        ArgumentNullException.ThrowIfNull(ys);
        if (ids.Length != xs.Length || ids.Length != ys.Length)
            throw new ArgumentException("Os vetores de ids e coordenadas devem ter o mesmo tamanho.");

        _ids = ids;
        _xs = xs;
        _ys = ys;
        IsVisible = false;
        EdgeRenderingMode = EdgeRenderingMode.PreferGeometricAccuracy;

        var minX = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var minY = double.PositiveInfinity;
        var maxY = double.NegativeInfinity;

        for (var i = 0; i < ids.Length; i++)
        {
            var x = xs[i];
            var y = ys[i];
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }

        _minX = minX;
        _maxX = maxX;
        _minY = minY;
        _maxY = maxY;

        ThemeService.ApplyToNodeSeries(this);
    }

    public OxyColor NodeColor { get; internal set; } = OxyColors.Automatic;

    public OxyColor SelectedNodeColor { get; internal set; } = OxyColors.Automatic;

    public OxyColor SelectedNodeBorderColor { get; internal set; } = OxyColors.Automatic;

    public int QuantidadeNos => _ids.Length;

    public int? IndiceSelecionado
    {
        get => _indiceSelecionado;
        set
        {
            if (value is { } idx && (idx < 0 || idx >= _ids.Length))
                throw new ArgumentOutOfRangeException(nameof(value));
            _indiceSelecionado = value;
        }
    }

    public static MalhaNodeSeries CriarDeMalhaMsh(Dictionary<int, DataPoint> nos)
    {
        ArgumentNullException.ThrowIfNull(nos);
        var ids = new int[nos.Count];
        var xs = new double[nos.Count];
        var ys = new double[nos.Count];

        var i = 0;
        foreach (var (id, ponto) in nos)
        {
            ids[i] = id;
            xs[i] = ponto.X;
            ys[i] = ponto.Y;
            i++;
        }

        return new MalhaNodeSeries(ids, xs, ys);
    }

    public static MalhaNodeSeries CriarDeGrade(MeshConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var colunas = config.Nelx + 1;
        var linhas = config.Nely + 1;
        var total = colunas * linhas;
        var dx = config.Lx / config.Nelx;
        var dy = config.Ly / config.Nely;

        var ids = new int[total];
        var xs = new double[total];
        var ys = new double[total];

        var indice = 0;
        for (var j = 0; j < linhas; j++)
        {
            var y = j == config.Nely ? config.Ly : j * dy;
            for (var i = 0; i < colunas; i++)
            {
                ids[indice] = indice + 1;
                xs[indice] = i == config.Nelx ? config.Lx : i * dx;
                ys[indice] = y;
                indice++;
            }
        }

        return new MalhaNodeSeries(ids, xs, ys);
    }

    public bool TentarEncontrarNoMaisProximo(ScreenPoint pontoTela, double raioMaximoPx, out NoSelecionado no)
    {
        no = default;
        if (_ids.Length == 0 || raioMaximoPx <= 0 || XAxis is null || YAxis is null)
            return false;

        var eixoX = XAxis;
        var eixoY = YAxis;
        var escalaX = Math.Abs(eixoX.Scale);
        var escalaY = Math.Abs(eixoY.Scale);
        if (escalaX < 1e-12 || escalaY < 1e-12)
            return false;

        // Converte o raio em pixels para coordenadas de dados para descartar quase todos os nós antes de Transform.
        var tolX = raioMaximoPx / escalaX;
        var tolY = raioMaximoPx / escalaY;
        var alvoX = eixoX.InverseTransform(pontoTela.X);
        var alvoY = eixoY.InverseTransform(pontoTela.Y);
        var buscaXMin = Math.Max(eixoX.ClipMinimum, alvoX - tolX);
        var buscaXMax = Math.Min(eixoX.ClipMaximum, alvoX + tolX);
        var buscaYMin = Math.Max(eixoY.ClipMinimum, alvoY - tolY);
        var buscaYMax = Math.Min(eixoY.ClipMaximum, alvoY + tolY);

        var melhorDistQuad = raioMaximoPx * raioMaximoPx;
        var melhorIndice = -1;

        for (var i = 0; i < _ids.Length; i++)
        {
            var x = _xs[i];
            var y = _ys[i];
            if (x < buscaXMin || x > buscaXMax || y < buscaYMin || y > buscaYMax)
                continue;

            var dx = eixoX.Transform(x) - pontoTela.X;
            var dy = eixoY.Transform(y) - pontoTela.Y;
            var distQuad = dx * dx + dy * dy;
            if (distQuad < melhorDistQuad)
            {
                melhorDistQuad = distQuad;
                melhorIndice = i;
            }
        }

        if (melhorIndice < 0)
            return false;

        no = new NoSelecionado(melhorIndice, _ids[melhorIndice], _xs[melhorIndice], _ys[melhorIndice]);
        return true;
    }

    // A seleção é tratada diretamente pelo clique esquerdo no PlotView; desativa o tracker padrão do OxyPlot.
    public override TrackerHitResult? GetNearestPoint(ScreenPoint point, bool interpolate)
    {
        return null;
    }

    protected override void SetDefaultValues()
    {
    }

    protected override void UpdateData()
    {
    }

    protected override void UpdateMaxMin()
    {
        // Não altera os limites dos eixos para que ligar/desligar os nós nunca desloque o enquadramento.
        base.UpdateMaxMin();
    }

    public override void Render(IRenderContext rc)
    {
        if (_ids.Length == 0 || XAxis is null || YAxis is null)
            return;

        var eixoX = XAxis;
        var eixoY = YAxis;
        var xMin = eixoX.ClipMinimum;
        var xMax = eixoX.ClipMaximum;
        var yMin = eixoY.ClipMinimum;
        var yMax = eixoY.ClipMaximum;

        if (_maxX < xMin || _minX > xMax || _maxY < yMin || _minY > yMax)
            return;

        _bufferTela.Clear();
        _bufferTela.EnsureCapacity(Math.Min(_ids.Length, MaxNosPorLote));

        var tudoVisivel = _minX >= xMin && _maxX <= xMax && _minY >= yMin && _maxY <= yMax;
        for (var i = 0; i < _ids.Length; i++)
        {
            var x = _xs[i];
            var y = _ys[i];
            if (!tudoVisivel && (x < xMin || x > xMax || y < yMin || y > yMax))
                continue;

            var sx = eixoX.Transform(x);
            var sy = eixoY.Transform(y);
            _bufferTela.Add(new OxyRect(sx - MeioPontoPx, sy - MeioPontoPx, TamanhoPontoPx, TamanhoPontoPx));

            if (_bufferTela.Count == MaxNosPorLote)
                DesenharLote(rc);
        }

        if (_bufferTela.Count > 0)
            DesenharLote(rc);

        if (_indiceSelecionado is { } idx)
        {
            var x = _xs[idx];
            var y = _ys[idx];
            if (x >= xMin && x <= xMax && y >= yMin && y <= yMax)
            {
                var sx = eixoX.Transform(x);
                var sy = eixoY.Transform(y);
                rc.DrawEllipse(
                    new OxyRect(sx - RaioSelecionadoPx, sy - RaioSelecionadoPx, DiametroSelecionadoPx,
                        DiametroSelecionadoPx),
                    SelectedNodeColor, SelectedNodeBorderColor, 1.8, EdgeRenderingMode.PreferGeometricAccuracy);
            }
        }
    }

    public override void RenderLegend(IRenderContext rc, OxyRect legendBox)
    {
    }

    private void DesenharLote(IRenderContext rc)
    {
        rc.DrawRectangles(_bufferTela, NodeColor, OxyColors.Undefined, 0, EdgeRenderingMode);
        _bufferTela.Clear();
    }
}
