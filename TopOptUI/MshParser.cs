using System.Globalization;
using System.IO;
using OxyPlot;
using OxyPlot.Axes;
using TopOptUI.Themes;

namespace TopOptUI;

// "record" é uma classe simplificada só para guardar dados (como dataclass/struct).
// Dictionary equivale a um dict (Python) ou Map (Java/JS); List é uma lista dinâmica.
public sealed record MalhaMsh(Dictionary<int, DataPoint> Nos, List<int[]> Elementos);

public static class MshParser
{
    private const int TipoTriangulo = 2;
    private const int TipoQuadrilatero = 3;
    private const int TamanhoBufferLeitura = 64 * 1024;
    private const int BytesMinimosPorNo = 7; // ex.: "1 0 0 0"
    private const int BytesMinimosPorElemento = 7; // ex.: "1 1 2 3"

    // Recebe o caminho de um arquivo .msh (versão 2.2 ou 4.1 em texto).
    // Devolve Result.Ok com a malha, ou Result.Fail com mensagem em PT-BR (nunca lança exceção).
    public static Result<MalhaMsh> Ler(string? caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho))
            return Result.Fail<MalhaMsh>("Nenhum caminho de arquivo foi informado.");

        LeitorLinhas? leitorLinhas = null;
        try
        {
            if (Directory.Exists(caminho))
                return Result.Fail<MalhaMsh>("Pastas não são suportadas. Selecione um arquivo.");

            // Abre em modo sequencial com buffer de 64 KB para reduzir chamadas ao sistema em malhas grandes.
            using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read,
                TamanhoBufferLeitura, FileOptions.SequentialScan);
            using var leitor = new StreamReader(fluxo, detectEncodingFromByteOrderMarks: true,
                bufferSize: TamanhoBufferLeitura);

            leitorLinhas = new LeitorLinhas(leitor);
            var tamanhoArquivo = fluxo.CanSeek ? fluxo.Length : 0;
            return Result.Ok(LerMalha(leitorLinhas, tamanhoArquivo));
        }
        catch (InvalidDataException erro)
        {
            return Result.Fail<MalhaMsh>(ComLinha(erro.Message, leitorLinhas));
        }
        catch (FormatException)
        {
            return Result.Fail<MalhaMsh>(
                ComLinha("O arquivo .msh contém um número em formato inválido.", leitorLinhas));
        }
        catch (OverflowException)
        {
            return Result.Fail<MalhaMsh>(
                ComLinha("O arquivo .msh contém um número grande demais para ser processado.", leitorLinhas));
        }
        catch (Exception erro) when (erro is FileNotFoundException or DirectoryNotFoundException)
        {
            return Result.Fail<MalhaMsh>("O arquivo selecionado não foi encontrado.");
        }
        catch (PathTooLongException)
        {
            return Result.Fail<MalhaMsh>("O caminho do arquivo excede o limite suportado pelo sistema.");
        }
        catch (IOException erro)
        {
            return Result.Fail<MalhaMsh>($"Erro ao ler o arquivo: {erro.Message}");
        }
        catch (UnauthorizedAccessException)
        {
            return Result.Fail<MalhaMsh>("Sem permissão para acessar o arquivo selecionado.");
        }
        catch (Exception erro) when (erro is ArgumentException or NotSupportedException)
        {
            return Result.Fail<MalhaMsh>("Caminho de arquivo inválido.");
        }
    }

    // Recebe a malha já validada e o título do gráfico; devolve o PlotModel pronto para o OxyPlot.
    // Lança ArgumentNullException se "malha", "malha.Nos" ou "malha.Elementos" for nulo.
    public static PlotModel CriarModelo(MalhaMsh malha, string titulo)
    {
        ArgumentNullException.ThrowIfNull(malha);
        ArgumentNullException.ThrowIfNull(malha.Nos);
        ArgumentNullException.ThrowIfNull(malha.Elementos);

        var nos = malha.Nos;
        var elementos = malha.Elementos;

        // Em malhas 2D há ~1,5 (triângulos) a ~2 (quadriláteros) arestas por elemento; pré-aloca para evitar redimensionamentos.
        // Usa tupla (int, int) em vez de long empacotado porque long.GetHashCode() faz XOR dos 32 bits,
        // causando colisões em massa em malhas regulares (ex.: arestas (i, i+1)).
        var estimativaArestas = (int)Math.Min((long)elementos.Count * 2, Array.MaxLength);
        var arestas = new HashSet<(int, int)>(estimativaArestas);

        foreach (var elemento in elementos)
        {
            if (elemento is null || elemento.Length < 2)
                continue;

            // Começa pelo último nó para fechar o contorno sem usar o operador de resto (%).
            var noAnterior = elemento[^1];
            foreach (var noAtual in elemento)
            {
                if (noAnterior != noAtual)
                    arestas.Add(noAnterior < noAtual ? (noAnterior, noAtual) : (noAtual, noAnterior));

                noAnterior = noAtual;
            }
        }

        // Armazena apenas os pares (noA, noB) sem DataPoint.Undefined e desenha tudo em um único Path no WPF.
        var segmentos = new List<DataPoint>(checked(arestas.Count * 2));
        foreach (var (noA, noB) in arestas)
        {
            segmentos.Add(nos[noA]);
            segmentos.Add(nos[noB]);
        }

        var serie = new MalhaSegmentSeries(segmentos, OxyColors.Automatic, 1) { Tag = PlotSeriesRole.MalhaMsh };

        // Cria o modelo cartesiano (proporção 1:1) com eixos X e Y com 5% de folga nas bordas.
        var modelo = new PlotModel
        {
            Title = $"{titulo} ({nos.Count} nós, {elementos.Count} elementos)",
            PlotType = PlotType.Cartesian
        };
        modelo.Axes.Add(MeshHelper.CriarEixo(AxisPosition.Bottom, "x"));
        modelo.Axes.Add(MeshHelper.CriarEixo(AxisPosition.Left, "y"));
        modelo.Series.Add(serie);
        ThemeService.ApplyToPlotModel(modelo);
        return modelo;
    }

    // Lê todas as seções em fluxo e devolve a malha pronta.
    // Falha com InvalidDataException se faltar formato, nós, elementos, houver duplicação ou referência inválida.
    private static MalhaMsh LerMalha(LeitorLinhas leitor, long tamanhoArquivoBytes)
    {
        var linhaBruta = leitor.LerProxima();
        if (linhaBruta is null)
            throw new InvalidDataException("O arquivo .msh está vazio.");

        string? versao = null;
        var leuNos = false;
        var leuElementos = false;
        var nos = new Dictionary<int, DataPoint>();
        var elementos = new List<int[]>();

        while (linhaBruta is not null)
        {
            var linha = linhaBruta.AsSpan().Trim();
            switch (linha)
            {
                case "$MeshFormat":
                    if (versao is not null)
                        throw new InvalidDataException("Seção $MeshFormat duplicada no arquivo .msh.");
                    versao = LerFormato(leitor);
                    break;

                case "$Nodes":
                    if (versao is null)
                        throw new InvalidDataException("A seção $MeshFormat deve aparecer antes de $Nodes e $Elements.");
                    if (leuNos)
                        throw new InvalidDataException("Seção $Nodes duplicada no arquivo .msh.");
                    LerNos(leitor, versao, nos, tamanhoArquivoBytes);
                    leuNos = true;
                    break;

                case "$Elements":
                    if (versao is null)
                        throw new InvalidDataException("A seção $MeshFormat deve aparecer antes de $Nodes e $Elements.");
                    if (leuElementos)
                        throw new InvalidDataException("Seção $Elements duplicada no arquivo .msh.");
                    LerElementos(leitor, versao, elementos, tamanhoArquivoBytes);
                    leuElementos = true;
                    break;

                default:
                    if (linha.Length > 1 && linha[0] == '$' && !linha.StartsWith("$End", StringComparison.Ordinal))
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

            linhaBruta = leitor.LerProxima();
        }

        if (versao is null)
            throw new InvalidDataException("Seção $MeshFormat não encontrada no arquivo.");
        if (nos.Count == 0)
            throw new InvalidDataException("A malha não possui nós.");
        if (elementos.Count == 0)
            throw new InvalidDataException("A malha não possui triângulos (tipo 2) nem quadriláteros (tipo 3).");

        // Garante que todos os ids citados nos elementos existem no dicionário de nós (sem alocações de LINQ).
        // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
        foreach (var elemento in elementos)
        {
            foreach (var idNo in elemento)
            {
                if (!nos.ContainsKey(idNo))
                    throw new InvalidDataException($"Elemento referencia o nó {idNo}, que não existe na seção $Nodes.");
            }
        }

        return new MalhaMsh(nos, elementos);
    }

    // Lê a seção $MeshFormat e devolve a versão ("2.2" ou "4.1").
    // Falha se o arquivo for binário, de outra versão ou se o cabeçalho estiver inválido.
    private static string LerFormato(LeitorLinhas leitor)
    {
        // 2.2 0 8 -> versão, tipo (0 = texto, 1 = binário), tamanho do número em bytes
        var linha = leitor.LerObrigatoria().AsSpan();
        var versaoSpan = ProximoCampoObrigatorio(ref linha);
        var tipoArquivo = LerInteiro(ref linha);
        var tamanhoDados = LerInteiro(ref linha);
        GarantirFimDaLinha(linha);

        if (tipoArquivo == 1)
            throw new InvalidDataException("Formato binário não suportado. Exporte a malha em texto (ASCII).");
        if (tipoArquivo != 0 || tamanhoDados <= 0)
            throw new InvalidDataException("Cabeçalho $MeshFormat inválido.");

        var versao = versaoSpan switch
        {
            "2.2" => "2.2",
            "4.1" => "4.1",
            _ => throw new InvalidDataException($"Versão '{versaoSpan}' não suportada. Use Gmsh 2.2 ou 4.1.")
        };

        leitor.ExigirFechamento("$MeshFormat", "$EndMeshFormat");
        return versao;
    }

    // Lê a seção $Nodes (versão 2.2 ou 4.1) e preenche o dicionário de nós.
    private static void LerNos(LeitorLinhas leitor, string versao, Dictionary<int, DataPoint> nos,
        long tamanhoArquivoBytes)
    {
        if (versao == "2.2")
        {
            var cabecalho = leitor.LerObrigatoria().AsSpan();
            var quantidade = LerContagem(ref cabecalho);
            GarantirFimDaLinha(cabecalho);

            nos.EnsureCapacity(CalcularCapacidadeSegura(quantidade, tamanhoArquivoBytes, BytesMinimosPorNo));
            for (var i = 0; i < quantidade; i++)
            {
                // id x y z (z é validado, mas ignorado no desenho 2D)
                var linha = leitor.LerObrigatoria().AsSpan();
                var id = LerInteiro(ref linha);
                LerCoordenadasEAdicionarNo(nos, id, ref linha, colunasParametricas: 0);
            }
        }
        else
        {
            // qtdBlocos totalNos idMin idMax
            var cabecalho = leitor.LerObrigatoria().AsSpan();
            var quantidadeBlocos = LerContagem(ref cabecalho);
            var totalNos = LerContagem(ref cabecalho);
            var idMin = LerInteiro(ref cabecalho);
            var idMax = LerInteiro(ref cabecalho);
            GarantirFimDaLinha(cabecalho);

            if (totalNos > 0 && idMin > idMax)
                throw new InvalidDataException("Intervalo de ids inválido no cabeçalho de $Nodes.");

            nos.EnsureCapacity(CalcularCapacidadeSegura(totalNos, tamanhoArquivoBytes, BytesMinimosPorNo));
            var idsBloco = new List<int>();
            var nosLidos = 0;

            for (var bloco = 0; bloco < quantidadeBlocos; bloco++)
            {
                // dimensao entidade parametrico qtdNoBloco
                var cabecalhoBloco = leitor.LerObrigatoria().AsSpan();
                var dimensao = LerContagem(ref cabecalhoBloco);
                _ = LerInteiro(ref cabecalhoBloco); // id da entidade geométrica
                var parametrico = LerInteiro(ref cabecalhoBloco);
                var quantidadeNoBloco = LerContagem(ref cabecalhoBloco);
                GarantirFimDaLinha(cabecalhoBloco);

                if (parametrico is not (0 or 1) || (parametrico == 1 && dimensao > 3))
                    throw new InvalidDataException("Cabeçalho de bloco inválido em $Nodes.");
                if (quantidadeNoBloco > totalNos - nosLidos)
                    throw new InvalidDataException("A quantidade de nós nos blocos não corresponde ao cabeçalho de $Nodes.");

                var colunasParametricas = parametrico == 1 ? dimensao : 0;
                idsBloco.Clear();
                idsBloco.EnsureCapacity(
                    CalcularCapacidadeSegura(quantidadeNoBloco, tamanhoArquivoBytes, BytesMinimosPorNo));

                // Primeiro vêm todos os ids do bloco (um por linha) e depois todas as coordenadas.
                for (var i = 0; i < quantidadeNoBloco; i++)
                {
                    var linhaId = leitor.LerObrigatoria().AsSpan();
                    var id = LerInteiro(ref linhaId);
                    GarantirFimDaLinha(linhaId);
                    if (id < idMin || id > idMax)
                        throw new InvalidDataException($"Id de nó {id} fora do intervalo [{idMin}, {idMax}] em $Nodes.");
                    idsBloco.Add(id);
                }

                for (var i = 0; i < quantidadeNoBloco; i++)
                {
                    var linhaCoord = leitor.LerObrigatoria().AsSpan();
                    LerCoordenadasEAdicionarNo(nos, idsBloco[i], ref linhaCoord, colunasParametricas);
                }

                nosLidos += quantidadeNoBloco;
            }

            if (nosLidos != totalNos)
                throw new InvalidDataException("A quantidade de nós nos blocos não corresponde ao cabeçalho de $Nodes.");
        }

        leitor.ExigirFechamento("$Nodes", "$EndNodes");
    }

    // Lê a seção $Elements (versão 2.2 ou 4.1) e guarda só triângulos (tipo 2) e quadriláteros (tipo 3).
    private static void LerElementos(LeitorLinhas leitor, string versao, List<int[]> elementos,
        long tamanhoArquivoBytes)
    {
        if (versao == "2.2")
        {
            var cabecalho = leitor.LerObrigatoria().AsSpan();
            var quantidade = LerContagem(ref cabecalho);
            GarantirFimDaLinha(cabecalho);

            elementos.EnsureCapacity(CalcularCapacidadeSegura(quantidade, tamanhoArquivoBytes, BytesMinimosPorElemento));
            for (var i = 0; i < quantidade; i++)
            {
                // id tipo qtdTags tag1 ... no1 no2 ...
                var linha = leitor.LerObrigatoria().AsSpan();
                _ = LerInteiro(ref linha); // id do elemento
                var tipo = LerInteiro(ref linha);
                if (tipo <= 0)
                    throw new InvalidDataException("Tipo de elemento inválido em $Elements.");

                var quantidadeTags = LerContagem(ref linha);
                for (var tag = 0; tag < quantidadeTags; tag++)
                    _ = LerInteiro(ref linha);

                var quantidadeNos = QuantidadeNosPorTipo(tipo);
                if (quantidadeNos == 0)
                {
                    if (linha.TrimStart().IsEmpty)
                        throw new InvalidDataException("Linha incompleta no arquivo .msh.");
                    continue;
                }

                LerEAdicionarElemento(elementos, ref linha, quantidadeNos);
            }
        }
        else
        {
            // qtdBlocos totalElementos idMin idMax
            var cabecalho = leitor.LerObrigatoria().AsSpan();
            var quantidadeBlocos = LerContagem(ref cabecalho);
            var totalElementos = LerContagem(ref cabecalho);
            var idMin = LerInteiro(ref cabecalho);
            var idMax = LerInteiro(ref cabecalho);
            GarantirFimDaLinha(cabecalho);

            if (totalElementos > 0 && idMin > idMax)
                throw new InvalidDataException("Intervalo de ids inválido no cabeçalho de $Elements.");

            var elementosLidos = 0;
            for (var bloco = 0; bloco < quantidadeBlocos; bloco++)
            {
                // dimensao entidade tipo qtdNoBloco
                var cabecalhoBloco = leitor.LerObrigatoria().AsSpan();
                _ = LerContagem(ref cabecalhoBloco); // dimensão da entidade
                _ = LerInteiro(ref cabecalhoBloco); // id da entidade
                var tipo = LerInteiro(ref cabecalhoBloco);
                var quantidadeNoBloco = LerContagem(ref cabecalhoBloco);
                GarantirFimDaLinha(cabecalhoBloco);

                if (tipo <= 0)
                    throw new InvalidDataException("Tipo de elemento inválido em $Elements.");
                if (quantidadeNoBloco > totalElementos - elementosLidos)
                    throw new InvalidDataException(
                        "A quantidade de elementos nos blocos não corresponde ao cabeçalho de $Elements.");

                var quantidadeNos = QuantidadeNosPorTipo(tipo);
                if (quantidadeNos == 0)
                {
                    // Pula linhas de tipos ignorados sem precisar converter os números.
                    for (var i = 0; i < quantidadeNoBloco; i++)
                    {
                        var linhaIgnorada = leitor.LerObrigatoria().AsSpan().TrimStart();
                        if (linhaIgnorada[0] == '$')
                            throw new InvalidDataException("Arquivo .msh cortado no meio antes do fim da seção.");
                    }
                }
                else
                {
                    var desejada = (long)elementos.Count + quantidadeNoBloco;
                    elementos.EnsureCapacity(
                        CalcularCapacidadeSegura(desejada, tamanhoArquivoBytes, BytesMinimosPorElemento));

                    for (var i = 0; i < quantidadeNoBloco; i++)
                    {
                        // id no1 no2 ...
                        var linha = leitor.LerObrigatoria().AsSpan();
                        var id = LerInteiro(ref linha);
                        if (id < idMin || id > idMax)
                            throw new InvalidDataException(
                                $"Id de elemento {id} fora do intervalo [{idMin}, {idMax}] em $Elements.");

                        LerEAdicionarElemento(elementos, ref linha, quantidadeNos);
                    }
                }

                elementosLidos += quantidadeNoBloco;
            }

            if (elementosLidos != totalElementos)
                throw new InvalidDataException(
                    "A quantidade de elementos nos blocos não corresponde ao cabeçalho de $Elements.");
        }

        leitor.ExigirFechamento("$Elements", "$EndElements");
    }

    private static void PularSecao(LeitorLinhas leitor, ReadOnlySpan<char> abertura)
    {
        var fechamento = string.Concat("$End", abertura[1..]);
        while (leitor.LerProxima() is { } linha)
        {
            if (linha.AsSpan().Trim().Equals(fechamento, StringComparison.Ordinal))
                return;
        }

        throw new InvalidDataException($"Seção {abertura} cortada no meio (sem {fechamento}).");
    }

    private static void LerCoordenadasEAdicionarNo(Dictionary<int, DataPoint> nos, int id,
        ref ReadOnlySpan<char> linha, int colunasParametricas)
    {
        var x = LerDecimalFinito(ref linha);
        var y = LerDecimalFinito(ref linha);
        _ = LerDecimalFinito(ref linha); // z não é desenhado em 2D, mas precisa ser um número finito
        for (var i = 0; i < colunasParametricas; i++)
            _ = LerDecimalFinito(ref linha);

        GarantirFimDaLinha(linha);

        if (!nos.TryAdd(id, new DataPoint(x, y)))
            throw new InvalidDataException($"Id de nó duplicado em $Nodes: {id}.");
    }

    private static void LerEAdicionarElemento(List<int[]> elementos, ref ReadOnlySpan<char> linha, int quantidadeNos)
    {
        var ids = new int[quantidadeNos];
        for (var i = 0; i < quantidadeNos; i++)
        {
            var idNo = LerInteiro(ref linha);
            for (var j = 0; j < i; j++)
            {
                if (ids[j] == idNo)
                    throw new InvalidDataException($"Elemento possui o nó {idNo} repetido.");
            }

            ids[i] = idNo;
        }

        GarantirFimDaLinha(linha);
        elementos.Add(ids);
    }

    private static int QuantidadeNosPorTipo(int tipo)
    {
        return tipo switch
        {
            TipoTriangulo => 3,
            TipoQuadrilatero => 4,
            _ => 0
        };
    }

    // Limita a pré-alocação ao máximo que cabe fisicamente no arquivo, evitando OutOfMemory com cabeçalhos forjados.
    private static int CalcularCapacidadeSegura(long quantidadeDesejada, long tamanhoArquivoBytes,
        int bytesMinimosPorItem)
    {
        if (quantidadeDesejada <= 0 || tamanhoArquivoBytes <= 0)
            return 0;

        var maximoPeloArquivo = tamanhoArquivoBytes / bytesMinimosPorItem;
        return (int)Math.Min(Math.Min(quantidadeDesejada, maximoPeloArquivo), Array.MaxLength);
    }

    // Extrai o próximo token separado por espaços sem alocar substrings nem vetores.
    private static ReadOnlySpan<char> ProximoCampoObrigatorio(ref ReadOnlySpan<char> restante)
    {
        restante = restante.TrimStart();
        if (restante.IsEmpty)
            throw new InvalidDataException("Linha incompleta no arquivo .msh.");

        var fim = 0;
        while (fim < restante.Length && !char.IsWhiteSpace(restante[fim]))
            fim++;

        var token = restante[..fim];
        restante = restante[fim..];
        return token;
    }

    private static int LerInteiro(ref ReadOnlySpan<char> restante)
    {
        return int.Parse(ProximoCampoObrigatorio(ref restante), NumberStyles.Integer, CultureInfo.InvariantCulture);
    }

    private static int LerContagem(ref ReadOnlySpan<char> restante)
    {
        var valor = LerInteiro(ref restante);
        return valor < 0 ? throw new InvalidDataException("Contagem negativa inválida no arquivo .msh.") : valor;
    }

    private static double LerDecimalFinito(ref ReadOnlySpan<char> restante)
    {
        // NumberStyles.Float exige ponto decimal e rejeita vírgula como separador de milhar (ex.: "1,5" não vira 15).
        var valor = double.Parse(ProximoCampoObrigatorio(ref restante), NumberStyles.Float,
            CultureInfo.InvariantCulture);
        return !double.IsFinite(valor) ? throw new InvalidDataException("Coordenada numérica inválida em $Nodes.") : valor;
    }

    private static void GarantirFimDaLinha(ReadOnlySpan<char> restante)
    {
        if (!restante.TrimStart().IsEmpty)
            throw new InvalidDataException("Linha com colunas extras inesperadas no arquivo .msh.");
    }

    private static string ComLinha(string mensagem, LeitorLinhas? leitor)
    {
        return leitor is { NumeroLinha: > 0 } ? $"Linha {leitor.NumeroLinha}: {mensagem}" : mensagem;
    }

    private sealed class LeitorLinhas(StreamReader leitor)
    {
        public int NumeroLinha { get; private set; }

        public string? LerProxima()
        {
            while (leitor.ReadLine() is { } linha)
            {
                NumeroLinha++;
                if (!string.IsNullOrWhiteSpace(linha))
                    return linha;
            }

            // Ao fim do arquivo, zera o número para erros globais não apontarem para a última linha.
            NumeroLinha = 0;
            return null;
        }

        public string LerObrigatoria()
        {
            return LerProxima()
                   ?? throw new InvalidDataException("Arquivo .msh cortado no meio antes do fim da seção.");
        }

        public void ExigirFechamento(string secao, string fechamento)
        {
            var linha = LerProxima();
            if (linha is null || !linha.AsSpan().Trim().Equals(fechamento, StringComparison.Ordinal))
                throw new InvalidDataException($"Seção {secao} não termina com {fechamento}.");
        }
    }
}