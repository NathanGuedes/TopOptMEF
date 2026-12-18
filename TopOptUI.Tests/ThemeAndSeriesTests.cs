using System.IO;
using OxyPlot;
using TopOptUI.Themes;
using Xunit;

namespace TopOptUI.Tests;

public sealed class ThemeAndSeriesTests : IDisposable
{
    private readonly string _pastaTemp;

    public ThemeAndSeriesTests()
    {
        _pastaTemp = Path.Combine(Path.GetTempPath(), $"TopOptUI_ThemeTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_pastaTemp);
    }

    public void Dispose()
    {
        if (Directory.Exists(_pastaTemp))
            Directory.Delete(_pastaTemp, recursive: true);
    }

    [Theory]
    [InlineData(AppTheme.Light, true, false)]
    [InlineData(AppTheme.Light, false, false)]
    [InlineData(AppTheme.Dark, false, true)]
    [InlineData(AppTheme.Dark, true, true)]
    [InlineData(AppTheme.System, true, true)]
    [InlineData(AppTheme.System, false, false)]
    public void ResolveIsDark_CombinaEscolhaEPreferenciaDoSistema(AppTheme tema, bool sistemaEscuro, bool esperado)
    {
        Assert.Equal(esperado, ThemeService.ResolveIsDark(tema, sistemaEscuro));
    }

    [Fact]
    public void SaveELoadSavedTheme_PersisteEValidaValoresEstritos()
    {
        var arquivo = Path.Combine(_pastaTemp, "settings.json");
        Assert.Equal(AppTheme.System, ThemeService.LoadSavedTheme(arquivo));

        ThemeService.SaveTheme(AppTheme.Dark, arquivo);
        Assert.Equal(AppTheme.Dark, ThemeService.LoadSavedTheme(arquivo));

        ThemeService.SaveTheme(AppTheme.Light, arquivo);
        Assert.Equal(AppTheme.Light, ThemeService.LoadSavedTheme(arquivo));

        File.WriteAllText(arquivo, """{ "theme": "Invalido" }""");
        Assert.Equal(AppTheme.System, ThemeService.LoadSavedTheme(arquivo));

        File.WriteAllText(arquivo, "{ json quebrado");
        Assert.Equal(AppTheme.System, ThemeService.LoadSavedTheme(arquivo));
    }

    [Fact]
    public void MalhaSegmentSeries_QuantidadeImparDePontos_LancaArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new MalhaSegmentSeries([new DataPoint(0, 0)], OxyColors.Automatic, 1.0));
    }

    [Fact]
    public void MalhaNodeSeries_CriarDeGrade_GeraQuantidadeCorretaEValidaIndiceSelecionado()
    {
        var serie = MalhaNodeSeries.CriarDeGrade(new MeshConfig(4, 2, 2.0, 1.0));

        Assert.Equal(15, serie.QuantidadeNos);
        Assert.False(serie.IsVisible);

        serie.IndiceSelecionado = 14;
        Assert.Equal(14, serie.IndiceSelecionado);
        Assert.Throws<ArgumentOutOfRangeException>(() => serie.IndiceSelecionado = 15);
        Assert.Throws<ArgumentOutOfRangeException>(() => serie.IndiceSelecionado = -1);
    }
}
