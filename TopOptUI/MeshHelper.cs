using System.Globalization;
using System.IO;
using System.Text.Json;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;

namespace TopOptUI;

// ============================================================================
//  TIPOS DE DADOS
//  Um "record" é uma classe simples que só guarda valores (sem lógica).
// ============================================================================

/// <summary>Parâmetros validados da malha 2D.</summary>
/// <param name="Nelx">Número de elementos na direção X.</param>
/// <param name="Nely">Número de elementos na direção Y.</param>
/// <param name="Lx">Comprimento físico do domínio em X.</param>
/// <param name="Ly">Comprimento físico do domínio em Y.</param>
public sealed record MeshConfig(int Nelx, int Nely, double Lx, double Ly);

/// <summary>Dados de um arquivo escolhido pelo usuário, usados para mostrar o cartão na tela.</summary>
/// <param name="FullPath">Caminho completo do arquivo.</param>
/// <param name="Name">Nome do arquivo com extensão.</param>
/// <param name="Extension">Extensão (ou "Sem extensão").</param>
/// <param name="FormattedSize">Tamanho já formatado para exibição (ex.: "2,38 MB").</param>
public sealed record FileMetadata(string FullPath, string Name, string Extension, string FormattedSize);

/// <summary>
///     Resultado de uma operação que pode falhar. Em vez de lançar exceção, devolve sucesso com o valor,
///     ou falha com uma mensagem pronta para mostrar ao usuário.
/// </summary>
/// <typeparam name="T">Tipo do valor devolvido em caso de sucesso.</typeparam>
/// <param name="Success">Verdadeiro se deu certo.</param>
/// <param name="Value">O valor (só existe se <paramref name="Success" /> for verdadeiro).</param>
/// <param name="Error">A mensagem de erro (só existe se <paramref name="Success" /> for falso).</param>
public sealed record Result<T>(bool Success, T? Value, string? Error)
{
    /// <summary>Cria um resultado de sucesso.</summary>
    public static Result<T> Ok(T value)
    {
        return new Result<T>(true, value, null);
    }

    /// <summary>Cria um resultado de falha com a mensagem para o usuário.</summary>
    public static Result<T> Fail(string error)
    {
        return new Result<T>(false, default, error);
    }
}

// ============================================================================
//  MESH HELPER
//  Organização deste arquivo:
//    1. Validação dos parâmetros
//    2. Leitura de arquivos (metadados e parâmetros)
//    3. Desenho da malha no OxyPlot
//    4. Funções auxiliares
// ============================================================================

/// <summary>
///     Valida parâmetros, lê arquivos de parâmetros e monta o gráfico da malha retangular no OxyPlot.
/// </summary>
public static class MeshHelper
{
    private const int LimiteElementos = 500; // máximo de elementos por eixo (evita gráfico lento)
    private const int MaxHachuras = 20; // máximo de tracinhos desenhados no engaste
    private const long TamanhoMaximoArquivoBytes = 10 * 1024 * 1024; // 10 MB

    // ------------------------------------------------------------------------
    //  1. VALIDAÇÃO DOS PARÂMETROS
    // ------------------------------------------------------------------------

