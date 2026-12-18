using System.IO;
using System.Text;
using Xunit;

namespace TopOptUI.Tests;

public sealed class MeshHelperTests : IDisposable
{
    private readonly string _pastaTemp;

    public MeshHelperTests()
    {
        _pastaTemp = Path.Combine(Path.GetTempPath(), $"TopOptUI_MeshTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_pastaTemp);
    }

    public void Dispose()
    {
        if (Directory.Exists(_pastaTemp))
            Directory.Delete(_pastaTemp, recursive: true);
    }

    [Theory]
    [InlineData("30", "10", "3,0", "1,0", 30, 10, 3.0, 1.0)]
    [InlineData(" 500 ", " 1 ", "2.5", "0,25", 500, 1, 2.5, 0.25)]
    public void ValidarParametros_EntradasValidas_RetornaConfig(string nelx, string nely, string lx, string ly,
        int espNelx, int espNely, double espLx, double espLy)
    {
        var resultado = MeshHelper.ValidarParametros(nelx, nely, lx, ly);

        Assert.True(resultado.Success, resultado.Error);
        Assert.Equal(new MeshConfig(espNelx, espNely, espLx, espLy), resultado.Value);
    }

    [Theory]
    [InlineData("0", "10", "3", "1")]
    [InlineData("501", "10", "3", "1")]
    [InlineData("30", "-1", "3", "1")]
    [InlineData("30", "10", "0", "1")]
    [InlineData("30", "10", "-3", "1")]
    [InlineData("30", "10", "NaN", "1")]
    [InlineData("30", "10", "Infinity", "1")]
    [InlineData("abc", "10", "3", "1")]
    public void ValidarParametros_EntradasInvalidas_RetornaFalha(string nelx, string nely, string lx, string ly)
    {
        var resultado = MeshHelper.ValidarParametros(nelx, nely, lx, ly);
        Assert.False(resultado.Success);
        Assert.False(string.IsNullOrWhiteSpace(resultado.Error));
    }

    [Theory]
    [InlineData("""{ "nelx": 60, "nely": 20, "lx": 3.5, "ly": 1.25 }""")]
    [InlineData("""
                {
                  // Comentário em JSON e vírgula final
                  "nelx": 60,
                  "nely": 20,
                  "lx": 3.5,
                  "ly": 1.25,
                }
                """)]
    [InlineData("# comentario\nnelx=60 # elementos X\nnely=20 // elementos Y\nlx=3,5\nly=1,25")]
    [InlineData("nelx: 60; nely: 20; lx: 3.5; ly: 1.25")]
    [InlineData("60 20 3.5 1.25 # dominio")]
    [InlineData("60; 20; 3,5; 1,25")]
    public void LerParametrosArquivo_FormatosSuportados_ExtraiConfigCorreta(string conteudo)
    {
        var caminho = Path.Combine(_pastaTemp, "params.txt");
        File.WriteAllText(caminho, conteudo, Encoding.UTF8);

        var resultado = MeshHelper.LerParametrosArquivo(caminho);

        Assert.True(resultado.Success, resultado.Error);
        Assert.Equal(new MeshConfig(60, 20, 3.5, 1.25), resultado.Value);
    }

    [Fact]
    public void LerParametrosArquivo_Utf16ComBom_DecodificaComSucesso()
    {
        var caminho = Path.Combine(_pastaTemp, "utf16.txt");
        File.WriteAllText(caminho, "nelx=12\nnely=6\nlx=2,0\nly=1,0", Encoding.Unicode);

        var resultado = MeshHelper.LerParametrosArquivo(caminho);

        Assert.True(resultado.Success, resultado.Error);
        Assert.Equal(new MeshConfig(12, 6, 2.0, 1.0), resultado.Value);
    }

    [Fact]
    public void LerParametrosArquivo_ArquivoBinarioComByteZero_RejeitaFormato()
    {
        var caminho = Path.Combine(_pastaTemp, "binario.dat");
        File.WriteAllBytes(caminho, [0x50, 0x4B, 0x03, 0x04, 0x00, 0x10]);

        var resultado = MeshHelper.LerParametrosArquivo(caminho);

        Assert.False(resultado.Success);
        Assert.Contains("binário", resultado.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LerParametrosArquivo_JsonMalformado_RetornaErroEspecificoDeSintaxeJson()
    {
        var caminho = Path.Combine(_pastaTemp, "quebrado.json");
        File.WriteAllText(caminho, """{ "nelx": 60, "nely": 20, "lx": 3.0, "ly": }""", Encoding.UTF8);

        var resultado = MeshHelper.LerParametrosArquivo(caminho);

        Assert.False(resultado.Success);
        Assert.Contains("JSON", resultado.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CriarModeloMalha_ConfigValida_GeraQuatroSeriesCartesianaSemTrackerNoClique()
    {
        var modelo = MeshHelper.CriarModeloMalha(new MeshConfig(10, 5, 2.0, 1.0));
        ((OxyPlot.IPlotModel)modelo).Update(true);

        Assert.Equal(4, modelo.Series.Count);
        Assert.Equal(2, modelo.Axes.Count);
        Assert.DoesNotContain(modelo.Series, s => s.GetType() == typeof(OxyPlot.Series.LineSeries));
        Assert.All(modelo.Series,
            serie => Assert.Null(serie.GetNearestPoint(new OxyPlot.ScreenPoint(0, 0), interpolate: true)));
    }
}
