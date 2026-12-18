using OxyPlot;
using Xunit;

namespace TopOptUI.Tests;

public sealed class MeshSessionTests
{
    [Fact]
    public void EstadoInicial_SemMalhaNemArquivo_DesabilitaLimpezaEDesfazer()
    {
        var sessao = new MeshSession();

        Assert.False(sessao.TemGrafico);
        Assert.True(sessao.ParametrosHabilitados);
        Assert.True(sessao.ArquivoHabilitado);
        Assert.False(sessao.PodeRemoverArquivo);
        Assert.False(sessao.PodeLimparParametros);
        Assert.False(sessao.PodeLimparArquivo);
        Assert.False(sessao.PodeExibirNos);
        Assert.False(sessao.PodeDesfazer);
    }

    [Fact]
    public void MalhaMsh_BloqueiaParametrosELiberaAposLimpar()
    {
        var sessao = new MeshSession();
        var nos = new Dictionary<int, DataPoint>
        {
            [1] = new(0, 0),
            [2] = new(1, 0),
            [3] = new(0, 1)
        };
        var malha = new MalhaMsh(nos, [[1, 2, 3]]);
        var modelo = MshParser.CriarModelo(malha, "tri.msh");
        var serieNos = MalhaNodeSeries.CriarDeMalhaMsh(nos);

        sessao.SelecionarArquivo(new FileMetadata("C:/tri.msh", "tri.msh", ".msh", "100 B"));
        sessao.AplicarMalhaMsh("tri.msh", 3, 1, modelo, serieNos);

        Assert.Equal(OrigemMalha.ArquivoMsh, sessao.Origem);
        Assert.False(sessao.ParametrosHabilitados);
        Assert.False(sessao.PodeLimparParametros);
        Assert.True(sessao.PodeLimparArquivo);

        Assert.True(sessao.TentarLimparMalhaArquivo());
        Assert.False(sessao.TemGrafico);
        Assert.True(sessao.ParametrosHabilitados);
        Assert.True(sessao.PodeDesfazer);

        Assert.True(sessao.TentarDesfazer(out var modeloSubstituido));
        Assert.True(modeloSubstituido);
        Assert.Equal(OrigemMalha.ArquivoMsh, sessao.Origem);
        Assert.NotNull(sessao.ArquivoSelecionado);
    }

    [Fact]
    public void EstaProcessando_BloqueiaMutacoesConcorrentes()
    {
        var sessao = new MeshSession();
        var config = new MeshConfig(4, 2, 2.0, 1.0);
        sessao.SelecionarArquivo(new FileMetadata("C:/p.json", "p.json", ".json", "42 B"));
        sessao.AplicarMalhaArquivoParametros("p.json", config, MeshHelper.CriarModeloMalha(config));

        sessao.ProcessandoArquivo = true;

        Assert.False(sessao.ParametrosHabilitados);
        Assert.False(sessao.ArquivoHabilitado);
        Assert.False(sessao.PodeRemoverArquivo);
        Assert.False(sessao.TentarRemoverArquivo());
        Assert.False(sessao.TentarLimparMalhaParametros());
        Assert.False(sessao.TentarLimparMalhaArquivo());
    }

    [Fact]
    public void DefinirExibicaoNos_MaterializaSerieSobDemandaELimpaSelecaoAoDesativar()
    {
        var sessao = new MeshSession();
        var config = new MeshConfig(2, 2, 2.0, 2.0);
        sessao.AplicarMalhaParametrica(config, MeshHelper.CriarModeloMalha(config));
        Assert.Null(sessao.SerieNosAtual);

        Assert.True(sessao.DefinirExibicaoNos(true));
        Assert.NotNull(sessao.SerieNosAtual);
        Assert.True(sessao.SerieNosAtual.IsVisible);

        Assert.True(sessao.DefinirNoSelecionado(new NoSelecionado(0, 1, 0, 0)));
        Assert.NotNull(sessao.NoSelecionado);

        Assert.True(sessao.DefinirExibicaoNos(false));
        Assert.Null(sessao.NoSelecionado);
        Assert.False(sessao.SerieNosAtual.IsVisible);
    }
}