    /// <summary>
    ///     Converte os textos digitados (ou lidos de arquivo) em números e confere se são válidos.
    /// </summary>
    /// <param name="nelxTxt">Texto com o número de elementos em X.</param>
    /// <param name="nelyTxt">Texto com o número de elementos em Y.</param>
    /// <param name="lxTxt">Texto com o comprimento em X (aceita vírgula ou ponto decimal).</param>
    /// <param name="lyTxt">Texto com o comprimento em Y (aceita vírgula ou ponto decimal).</param>
    /// <returns>A configuração validada, ou a mensagem de erro para mostrar na tela.</returns>
    public static Result<MeshConfig> ValidarParametros(string? nelxTxt, string? nelyTxt, string? lxTxt, string? lyTxt)
    {
        // Número de elementos: inteiros entre 1 e o limite.
        var nelxOk = int.TryParse((nelxTxt ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
            out var nelx);
        var nelyOk = int.TryParse((nelyTxt ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
            out var nely);

        if (!nelxOk || !nelyOk || !DentroDoLimite(nelx) || !DentroDoLimite(nely))
            return Result<MeshConfig>.Fail($"Informe inteiros entre 1 e {LimiteElementos} para nelx e nely.");

        // Comprimentos: números maiores que zero.
        var lxOk = TryParseNumero(lxTxt, out var lx);
        var lyOk = TryParseNumero(lyTxt, out var ly);

        if (!lxOk || !lyOk || !PositivoFinito(lx) || !PositivoFinito(ly))
            return Result<MeshConfig>.Fail(
                "Informe valores numéricos maiores que zero para o comprimento (Lx) e a largura (Ly).");

        return Result<MeshConfig>.Ok(new MeshConfig(nelx, nely, lx, ly));
    }

    // ------------------------------------------------------------------------
    //  2. LEITURA DE ARQUIVOS
    // ------------------------------------------------------------------------

    /// <summary>
    ///     Confere se o arquivo existe e pega nome, extensão e tamanho, sem abrir o conteúdo.
    /// </summary>
    /// <param name="caminho">Caminho do arquivo escolhido (seletor ou arrastar e soltar).</param>
    /// <returns>Os metadados para o cartão da tela, ou a mensagem de erro.</returns>
    public static Result<FileMetadata> LerMetadadosArquivo(string? caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho))
            return Result<FileMetadata>.Fail("Nenhum caminho de arquivo válido foi informado.");

        try
        {
            if (Directory.Exists(caminho))
                return Result<FileMetadata>.Fail("Pastas não são suportadas. Selecione um arquivo.");

            var info = new FileInfo(caminho);
            if (!info.Exists)
                return Result<FileMetadata>.Fail("O arquivo selecionado não foi encontrado no computador.");

            var extensao = string.IsNullOrWhiteSpace(info.Extension) ? "Sem extensão" : info.Extension;
            var tamanho = FormatarTamanho(info.Length);

            return Result<FileMetadata>.Ok(new FileMetadata(info.FullName, info.Name, extensao, tamanho));
        }
        catch (UnauthorizedAccessException)
        {
            return Result<FileMetadata>.Fail("Sem permissão de acesso ao arquivo selecionado.");
        }
        catch (PathTooLongException)
        {
            return Result<FileMetadata>.Fail("O caminho do arquivo excede o limite suportado pelo sistema.");
        }
        catch (IOException ex)
        {
            return Result<FileMetadata>.Fail($"Não foi possível acessar o arquivo: {ex.Message}");
        }
        catch (ArgumentException)
        {
            return Result<FileMetadata>.Fail("O caminho informado para o arquivo é inválido.");
        }
    }

