using System.IO;
using System.Text;
using Xunit;

namespace TopOptUI.Tests;

public sealed class MshParserTests : IDisposable
{
    private readonly string _pastaTemp;

    public MshParserTests()
    {
        _pastaTemp = Path.Combine(Path.GetTempPath(), $"TopOptUI_MshTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_pastaTemp);
    }

    public void Dispose()
    {
        if (Directory.Exists(_pastaTemp))
            Directory.Delete(_pastaTemp, recursive: true);
    }

    [Fact]
    public void Ler_ExemploTriangulosV22_CarregaNosEIgnoraLinhas1D()
    {
        var caminho = CaminhoExemplo("triangulos_v22.msh");

        var resultado = MshParser.Ler(caminho);

        Assert.True(resultado.Success, resultado.Error);
        Assert.NotNull(resultado.Value);
        Assert.Equal(4, resultado.Value.Nos.Count);
        Assert.Equal(2, resultado.Value.Elementos.Count);
        Assert.All(resultado.Value.Elementos, elem => Assert.Equal(3, elem.Length));
    }

    [Fact]
    public void Ler_ExemploQuadrilaterosV41_CarregaBlocosEElementos2D()
    {
        var caminho = CaminhoExemplo("quadrilateros_v41.msh");

        var resultado = MshParser.Ler(caminho);

        Assert.True(resultado.Success, resultado.Error);
        Assert.NotNull(resultado.Value);
        Assert.Equal(6, resultado.Value.Nos.Count);
        Assert.Equal(2, resultado.Value.Elementos.Count);
        Assert.All(resultado.Value.Elementos, elem => Assert.Equal(4, elem.Length));
    }

    [Fact]
    public void Ler_V41ComCoordenadasParametricasESecaoExtra_ProcessaComSucesso()
    {
        var conteudo = """
                       $MeshFormat
                       4.1 0 8
                       $EndMeshFormat
                       $PhysicalNames
                       1
                       2 1 "Dominio"
                       $EndPhysicalNames
                       $Nodes
                       1 3 1 3
                       2 1 1 3
                       1
                       2
                       3
                       0 0 0 0.1 0.2
                       1 0 0 0.3 0.4
                       0 1 0 0.5 0.6
                       $EndNodes
                       $Elements
                       1 1 1 1
                       2 1 2 1
                       1 1 2 3
                       $EndElements
                       """;

        var resultado = MshParser.Ler(CriarArquivo("parametrico.msh", conteudo));

        Assert.True(resultado.Success, resultado.Error);
        Assert.Equal(3, resultado.Value!.Nos.Count);
        Assert.Single(resultado.Value.Elementos);
    }

    [Fact]
    public void Ler_EntradasInvalidasDeCaminho_RetornaFalhaSemExcecao()
    {
        Assert.False(MshParser.Ler(null).Success);
        Assert.False(MshParser.Ler("   ").Success);
        Assert.False(MshParser.Ler(_pastaTemp).Success);
        Assert.False(MshParser.Ler(Path.Combine(_pastaTemp, "inexistente.msh")).Success);
    }

    [Theory]
    [InlineData("", "vazio")]
    [InlineData("$MeshFormat\n4.1 1 8\n$EndMeshFormat", "binário")]
    [InlineData("$MeshFormat\n3.0 0 8\n$EndMeshFormat", "Versão")]
    [InlineData("$MeshFormat\n2.2 0 8\n$EndMeshFormat\n$Nodes\n2\n1 0 0 0\n1 1 0 0\n$EndNodes", "duplicado")]
    [InlineData("$MeshFormat\n2.2 0 8\n$EndMeshFormat\n$Nodes\n3\n1 0 0 0\n2 1 0 0\n3 0 1 0\n$EndNodes\n$Elements\n1\n1 2 0 1 2 1\n$EndElements", "repetido")]
    [InlineData("$MeshFormat\n2.2 0 8\n$EndMeshFormat\n$Nodes\n2\n1 0 0 0\n2 1 0 0\n$EndNodes\n$Elements\n1\n1 2 0 1 2 99\n$EndElements", "nó 99")]
    [InlineData("$MeshFormat\n2.2 0 8\n$EndMeshFormat\n$Nodes\n2000000000\n1 0 0 0", "cortado")]
    [InlineData("$MeshFormat\n2.2 0 8\n$EndMeshFormat\n$Nodes\n1\n1 1,5 0 0\n$EndNodes", "Linha 6:")]
    public void Ler_ArquivosMalformados_RetornaErroEsperado(string conteudo, string trechoEsperado)
    {
        var resultado = MshParser.Ler(CriarArquivo("invalido.msh", conteudo));

        Assert.False(resultado.Success);
        Assert.Contains(trechoEsperado, resultado.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CriarModelo_DoisQuadrilaterosAdjacentes_DeduplicaArestaCompartilhada()
    {
        var resultado = MshParser.Ler(CaminhoExemplo("quadrilateros_v41.msh"));
        Assert.True(resultado.Success);

        var modelo = MshParser.CriarModelo(resultado.Value!, "quadrilateros_v41.msh");

        var serie = Assert.Single(modelo.Series);
        var malhaSerie = Assert.IsType<MalhaSegmentSeries>(serie);
        // 2 quadriláteros adjacentes possuem 7 arestas únicas = 14 pontos de extremidade.
        Assert.Equal(14, malhaSerie.Segmentos.Count);
        Assert.Equal(2, modelo.Axes.Count);
    }

    [Fact]
    public void CriarModelo_ComElementoNuloNaLista_IgnoraSemNullReferenceException()
    {
        var nos = new Dictionary<int, OxyPlot.DataPoint>
        {
            [1] = new(0, 0),
            [2] = new(1, 0),
            [3] = new(0, 1)
        };
        List<int[]> elementos = [null!, [1, 2, 3]];

        var modelo = MshParser.CriarModelo(new MalhaMsh(nos, elementos), "teste.msh");

        var serie = Assert.IsType<MalhaSegmentSeries>(Assert.Single(modelo.Series));
        Assert.Equal(6, serie.Segmentos.Count);
    }

    private string CriarArquivo(string nome, string conteudo)
    {
        var caminho = Path.Combine(_pastaTemp, nome);
        File.WriteAllText(caminho, conteudo, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return caminho;
    }

    private static string CaminhoExemplo(string nome)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "TopOptMEF.slnx")))
            dir = dir.Parent;

        var raiz = dir?.FullName ?? throw new DirectoryNotFoundException("Raiz da solução TopOptMEF não encontrada.");
        return Path.Combine(raiz, "TopOptUI", "Exemplos", nome);
    }
}
