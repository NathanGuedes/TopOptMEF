using System.Globalization;
using System.IO;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;

namespace TopOptUI;

// "record" é uma classe simplificada só para guardar dados (como dataclass/struct).
// Dictionary equivale a um dict (Python) ou Map (Java/JS); List é uma lista dinâmica.
public sealed record MalhaMsh(Dictionary<int, DataPoint> Nos, List<int[]> Elementos);

public static class MshParser
{
    private const int TipoTriangulo = 2;
    private const int TipoQuadrilatero = 3;

    // Recebe o caminho de um arquivo .msh (versão 2.2 ou 4.1 em texto).
    // Devolve Result.Ok com a malha, ou Result.Fail com mensagem em PT-BR (nunca lança exceção).
    public static Result<MalhaMsh> Ler(string caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho))
            return Result<MalhaMsh>.Fail("Nenhum caminho de arquivo foi informado.");

        // Converte qualquer falha de leitura ou formato em Result.Fail para a tela exibir o erro.
        try
        {
            // "using var" fecha o arquivo ao fim do bloco, mesmo se der erro (equivale a try/finally ou "with").
            using var leitor = new StreamReader(caminho);
            return Result<MalhaMsh>.Ok(LerMalha(leitor));
        }
        catch (InvalidDataException erro)
        {
            return Result<MalhaMsh>.Fail(erro.Message);
        }
        catch (FormatException)
        {
            return Result<MalhaMsh>.Fail("O arquivo .msh contém um número em formato inválido.");
        }
        catch (OverflowException)
        {
            return Result<MalhaMsh>.Fail("O arquivo .msh contém um número grande demais para ser processado.");
        }
        catch (IOException erro)
        {
            return Result<MalhaMsh>.Fail($"Erro ao ler o arquivo: {erro.Message}");
        }
        catch (UnauthorizedAccessException)
        {
            return Result<MalhaMsh>.Fail("Sem permissão para acessar o arquivo selecionado.");
        }
        catch (ArgumentException)
        {
            return Result<MalhaMsh>.Fail("Caminho de arquivo inválido.");
        }
    }

    // Recebe a malha já validada e o título do gráfico; devolve o PlotModel pronto para o OxyPlot.
    // Lança ArgumentNullException se "malha" for nulo.
    public static PlotModel CriarModelo(MalhaMsh malha, string titulo)
    {
        ArgumentNullException.ThrowIfNull(malha);

        // Coleta cada aresta uma única vez.
        // HashSet é um conjunto sem repetição; (int, int) é uma tupla (par de inteiros).
        var arestas = new HashSet<(int, int)>();
        foreach (var elemento in malha.Elementos)
            for (var indice = 0; indice < elemento.Length; indice++)
            {
                var noA = elemento[indice];
                // O operador % (resto da divisão) liga o último nó de volta ao primeiro, fechando o contorno.
                var noB = elemento[(indice + 1) % elemento.Length];
                arestas.Add(noA < noB ? (noA, noB) : (noB, noA));
            }

        // Monta a série com cada aresta seguida de DataPoint.Undefined para não ligar uma aresta na próxima.
        var serie = new LineSeries
        {
            Color = OxyColors.SteelBlue,
            StrokeThickness = 1,
            EdgeRenderingMode = EdgeRenderingMode.PreferGeometricAccuracy,
            Points =
            {
                Capacity = arestas.Count * 3
            }
        };
        foreach (var (noA, noB) in arestas)
        {
            serie.Points.Add(malha.Nos[noA]);
            serie.Points.Add(malha.Nos[noB]);
            serie.Points.Add(DataPoint.Undefined);
        }

        // Cria o modelo cartesiano (proporção 1:1) com eixos X e Y com 5% de folga nas bordas.
        var modelo = new PlotModel
        {
            Title = $"{titulo} ({malha.Nos.Count} nós, {malha.Elementos.Count} elementos)",
            PlotType = PlotType.Cartesian
        };
        modelo.Axes.Add(new LinearAxis
            { Position = AxisPosition.Bottom, Title = "x", MinimumPadding = 0.05, MaximumPadding = 0.05 });
        modelo.Axes.Add(new LinearAxis
            { Position = AxisPosition.Left, Title = "y", MinimumPadding = 0.05, MaximumPadding = 0.05 });
        modelo.Series.Add(serie);
        return modelo;
    }

    // Lê todas as seções do StreamReader em fluxo e devolve a malha pronta.
    // Falha com InvalidDataException se faltar formato, nós, elementos ou referência válida.
    private static MalhaMsh LerMalha(StreamReader leitor)
    {
        // "string?" significa que a variável pode ser null; "is null" equivale a "== null".
        var linha = LerLinha(leitor);
        if (linha is null)
            throw new InvalidDataException("O arquivo .msh está vazio.");

        string? versao = null;
        var nos = new Dictionary<int, DataPoint>();
        var elementos = new List<int[]>();

        // Percorre cada seção até o fim do arquivo ("is not null" equivale a "!= null").
        while (linha is not null)
        {
            switch (linha)
            {
                case "$MeshFormat":
                    versao = LerFormato(leitor);
                    break;
                case "$Nodes":
                case "$Elements":
                {
                    if (versao is null)
                        throw new InvalidDataException("A seção $MeshFormat deve aparecer antes de $Nodes e $Elements.");

                    if (linha == "$Nodes")
                        LerNos(leitor, versao, nos);
                    else
                        LerElementos(leitor, versao, elementos);
                    break;
                }
                default:
                {
                    if (linha.StartsWith('$') && !linha.StartsWith("$End", StringComparison.Ordinal))
                    {
                        PularSecao(leitor, linha);
                    }
                    else
                    {
                        var mensagem = versao is null
                            ? "Seção $MeshFormat não encontrada no arquivo."
                            : "Arquivo .msh com estrutura inválida fora de seção.";
                        throw new InvalidDataException(mensagem);
                    }

                    break;
                }
            }

            linha = LerLinha(leitor);
        }

        // Valida a completude da malha após ler todo o arquivo.
        if (versao is null)
            throw new InvalidDataException("Seção $MeshFormat não encontrada no arquivo.");
        if (nos.Count == 0)
            throw new InvalidDataException("A malha não possui nós.");
        if (elementos.Count == 0)
            throw new InvalidDataException("A malha não possui triângulos (tipo 2) nem quadriláteros (tipo 3).");

        // Garante que todos os ids citados nos elementos existem no dicionário de nós.
        foreach (var idNo in from elemento in elementos from idNo in elemento where !nos.ContainsKey(idNo) select idNo)
            throw new InvalidDataException($"Elemento referencia o nó {idNo}, que não existe na seção $Nodes.");

        return new MalhaMsh(nos, elementos);
    }

    // Lê a seção $MeshFormat e devolve a versão ("2.2" ou "4.1").
    // Falha se o arquivo for binário, de outra versão ou se a seção estiver cortada.
    private static string LerFormato(StreamReader leitor)
    {
        // 2.2 0 8 -> versão, tipo (0 = texto, 1 = binário), tamanho do número em bytes
        var campos = LerCampos(leitor, 3);
        if (int.Parse(campos[1], CultureInfo.InvariantCulture) != 0)
            throw new InvalidDataException("Formato binário não suportado. Exporte a malha em texto (ASCII).");

        var versao = campos[0];
        if (versao != "2.2" && versao != "4.1")
            throw new InvalidDataException($"Versão '{versao}' não suportada. Use Gmsh 2.2 ou 4.1.");

        return LerLinha(leitor) != "$EndMeshFormat" ? throw new InvalidDataException("Seção $MeshFormat não termina com $EndMeshFormat.") : versao;
    }

    // Lê a seção $Nodes (versão 2.2 ou 4.1) e preenche o dicionário de nós.
    // Falha se houver linha incompleta, coordenada inválida, id duplicado ou falta de $EndNodes.
    private static void LerNos(StreamReader leitor, string versao, Dictionary<int, DataPoint> nos)
    {
        if (versao == "2.2")
        {
            // Na 2.2, a primeira linha traz a quantidade de nós; depois vem um nó por linha.
            var quantidade = int.Parse(LerCampos(leitor, 1)[0], CultureInfo.InvariantCulture);
            for (var indice = 0; indice < quantidade; indice++)
            {
                // 1 0.0 0.0 0.0 -> id x y z (z é ignorado no desenho 2D)
                var campos = LerCampos(leitor, 4);
                AdicionarNo(nos, int.Parse(campos[0], CultureInfo.InvariantCulture), campos[1], campos[2]);
            }
        }
        else
        {
            // Na 4.1, a primeira linha traz: qtdBlocos totalNos idMin idMax.
            var quantidadeBlocos = int.Parse(LerCampos(leitor, 4)[0], CultureInfo.InvariantCulture);
            for (var bloco = 0; bloco < quantidadeBlocos; bloco++)
            {
                // Cabeçalho do bloco: dimensao entidade parametrico qtdNoBloco
                var quantidadeNoBloco = int.Parse(LerCampos(leitor, 4)[3], CultureInfo.InvariantCulture);

                // Primeiro vêm todos os ids do bloco (um por linha) e depois todas as coordenadas.
                var ids = new List<int>();
                for (var indice = 0; indice < quantidadeNoBloco; indice++)
                    ids.Add(int.Parse(LerCampos(leitor, 1)[0], CultureInfo.InvariantCulture));

                for (var indice = 0; indice < quantidadeNoBloco; indice++)
                {
                    // 0.0 0.0 0.0 -> x y z
                    var coordenadas = LerCampos(leitor, 3);
                    AdicionarNo(nos, ids[indice], coordenadas[0], coordenadas[1]);
                }
            }
        }

        if (LerLinha(leitor) != "$EndNodes")
            throw new InvalidDataException("Seção $Nodes não termina com $EndNodes.");
    }

    // Lê a seção $Elements (versão 2.2 ou 4.1) e guarda só triângulos (tipo 2) e quadriláteros (tipo 3).
    // Falha se houver tags negativas, linha incompleta ou falta de $EndElements.
    private static void LerElementos(StreamReader leitor, string versao, List<int[]> elementos)
    {
        if (versao == "2.2")
        {
            // Na 2.2, a primeira linha traz a quantidade de elementos.
            var quantidade = int.Parse(LerCampos(leitor, 1)[0], CultureInfo.InvariantCulture);
            for (var indice = 0; indice < quantidade; indice++)
            {
                // 1 2 2 0 1 1 2 3 -> id tipo qtdTags tag1 ... no1 no2 ...
                var campos = LerCampos(leitor, 3);
                var tipo = int.Parse(campos[1], CultureInfo.InvariantCulture);
                var quantidadeTags = int.Parse(campos[2], CultureInfo.InvariantCulture);
                if (quantidadeTags < 0 || quantidadeTags > campos.Length)
                    throw new InvalidDataException("Quantidade de tags inválida em elemento.");

                AdicionarElemento(elementos, campos, tipo, 3 + quantidadeTags);
            }
        }
        else
        {
            // Na 4.1, a primeira linha traz: qtdBlocos totalElementos idMin idMax.
            var quantidadeBlocos = int.Parse(LerCampos(leitor, 4)[0], CultureInfo.InvariantCulture);
            for (var bloco = 0; bloco < quantidadeBlocos; bloco++)
            {
                // Cabeçalho do bloco: dimensao entidade tipo qtdNoBloco
                var cabecalhoBloco = LerCampos(leitor, 4);
                var tipo = int.Parse(cabecalhoBloco[2], CultureInfo.InvariantCulture);
                var quantidadeNoBloco = int.Parse(cabecalhoBloco[3], CultureInfo.InvariantCulture);

                for (var indice = 0; indice < quantidadeNoBloco; indice++)
                {
                    // 1 1 2 3 -> id no1 no2 ... (consome mesmo linhas de tipos ignorados)
                    var campos = LerCampos(leitor, 1);
                    AdicionarElemento(elementos, campos, tipo, 1);
                }
            }
        }

        if (LerLinha(leitor) != "$EndElements")
            throw new InvalidDataException("Seção $Elements não termina com $EndElements.");
    }

    // Avança a leitura ignorando todas as linhas até o fechamento "$End..." da seção atual.
    // Falha com InvalidDataException se o arquivo acabar antes do fechamento.
    private static void PularSecao(StreamReader leitor, string abertura)
    {
        var fechamento = "$End" + abertura.Substring(1);
        string? linha;

        do
        {
            linha = LerLinha(leitor);
        } while (linha is not null && linha != fechamento);

        if (linha is null)
            throw new InvalidDataException($"Seção {abertura} cortada no meio (sem {fechamento}).");
    }

    // Devolve a próxima linha não vazia sem espaços nas pontas, ou null ao fim do arquivo.
    private static string? LerLinha(StreamReader leitor)
    {
        while (true)
        {
            var linhaBruta = leitor.ReadLine();
            if (linhaBruta is null)
                return null;

            var linha = linhaBruta.Trim();
            if (linha.Length > 0)
                return linha;
        }
    }

    // Lê a próxima linha não vazia, separa por espaços e garante o mínimo de colunas esperado.
    // Falha com InvalidDataException se a seção acabar antes da hora ou tiver colunas faltando.
    private static string[] LerCampos(StreamReader leitor, int minimoColunas)
    {
        // "??" devolve o valor da direita quando LerLinha retorna null.
        var linha = LerLinha(leitor)
                    ?? throw new InvalidDataException("Arquivo .msh cortado no meio antes do fim da seção.");
        var campos = linha.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return campos.Length < minimoColunas ? throw new InvalidDataException("Linha incompleta no arquivo .msh.") : campos;
    }

    // Converte as coordenadas x e y com ponto decimal e adiciona o nó ao dicionário.
    // Falha com InvalidDataException se o valor não for finito ou se o id já existir.
    private static void AdicionarNo(Dictionary<int, DataPoint> nos, int id, string xTexto, string yTexto)
    {
        // InvariantCulture força ponto decimal (1.5), independente do idioma do Windows.
        var x = double.Parse(xTexto, CultureInfo.InvariantCulture);
        var y = double.Parse(yTexto, CultureInfo.InvariantCulture);

        if (!double.IsFinite(x) || !double.IsFinite(y))
            throw new InvalidDataException("Coordenada numérica inválida em $Nodes.");

        if (!nos.TryAdd(id, new DataPoint(x, y)))
            throw new InvalidDataException($"Id de nó duplicado em $Nodes: {id}.");
    }

    // Se o tipo for triângulo (2) ou quadrilátero (3), lê os ids dos nós e guarda o elemento.
    // Outros tipos são ignorados; falha se faltarem ids de nós na linha.
    private static void AdicionarElemento(List<int[]> elementos, string[] campos, int tipo, int inicio)
    {
        var quantidadeNos = 0;
        switch (tipo)
        {
            case TipoTriangulo:
                quantidadeNos = 3;
                break;
            case TipoQuadrilatero:
                quantidadeNos = 4;
                break;
            default:
                return;
        }

        if (campos.Length < inicio + quantidadeNos)
            throw new InvalidDataException("Elemento sem todos os nós esperados.");

        var ids = new int[quantidadeNos];
        for (var indice = 0; indice < quantidadeNos; indice++)
            ids[indice] = int.Parse(campos[inicio + indice], CultureInfo.InvariantCulture);

        elementos.Add(ids);
    }
}