    /// <summary>
    ///     Lê um arquivo de texto de até 10 MB e extrai os parâmetros nelx, nely, lx e ly.
    /// </summary>
    /// <param name="caminho">Caminho do arquivo já selecionado.</param>
    /// <returns>A configuração validada, ou a mensagem de erro.</returns>
    /// <remarks>
    ///     Formatos aceitos (exemplos):
    ///     <list type="bullet">
    ///         <item>JSON: <c>{ "nelx": 60, "nely": 20, "lx": 3, "ly": 1 }</c></item>
    ///         <item>Chave=valor (ou chave:valor), um por linha: <c>nelx=60</c></item>
    ///         <item>Quatro valores, nesta ordem, separados por espaço, vírgula ou ponto e vírgula: <c>60 20 3 1</c></item>
    ///     </list>
    /// </remarks>
    public static Result<MeshConfig> LerParametrosArquivo(string caminho)
    {
        try
        {
            var info = new FileInfo(caminho);

            if (!info.Exists)
                return Result<MeshConfig>.Fail("O arquivo selecionado não está mais disponível no caminho informado.");

            if (info.Length == 0)
                return Result<MeshConfig>.Fail(
                    "O arquivo selecionado está vazio. Forneça um arquivo com os parâmetros da malha.");

            if (info.Length > TamanhoMaximoArquivoBytes)
                return Result<MeshConfig>.Fail(
                    "O arquivo excede o tamanho máximo suportado (10 MB) para leitura de parâmetros.");

            var conteudo = File.ReadAllText(info.FullName);

            if (string.IsNullOrWhiteSpace(conteudo))
                return Result<MeshConfig>.Fail("O arquivo selecionado não contém dados válidos.");

            // O caractere nulo ('\0') só aparece em arquivos binários.
            if (conteudo.Contains('\0'))
                return Result<MeshConfig>.Fail(
                    "Formato binário não suportado. Utilize um arquivo de texto estruturado (JSON, chave=valor ou valores delimitados).");

            var valores = ExtrairParametros(conteudo);
            if (valores is null)
                return Result<MeshConfig>.Fail(
                    "Não foi possível identificar os parâmetros (nelx, nely, lx, ly) no arquivo selecionado.");

            // valores = [nelx, nely, lx, ly]
            return ValidarParametros(valores[0], valores[1], valores[2], valores[3]);
        }
        catch (UnauthorizedAccessException)
        {
            return Result<MeshConfig>.Fail("Sem permissão para ler o arquivo selecionado.");
        }
        catch (IOException ex)
        {
            return Result<MeshConfig>.Fail($"Erro de leitura ao processar o arquivo: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------------
    //  3. DESENHO DA MALHA
    // ------------------------------------------------------------------------

    /// <summary>
    ///     Monta o gráfico da malha retangular: grade, contorno e engaste (borda esquerda).
    /// </summary>
    /// <param name="config">Parâmetros validados do domínio.</param>
    /// <returns>Modelo do OxyPlot pronto para ser atribuído ao <c>PlotView.Model</c>.</returns>
    public static PlotModel CriarModeloMalha(MeshConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var dx = config.Lx / config.Nelx; // largura de um elemento
        var dy = config.Ly / config.Nely; // altura de um elemento

        var modelo = new PlotModel
        {
            Title = $"Malha ({config.Nelx} × {config.Nely} elementos) — {config.Lx:G4} × {config.Ly:G4}",
            // Cartesian: mesma escala em x e y, para a peça não ficar deformada.
            PlotType = PlotType.Cartesian
        };
        modelo.Axes.Add(CriarEixo(AxisPosition.Bottom, "x"));
        modelo.Axes.Add(CriarEixo(AxisPosition.Left, "y"));

        // Grade: linhas verticais e depois horizontais.
        var grade = CriarLinha(OxyColors.LightGray, 1);
        for (var i = 0; i <= config.Nelx; i++)
            AdicionarSegmento(grade, i * dx, 0, i * dx, config.Ly);
        for (var j = 0; j <= config.Nely; j++)
            AdicionarSegmento(grade, 0, j * dy, config.Lx, j * dy);

        // Contorno: um retângulo, desenhado como uma linha única fechada.
        var contorno = CriarLinha(OxyColors.Black, 2);
        contorno.Points.Add(new DataPoint(0, 0));
        contorno.Points.Add(new DataPoint(config.Lx, 0));
        contorno.Points.Add(new DataPoint(config.Lx, config.Ly));
        contorno.Points.Add(new DataPoint(0, config.Ly));
        contorno.Points.Add(new DataPoint(0, 0));

        // Engaste: linha grossa na borda esquerda.
        var engaste = CriarLinha(OxyColors.Firebrick, 5);
        AdicionarSegmento(engaste, 0, 0, 0, config.Ly);

        // Hachuras: tracinhos inclinados para fora da borda esquerda (símbolo de apoio fixo).
        var hachuras = CriarLinha(OxyColors.Firebrick, 1.5);
        var quantidade = Math.Min(config.Nely, MaxHachuras);
        for (var k = 0; k <= quantidade; k++)
        {
            var y = k * config.Ly / quantidade;
            AdicionarSegmento(hachuras, 0, y, -config.Lx * 0.02, y - config.Ly * 0.02);
        }

        // A ordem define o que fica por cima: a grade fica no fundo.
        modelo.Series.Add(grade);
        modelo.Series.Add(contorno);
        modelo.Series.Add(engaste);
        modelo.Series.Add(hachuras);

        return modelo;
    }

    // ------------------------------------------------------------------------
    //  4. FUNÇÕES AUXILIARES
    // ------------------------------------------------------------------------

    // ---- Números e textos ----

    private static bool DentroDoLimite(int quantidade)
    {
        return quantidade >= 1 && quantidade <= LimiteElementos;
    }

    private static bool PositivoFinito(double valor)
    {
        return valor > 0 && !double.IsNaN(valor) && !double.IsInfinity(valor);
    }

    // Troca vírgula por ponto e converte usando ponto decimal, independente do idioma do Windows.
    private static bool TryParseNumero(string? texto, out double valor)
    {
        var normalizado = (texto ?? "").Trim().Replace(',', '.');
        return double.TryParse(normalizado, NumberStyles.Float, CultureInfo.InvariantCulture, out valor);
    }

    // Transforma bytes em texto legível. Ex.: 2500000 -> "2,38 MB (2.500.000 bytes)".
    private static string FormatarTamanho(long bytes)
    {
        string[] unidades = ["B", "KB", "MB", "GB", "TB"];
        double valor = bytes;
        var posicao = 0;

        while (valor >= 1024 && posicao < unidades.Length - 1)
        {
            valor /= 1024;
            posicao++;
        }

        var cultura = CultureInfo.CurrentCulture;
        if (posicao == 0)
            return $"{valor.ToString("N0", cultura)} {unidades[posicao]}";

        return $"{valor.ToString("N2", cultura)} {unidades[posicao]} ({bytes.ToString("N0", cultura)} bytes)";
    }

    // ---- Extração dos parâmetros do texto do arquivo ----
    // Todas devolvem um vetor [nelx, nely, lx, ly] (como texto) ou null se o formato não bater.

    // Tenta os três formatos, na ordem: JSON, chave=valor, valores delimitados.
    private static string[]? ExtrairParametros(string conteudo)
    {
        var texto = conteudo.Trim();

        if (texto.StartsWith('{'))
        {
            var viaJson = LerJson(texto);
            if (viaJson is not null)
                return viaJson;
        }

        return LerChaveValor(texto) ?? LerDelimitado(texto);
    }

    private static string[]? LerJson(string json)
    {
        try
        {
            using var documento = JsonDocument.Parse(json);
            if (documento.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            var mapa = NovoMapa();
            foreach (var propriedade in documento.RootElement.EnumerateObject())
                mapa[propriedade.Name] = propriedade.Value.ToString();

            return MapaParaVetor(mapa);
        }
        catch (JsonException)
        {
            return null; // não era um JSON válido; o chamador tenta os outros formatos
        }
    }

    // Aceita "nelx=60", "nelx: 60" e vários por linha separados por ";".
    private static string[]? LerChaveValor(string texto)
    {
        var mapa = NovoMapa();
        var trechos = texto.Split(['\r', '\n', ';'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var trecho in trechos)
        {
            if (EhComentario(trecho))
                continue;

            var posicaoSeparador = trecho.IndexOfAny(['=', ':']);
            if (posicaoSeparador <= 0)
                continue;

            var chave = trecho[..posicaoSeparador].Trim();
            var valor = trecho[(posicaoSeparador + 1)..].Trim();
            mapa[chave] = valor;
        }

        return MapaParaVetor(mapa);
    }

    // Aceita exatamente quatro valores, na ordem nelx, nely, lx, ly.
    private static string[]? LerDelimitado(string texto)
    {
        var linhasUteis = new List<string>();
        var linhas = texto.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var linha in linhas)
            if (!EhComentario(linha))
                linhasUteis.Add(linha);

        if (linhasUteis.Count == 0)
            return null;

        var tudo = string.Join(' ', linhasUteis);

        // Com ";" no texto, só ele separa os valores (assim "1,5" continua sendo um número).
        var separadores = tudo.Contains(';') ? new[] { ';' } : new[] { ' ', '\t', ',' };
        var valores = tudo.Split(separadores, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return valores.Length == 4 ? valores : null;
    }

    // Dicionário que ignora maiúsculas/minúsculas: "NELX" e "nelx" são a mesma chave.
    private static Dictionary<string, string> NovoMapa()
    {
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    // Pega as quatro chaves do dicionário; se alguma faltar, devolve null.
    private static string[]? MapaParaVetor(Dictionary<string, string> mapa)
    {
        if (mapa.TryGetValue("nelx", out var nelx) &&
            mapa.TryGetValue("nely", out var nely) &&
            mapa.TryGetValue("lx", out var lx) &&
            mapa.TryGetValue("ly", out var ly))
            return [nelx, nely, lx, ly];

        return null;
    }

    private static bool EhComentario(string linha)
    {
        return linha.StartsWith('#') || linha.StartsWith("//", StringComparison.Ordinal);
    }

    // ---- Peças do gráfico ----

    private static LineSeries CriarLinha(OxyColor cor, double espessura)
    {
        return new LineSeries { Color = cor, StrokeThickness = espessura };
    }

    // Adiciona um segmento (dois pontos) e um "ponto indefinido" que corta a linha,
    // para o segmento seguinte não ficar ligado a este.
    private static void AdicionarSegmento(LineSeries linha, double x1, double y1, double x2, double y2)
    {
        linha.Points.Add(new DataPoint(x1, y1));
        linha.Points.Add(new DataPoint(x2, y2));
        linha.Points.Add(DataPoint.Undefined);
    }

    private static LinearAxis CriarEixo(AxisPosition posicao, string titulo)
    {
        return new LinearAxis
        {
            Position = posicao,
            Title = titulo,
            MinimumPadding = 0.05, // folga de 5% nas bordas do gráfico
            MaximumPadding = 0.05
        };
    }
}