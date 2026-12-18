using OxyPlot;
using OxyPlot.Series;

namespace TopOptUI;

// Série de segmentos desconexos que desenha as arestas em lotes via DrawLineSegments
// (poucos Path/StreamGeometry no WPF em vez de 1 Path por aresta como ocorre com LineSeries + DataPoint.Undefined).
internal sealed class MalhaSegmentSeries : XYAxisSeries
{
    // Limita cada StreamGeometry a 2.000 segmentos (4.000 pontos) para ficar bem abaixo do limite
    // de 65.535 vértices/índices de 16 bits do pipeline Direct3D 9 do WPF (milcore) e evitar corrupção visual na GPU.
    internal const int MaxSegmentosPorLote = 2_000;
    private const int MaxPontosPorLote = MaxSegmentosPorLote * 2;

    private readonly List<DataPoint> _segmentos; // pares (p0, p1), (p2, p3), ...
    private readonly List<ScreenPoint> _bufferTela = [];
    private readonly double _minX;
    private readonly double _maxX;
    private readonly double _minY;
    private readonly double _maxY;

    // Usa PreferGeometricAccuracy por padrão (evita EdgeMode.Aliased, que aciona artefatos no rasterizador HW do WPF).
    public MalhaSegmentSeries(List<DataPoint> segmentos, OxyColor cor, double espessura,
        EdgeRenderingMode modoRenderizacao = EdgeRenderingMode.PreferGeometricAccuracy)
    {
        ArgumentNullException.ThrowIfNull(segmentos);
        if ((segmentos.Count & 1) != 0)
            throw new ArgumentException("A lista de segmentos deve conter pares de pontos.", nameof(segmentos));

        _segmentos = segmentos;
        Color = cor;
        StrokeThickness = espessura;
        EdgeRenderingMode = modoRenderizacao;

        var minX = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var minY = double.PositiveInfinity;
        var maxY = double.NegativeInfinity;

        foreach (var ponto in segmentos)
        {
            if (ponto.X < minX) minX = ponto.X;
            if (ponto.X > maxX) maxX = ponto.X;
            if (ponto.Y < minY) minY = ponto.Y;
            if (ponto.Y > maxY) maxY = ponto.Y;
        }

        _minX = minX;
        _maxX = maxX;
        _minY = minY;
        _maxY = maxY;
    }

    public OxyColor Color { get; internal set; }

    public double StrokeThickness { get; }

    public int QuantidadeSegmentos => _segmentos.Count / 2;

    public IReadOnlyList<DataPoint> Segmentos => _segmentos;

    // Desativa o tracker no clique esquerdo (evita varrer todas as arestas e exibir interpolação em wireframe).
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
        base.UpdateMaxMin();
        if (_segmentos.Count == 0)
            return;

        MinX = _minX;
        MaxX = _maxX;
        MinY = _minY;
        MaxY = _maxY;
    }

    public override void Render(IRenderContext rc)
    {
        if (_segmentos.Count == 0 || XAxis is null || YAxis is null)
            return;

        var eixoX = XAxis;
        var eixoY = YAxis;
        var xMin = eixoX.ClipMinimum;
        var xMax = eixoX.ClipMaximum;
        var yMin = eixoY.ClipMinimum;
        var yMax = eixoY.ClipMaximum;

        // Caminho rápido: malha totalmente fora da área visível.
        if (_maxX < xMin || _minX > xMax || _maxY < yMin || _minY > yMax)
            return;

        _bufferTela.Clear();
        _bufferTela.EnsureCapacity(Math.Min(_segmentos.Count, MaxPontosPorLote));

        var tudoVisivel = _minX >= xMin && _maxX <= xMax && _minY >= yMin && _maxY <= yMax;
        for (var i = 0; i < _segmentos.Count; i += 2)
        {
            var a = _segmentos[i];
            var b = _segmentos[i + 1];

            // Quando nem tudo está visível, descarta segmentos cuja caixa envolvente está fora da tela.
            if (!tudoVisivel &&
                ((a.X < xMin && b.X < xMin) || (a.X > xMax && b.X > xMax) ||
                 (a.Y < yMin && b.Y < yMin) || (a.Y > yMax && b.Y > yMax)))
                continue;

            _bufferTela.Add(new ScreenPoint(eixoX.Transform(a.X), eixoY.Transform(a.Y)));
            _bufferTela.Add(new ScreenPoint(eixoX.Transform(b.X), eixoY.Transform(b.Y)));

            if (_bufferTela.Count == MaxPontosPorLote)
                DesenharLote(rc);
        }

        if (_bufferTela.Count > 0)
            DesenharLote(rc);
    }

    public override void RenderLegend(IRenderContext rc, OxyRect legendBox)
    {
    }

    private void DesenharLote(IRenderContext rc)
    {
        rc.DrawLineSegments(_bufferTela, Color, StrokeThickness, EdgeRenderingMode, null, LineJoin.Bevel);
        _bufferTela.Clear();
    }
}
