using System.Globalization;
using System.IO;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;

namespace TopOptUI;

/// <summary>
///     Guarda os dados da malha lida de um arquivo .msh.
/// </summary>
/// <remarks>
///     Em C#, um <c>record</c> é uma classe simplificada usada apenas para guardar dados.
/// </remarks>
/// <param name="Nos">Dicionário que liga o id de cada nó à sua coordenada (x, y) no gráfico.</param>
/// <param name="Elementos">Lista em que cada item é um vetor com os ids dos nós de um triângulo ou quadrilátero.</param>
public sealed record MalhaMsh(Dictionary<int, DataPoint> Nos, List<int[]> Elementos);

/// <summary>
///     Lê arquivos de malha no formato Gmsh (.msh, versões 2.2 e 4.1 em texto) e monta o gráfico 2D no OxyPlot.
///     <para>
///         Fluxo geral: ler as linhas do arquivo -> validar <c>$MeshFormat</c> (versão e tipo texto) ->
///         ler <c>$Nodes</c> -> ler <c>$Elements</c> (apenas triângulos tipo 2 e quadriláteros tipo 3) ->
///         conferir se todos os nós existem -> transformar as arestas em uma <see cref="LineSeries" />.
///     </para>
///     <para>
///         Mini exemplo de arquivo .msh (versão 2.2, 1 triângulo):
///         <code>
///         $MeshFormat
///         2.2 0 8
///         $EndMeshFormat
///         $Nodes
///         3
///         1 0 0 0
///         2 1 0 0
///         3 0 1 0
///         $EndNodes
///         $Elements
///         1
///         1 2 2 0 1 1 2 3
///         $EndElements
///         </code>
///     </para>
/// </summary>
public static class MshParser
{
    /// <summary>
    ///     Abre um arquivo .msh, valida seu formato e devolve a malha lida ou uma mensagem de erro.
    /// </summary>
    /// <param name="caminho">Caminho completo do arquivo .msh no computador.</param>
    /// <returns>
    ///     Um <see cref="Result{T}" /> com a <see cref="MalhaMsh" /> em caso de sucesso, ou a descrição do erro.
    /// </returns>
    public static Result<MalhaMsh> Ler(string caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho))
            return Result<MalhaMsh>.Fail("Nenhum caminho de arquivo foi informado.");

        // Um único try/catch garante que qualquer falha de leitura ou arquivo malformado vire mensagem de erro
        // amigável na tela, sem fechar o programa.
        try
        {
            // "using var" fecha o arquivo automaticamente ao final do método, mesmo se houver erro.
            // StreamReader lê uma linha por vez em vez de carregar o arquivo inteiro na memória.
            using var leitor = new StreamReader(caminho);

            var arquivoVazio = true;
            var versao = "";
            var formatoEncontrado = false;
            var nos = new Dictionary<int, DataPoint>();
            var elementos = new List<int[]>();

            while (LerLinhaNaoVazia(leitor) is { } linha)
            {
                arquivoVazio = false;

                if (linha == "$MeshFormat")
                {
                    formatoEncontrado = true;
                    var linhaFormato = LerLinhaNaoVazia(leitor);
                    if (linhaFormato is null)
                        return Result<MalhaMsh>.Fail("Seção $MeshFormat incompleta.");

                    // null no Split indica qualquer espaço em branco (espaço, tabulação etc.).
                    var campos = linhaFormato.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (campos.Length < 3)
                        return Result<MalhaMsh>.Fail("Cabeçalho $MeshFormat inválido.");

                    versao = campos[0];
                    // CultureInfo.InvariantCulture garante ponto decimal mesmo no Windows em português.
                    var tipo = int.Parse(campos[1], CultureInfo.InvariantCulture);

                    if (tipo != 0)
                        return Result<MalhaMsh>.Fail(
                            "Formato binário não suportado. Exporte a malha em formato texto (ASCII).");

                    if (versao != "2.2" && versao != "4.1")
                        return Result<MalhaMsh>.Fail($"Versão '{versao}' não suportada. Use Gmsh 2.2 ou 4.1.");

                    var fimFormato = LerLinhaNaoVazia(leitor);
                    if (fimFormato != "$EndMeshFormat")
                        return Result<MalhaMsh>.Fail("Seção $MeshFormat incompleta (sem $EndMeshFormat).");
                }
                else if (linha == "$Nodes")
                {
                    if (!formatoEncontrado)
                        return Result<MalhaMsh>.Fail("A seção $MeshFormat deve aparecer antes de $Nodes.");

                    if (versao == "2.2")
                        LerNos2(leitor, nos);
                    else
                        LerNos4(leitor, nos);
                }
                else if (linha == "$Elements")
                {
                    if (!formatoEncontrado)
                        return Result<MalhaMsh>.Fail("A seção $MeshFormat deve aparecer antes de $Elements.");

                    if (versao == "2.2")
                        LerElementos2(leitor, elementos);
                    else
                        LerElementos4(leitor, elementos);
                }
                else if (linha.StartsWith('$') && !linha.StartsWith("$End", StringComparison.Ordinal))
                {
                    // Seções que este leitor não usa (ex.: $PhysicalNames, $Entities) são puladas até o $End correspondente.
                    var fimSecao = "$End" + linha.Substring(1);
                    string? linhaSecao;
                    do
                    {
                        linhaSecao = LerLinhaNaoVazia(leitor);
                    } while (linhaSecao is not null && linhaSecao != fimSecao);

                    if (linhaSecao is null)
                        return Result<MalhaMsh>.Fail($"Seção {linha} cortada no meio (sem {fimSecao}).");
                }
                else
                {
                    if (!formatoEncontrado)
                        return Result<MalhaMsh>.Fail("Arquivo inválido: seção $MeshFormat não encontrada.");

                    return Result<MalhaMsh>.Fail("Arquivo .msh com estrutura inválida fora de seção.");
                }
            }

            if (arquivoVazio)
                return Result<MalhaMsh>.Fail("O arquivo .msh está vazio.");

            if (!formatoEncontrado)
                return Result<MalhaMsh>.Fail("Seção $MeshFormat não encontrada no arquivo.");

            if (nos.Count == 0)
                return Result<MalhaMsh>.Fail("A malha não possui nós.");

            if (elementos.Count == 0)
                return Result<MalhaMsh>.Fail(
                    "A malha não possui elementos de triângulo (tipo 2) ou quadrilátero (tipo 3).");

            // Garante que nenhum elemento tente desenhar um nó que não foi declarado em $Nodes.
            for (var e = 0; e < elementos.Count; e++)
            {
                var nosElemento = elementos[e];
                for (var n = 0; n < nosElemento.Length; n++)
                {
                    if (!nos.ContainsKey(nosElemento[n]))
                        return Result<MalhaMsh>.Fail(
                            $"Elemento referencia o nó {nosElemento[n]}, que não existe na seção $Nodes.");
                }
            }

            return Result<MalhaMsh>.Ok(new MalhaMsh(nos, elementos));
        }
        catch (IOException ex)
        {
            return Result<MalhaMsh>.Fail($"Erro ao ler o arquivo: {ex.Message}");
        }
        catch (UnauthorizedAccessException)
        {
            return Result<MalhaMsh>.Fail("Sem permissão para acessar o arquivo selecionado.");
        }
        catch (FormatException ex)
        {
            return Result<MalhaMsh>.Fail($"Formato inválido no arquivo .msh: {ex.Message}");
        }
        catch (OverflowException)
        {
            return Result<MalhaMsh>.Fail("O arquivo .msh contém um número grande demais para ser processado.");
        }
        catch (IndexOutOfRangeException)
        {
            return Result<MalhaMsh>.Fail("Arquivo .msh incompleto ou com linha faltando campos.");
        }
        catch (ArgumentOutOfRangeException)
        {
            return Result<MalhaMsh>.Fail("Arquivo .msh cortado no meio antes do fim da seção.");
        }
        catch (ArgumentException ex)
        {
            return Result<MalhaMsh>.Fail($"Dados inválidos no arquivo .msh: {ex.Message}");
        }
    }

    /// <summary>
    ///     Transforma a malha lida em um modelo gráfico 2D do OxyPlot desenhando cada aresta apenas uma vez.
    /// </summary>
    /// <param name="malha">Malha validada contendo nós e elementos.</param>
    /// <param name="titulo">Nome do arquivo exibido no título do gráfico.</param>
    /// <returns>Instância de <see cref="PlotModel" /> pronta para ser exibida no <c>PlotView</c>.</returns>
    public static PlotModel CriarModelo(MalhaMsh malha, string titulo)
    {
        ArgumentNullException.ThrowIfNull(malha);

        // Tupla (int, int) guarda pares de ids de nós; HashSet evita guardar a mesma aresta duas vezes.
        var arestas = new HashSet<(int, int)>();

        for (var e = 0; e < malha.Elementos.Count; e++)
        {
            var elemento = malha.Elementos[e];
            var qtdNos = elemento.Length;

            for (var i = 0; i < qtdNos; i++)
            {
                var a = elemento[i];
                // O operador % (resto da divisão) faz o último nó do elemento ligar de volta ao índice 0.
                var b = elemento[(i + 1) % qtdNos];

                // Normaliza para (menor, maior) para que a aresta A-B e a B-A sejam tratadas como a mesma.
                var aresta = a < b ? (a, b) : (b, a);
                arestas.Add(aresta);
            }
        }

        var serie = new LineSeries
        {
            Color = OxyColors.SteelBlue,
            StrokeThickness = 1.5
        };

        // Reserva o espaço exato na lista (3 pontos por aresta) para evitar realocações repetidas na memória.
        serie.Points.Capacity = arestas.Count * 3;

        foreach (var (a, b) in arestas)
        {
            serie.Points.Add(malha.Nos[a]);
            serie.Points.Add(malha.Nos[b]);
            // DataPoint.Undefined interrompe a linha para não conectar o fim de uma aresta ao início da próxima.
            serie.Points.Add(DataPoint.Undefined);
        }

        var modelo = new PlotModel
        {
            Title = $"{titulo} ({malha.Nos.Count} nós, {malha.Elementos.Count} elementos)",
            // Cartesian mantém a mesma escala visual nos eixos x e y para não distorcer a peça.
            PlotType = PlotType.Cartesian
        };

        modelo.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Bottom,
            Title = "x",
            MinimumPadding = 0.05,
            MaximumPadding = 0.05
        });

        modelo.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Left,
            Title = "y",
            MinimumPadding = 0.05,
            MaximumPadding = 0.05
        });

        modelo.Series.Add(serie);
        return modelo;
    }

    /// <summary>
    ///     Lê a próxima linha não vazia do arquivo, já sem espaços nas pontas, ou devolve <c>null</c> no fim do arquivo.
    /// </summary>
    private static string? LerLinhaNaoVazia(StreamReader leitor)
    {
        while (leitor.ReadLine() is { } linhaBruta)
        {
            var linha = linhaBruta.Trim();
            if (linha.Length > 0)
                return linha;
        }

        return null;
    }

    /// <summary>
    ///     Devolve a próxima linha não vazia sem espaços nas pontas, ou lança <see cref="FormatException" /> se o arquivo acabar.
    /// </summary>
    private static string Proxima(StreamReader leitor)
    {
        return LerLinhaNaoVazia(leitor)
               ?? throw new FormatException("Arquivo .msh cortado no meio antes do fim da seção.");
    }

    /// <summary>
    ///     Lê os nós da seção <c>$Nodes</c> no formato Gmsh 2.2 (um nó por linha: id x y z).
    /// </summary>
    private static void LerNos2(StreamReader leitor, Dictionary<int, DataPoint> nos)
    {
        var qtdNos = int.Parse(Proxima(leitor), CultureInfo.InvariantCulture);
        if (qtdNos < 0)
            throw new FormatException("Quantidade de nós negativa na seção $Nodes.");

        for (var n = 0; n < qtdNos; n++)
        {
            var campos = Proxima(leitor).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (campos.Length < 4)
                throw new FormatException("Linha de nó inválida na versão 2.2.");

            var id = int.Parse(campos[0], CultureInfo.InvariantCulture);
            var x = double.Parse(campos[1], CultureInfo.InvariantCulture);
            var y = double.Parse(campos[2], CultureInfo.InvariantCulture);
            // A coordenada z (campos[3]) é ignorada porque a visualização é 2D.

            if (!double.IsFinite(x) || !double.IsFinite(y))
                throw new FormatException("Coordenada numérica inválida em $Nodes.");

            nos.Add(id, new DataPoint(x, y));
        }

        if (Proxima(leitor) != "$EndNodes")
            throw new FormatException("Seção $Nodes não termina com $EndNodes.");
    }

    /// <summary>
    ///     Lê os elementos da seção <c>$Elements</c> no formato Gmsh 2.2, mantendo apenas triângulos e quadriláteros.
    /// </summary>
    private static void LerElementos2(StreamReader leitor, List<int[]> elementos)
    {
        var qtdElementos = int.Parse(Proxima(leitor), CultureInfo.InvariantCulture);
        if (qtdElementos < 0)
            throw new FormatException("Quantidade de elementos negativa na seção $Elements.");

        for (var e = 0; e < qtdElementos; e++)
        {
            var campos = Proxima(leitor).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (campos.Length < 3)
                throw new FormatException("Linha de elemento inválida na versão 2.2.");

            var tipo = int.Parse(campos[1], CultureInfo.InvariantCulture);
            var qtdTags = int.Parse(campos[2], CultureInfo.InvariantCulture);
            if (qtdTags < 0)
                throw new FormatException("Quantidade de tags negativa em elemento.");

            // Os ids dos nós começam logo após id (0), tipo (1), qtdTags (2) e todas as tags.
            var inicioNos = 3 + qtdTags;
            if (tipo == 2 || tipo == 3)
            {
                var qtdNosElemento = tipo == 2 ? 3 : 4;
                if (campos.Length < inicioNos + qtdNosElemento)
                    throw new FormatException("Elemento sem todos os nós esperados.");

                var nosElemento = new int[qtdNosElemento];
                for (var k = 0; k < qtdNosElemento; k++)
                    nosElemento[k] = int.Parse(campos[inicioNos + k], CultureInfo.InvariantCulture);

                elementos.Add(nosElemento);
            }
        }

        if (Proxima(leitor) != "$EndElements")
            throw new FormatException("Seção $Elements não termina com $EndElements.");
    }

    /// <summary>
    ///     Lê os nós da seção <c>$Nodes</c> no formato Gmsh 4.1 (agrupados em blocos).
    /// </summary>
    private static void LerNos4(StreamReader leitor, Dictionary<int, DataPoint> nos)
    {
        var cabecalho = Proxima(leitor).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (cabecalho.Length < 4)
            throw new FormatException("Cabeçalho $Nodes inválido na versão 4.1.");

        var qtdBlocos = int.Parse(cabecalho[0], CultureInfo.InvariantCulture);
        if (qtdBlocos < 0)
            throw new FormatException("Quantidade de blocos negativa na seção $Nodes.");

        for (var b = 0; b < qtdBlocos; b++)
        {
            var bloco = Proxima(leitor).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (bloco.Length < 4)
                throw new FormatException("Cabeçalho de bloco inválido em $Nodes (4.1).");

            var qtdNoBloco = int.Parse(bloco[3], CultureInfo.InvariantCulture);
            if (qtdNoBloco < 0)
                throw new FormatException("Quantidade de nós negativa em bloco.");

            // Na versão 4.1, todos os ids do bloco aparecem primeiro e só depois vêm as coordenadas.
            // List<int> cresce sob demanda para evitar reservar memória gigante caso qtdNoBloco esteja corrompido.
            var ids = new List<int>();
            for (var n = 0; n < qtdNoBloco; n++)
                ids.Add(int.Parse(Proxima(leitor), CultureInfo.InvariantCulture));

            for (var n = 0; n < qtdNoBloco; n++)
            {
                var coords = Proxima(leitor).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (coords.Length < 3)
                    throw new FormatException("Linha de coordenadas inválida em $Nodes (4.1).");

                var x = double.Parse(coords[0], CultureInfo.InvariantCulture);
                var y = double.Parse(coords[1], CultureInfo.InvariantCulture);
                // A coordenada z (coords[2]) é ignorada porque a visualização é 2D.

                if (!double.IsFinite(x) || !double.IsFinite(y))
                    throw new FormatException("Coordenada numérica inválida em $Nodes (4.1).");

                nos.Add(ids[n], new DataPoint(x, y));
            }
        }

        if (Proxima(leitor) != "$EndNodes")
            throw new FormatException("Seção $Nodes não termina com $EndNodes.");
    }

    /// <summary>
    ///     Lê os elementos da seção <c>$Elements</c> no formato Gmsh 4.1 (blocos cujo tipo vem no cabeçalho).
    /// </summary>
    private static void LerElementos4(StreamReader leitor, List<int[]> elementos)
    {
        var cabecalho = Proxima(leitor).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (cabecalho.Length < 4)
            throw new FormatException("Cabeçalho $Elements inválido na versão 4.1.");

        var qtdBlocos = int.Parse(cabecalho[0], CultureInfo.InvariantCulture);
        if (qtdBlocos < 0)
            throw new FormatException("Quantidade de blocos negativa na seção $Elements.");

        for (var b = 0; b < qtdBlocos; b++)
        {
            var bloco = Proxima(leitor).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (bloco.Length < 4)
                throw new FormatException("Cabeçalho de bloco inválido em $Elements (4.1).");

            var tipo = int.Parse(bloco[2], CultureInfo.InvariantCulture);
            var qtdNoBloco = int.Parse(bloco[3], CultureInfo.InvariantCulture);
            if (qtdNoBloco < 0)
                throw new FormatException("Quantidade de elementos negativa em bloco.");

            for (var e = 0; e < qtdNoBloco; e++)
            {
                var linhaElemento = Proxima(leitor);
                if (tipo == 2 || tipo == 3)
                {
                    var campos = linhaElemento.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    var qtdNosElemento = tipo == 2 ? 3 : 4;

                    // Na 4.1, campos[0] é o id do elemento e os nós vêm logo em seguida.
                    if (campos.Length < 1 + qtdNosElemento)
                        throw new FormatException("Elemento sem todos os nós esperados (4.1).");

                    var nosElemento = new int[qtdNosElemento];
                    for (var k = 0; k < qtdNosElemento; k++)
                        nosElemento[k] = int.Parse(campos[1 + k], CultureInfo.InvariantCulture);

                    elementos.Add(nosElemento);
                }
            }
        }

        if (Proxima(leitor) != "$EndElements")
            throw new FormatException("Seção $Elements não termina com $EndElements.");
    }
}
