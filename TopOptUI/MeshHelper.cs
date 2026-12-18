using System.Buffers;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using TopOptUI.Themes;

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
public sealed record Result<T>(bool Success, T? Value, string? Error);

/// <summary>Fábricas sem membros estáticos em tipo genérico (evita CA1000 e simplifica inferência de tipo).</summary>
public static class Result
{
    /// <summary>Cria um resultado de sucesso.</summary>
    public static Result<T> Ok<T>(T value)
    {
        return new Result<T>(true, value, null);
    }

    /// <summary>Cria um resultado de falha com a mensagem para o usuário.</summary>
    public static Result<T> Fail<T>(string error)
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
    private const int TamanhoBufferLeitura = 64 * 1024;
    private const long TamanhoMaximoArquivoBytes = 10 * 1024 * 1024; // 10 MB

    private const string MensagemArquivoVazio =
        "O arquivo selecionado está vazio. Forneça um arquivo com os parâmetros da malha.";

    private const string MensagemArquivoGrande =
        "O arquivo excede o tamanho máximo suportado (10 MB) para leitura de parâmetros.";

    private const string MensagemFormatoBinario =
        "Formato binário não suportado. Utilize um arquivo de texto estruturado (JSON, chave=valor ou valores delimitados).";

    private static readonly string[] UnidadesTamanho = ["B", "KB", "MB", "GB", "TB"];
    private static readonly SearchValues<char> SeparadoresPadrao = SearchValues.Create(" \t,");
    private static readonly SearchValues<char> TodosSeparadores = SearchValues.Create(" \t,;");
    private static readonly JsonDocumentOptions OpcoesJsonLeitura = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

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
        if (!TryParseQuantidadeElementos(nelxTxt, out var nelx) ||
            !TryParseQuantidadeElementos(nelyTxt, out var nely))
            return Result.Fail<MeshConfig>($"Informe inteiros entre 1 e {LimiteElementos} para nelx e nely.");

        if (!TryParseDimensao(lxTxt, out var lx) ||
            !TryParseDimensao(lyTxt, out var ly))
            return Result.Fail<MeshConfig>(
                "Informe valores numéricos maiores que zero para o comprimento (Lx) e a largura (Ly).");

        return Result.Ok(new MeshConfig(nelx, nely, lx, ly));
    }

    internal static bool TryParseQuantidadeElementos(string? texto, out int valor)
    {
        // NumberStyles.Integer já ignora espaços nas pontas e trata null sem alocar strings extras.
        return int.TryParse(texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out valor)
               && DentroDoLimite(valor);
    }

    internal static bool TryParseDimensao(string? texto, out double valor)
    {
        return TryParseNumero(texto, out valor) && PositivoFinito(valor);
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
            return Result.Fail<FileMetadata>("Nenhum caminho de arquivo válido foi informado.");

        try
        {
            if (Directory.Exists(caminho))
                return Result.Fail<FileMetadata>("Pastas não são suportadas. Selecione um arquivo.");

            var info = new FileInfo(caminho);
            if (!info.Exists)
                return Result.Fail<FileMetadata>("O arquivo selecionado não foi encontrado no computador.");

            var extensao = string.IsNullOrWhiteSpace(info.Extension) ? "Sem extensão" : info.Extension;
            var tamanho = FormatarTamanho(info.Length);

            return Result.Ok(new FileMetadata(info.FullName, info.Name, extensao, tamanho));
        }
        catch (UnauthorizedAccessException)
        {
            return Result.Fail<FileMetadata>("Sem permissão de acesso ao arquivo selecionado.");
        }
        catch (FileNotFoundException)
        {
            return Result.Fail<FileMetadata>("O arquivo selecionado não foi encontrado no computador.");
        }
        catch (PathTooLongException)
        {
            return Result.Fail<FileMetadata>("O caminho do arquivo excede o limite suportado pelo sistema.");
        }
        catch (IOException ex)
        {
            return Result.Fail<FileMetadata>($"Não foi possível acessar o arquivo: {ex.Message}");
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return Result.Fail<FileMetadata>("O caminho informado para o arquivo é inválido.");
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
    public static Result<MeshConfig> LerParametrosArquivo(string? caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho))
            return Result.Fail<MeshConfig>("Nenhum caminho de arquivo válido foi informado.");

        try
        {
            if (Directory.Exists(caminho))
                return Result.Fail<MeshConfig>("Pastas não são suportadas. Selecione um arquivo.");

            // Abre uma única vez e impõe o limite durante a leitura (evita condição de corrida se o arquivo crescer).
            using var fluxo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 4096, FileOptions.SequentialScan);

            var leitura = LerTextoLimitado(fluxo);
            if (!leitura.Success)
                return Result.Fail<MeshConfig>(leitura.Error!);

            var conteudo = leitura.Value!;
            if (string.IsNullOrWhiteSpace(conteudo))
                return Result.Fail<MeshConfig>("O arquivo selecionado não contém dados válidos.");

            var valores = ExtrairParametros(conteudo, out var erroFormato);
            if (valores is not { } campos)
                return Result.Fail<MeshConfig>(erroFormato ??
                    "Não foi possível identificar os parâmetros (nelx, nely, lx, ly) no arquivo selecionado.");

            return ValidarParametros(campos.Nelx, campos.Nely, campos.Lx, campos.Ly);
        }
        catch (UnauthorizedAccessException)
        {
            return Result.Fail<MeshConfig>("Sem permissão para ler o arquivo selecionado.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Result.Fail<MeshConfig>("O arquivo selecionado não está mais disponível no caminho informado.");
        }
        catch (PathTooLongException)
        {
            return Result.Fail<MeshConfig>("O caminho do arquivo excede o limite suportado pelo sistema.");
        }
        catch (IOException ex)
        {
            return Result.Fail<MeshConfig>($"Erro de leitura ao processar o arquivo: {ex.Message}");
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return Result.Fail<MeshConfig>("O caminho informado para o arquivo é inválido.");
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

        if (!DentroDoLimite(config.Nelx) || !DentroDoLimite(config.Nely))
            throw new ArgumentOutOfRangeException(nameof(config),
                $"nelx e nely devem ser inteiros entre 1 e {LimiteElementos}.");

        if (!PositivoFinito(config.Lx) || !PositivoFinito(config.Ly))
            throw new ArgumentOutOfRangeException(nameof(config),
                "Lx e Ly devem ser valores numéricos maiores que zero.");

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

        // Grade: linhas verticais e depois horizontais em uma única série de segmentos (usa Lx/Ly exatos na borda final).
        var segmentosGrade = new List<DataPoint>((config.Nelx + 1 + config.Nely + 1) * 2);
        for (var i = 0; i <= config.Nelx; i++)
        {
            var x = i == config.Nelx ? config.Lx : i * dx;
            segmentosGrade.Add(new DataPoint(x, 0));
            segmentosGrade.Add(new DataPoint(x, config.Ly));
        }

        for (var j = 0; j <= config.Nely; j++)
        {
            var y = j == config.Nely ? config.Ly : j * dy;
            segmentosGrade.Add(new DataPoint(0, y));
            segmentosGrade.Add(new DataPoint(config.Lx, y));
        }

        var grade = new MalhaSegmentSeries(segmentosGrade, OxyColors.Automatic, 1, EdgeRenderingMode.PreferSharpness)
        {
            Tag = PlotSeriesRole.Grade
        };

        // Contorno: um retângulo, desenhado como uma linha única fechada.
        var contorno = CriarLinha(OxyColors.Automatic, 2, 5, EdgeRenderingMode.PreferSharpness);
        contorno.Tag = PlotSeriesRole.Contorno;
        contorno.Points.Add(new DataPoint(0, 0));
        contorno.Points.Add(new DataPoint(config.Lx, 0));
        contorno.Points.Add(new DataPoint(config.Lx, config.Ly));
        contorno.Points.Add(new DataPoint(0, config.Ly));
        contorno.Points.Add(new DataPoint(0, 0));

        // Engaste: linha grossa na borda esquerda.
        var engaste = CriarLinha(OxyColors.Automatic, 5, 2, EdgeRenderingMode.PreferSharpness);
        engaste.Tag = PlotSeriesRole.Engaste;
        engaste.Points.Add(new DataPoint(0, 0));
        engaste.Points.Add(new DataPoint(0, config.Ly));

        // Hachuras: tracinhos inclinados a 45° na borda esquerda (mesmo comprimento em X e Y pela escala 1:1).
        var quantidade = Math.Min(config.Nely, MaxHachuras);
        var passoHachura = config.Ly / quantidade;
        var tamanhoHachura = Math.Min(config.Lx, config.Ly) * 0.03;
        var segmentosHachuras = new List<DataPoint>((quantidade + 1) * 2);
        for (var k = 0; k <= quantidade; k++)
        {
            var y = k == quantidade ? config.Ly : k * passoHachura;
            segmentosHachuras.Add(new DataPoint(0, y));
            segmentosHachuras.Add(new DataPoint(-tamanhoHachura, y - tamanhoHachura));
        }

        var hachuras = new MalhaSegmentSeries(segmentosHachuras, OxyColors.Automatic, 1.5,
            EdgeRenderingMode.PreferGeometricAccuracy)
        {
            Tag = PlotSeriesRole.Hachuras
        };

        // A ordem define o que fica por cima: a grade fica no fundo.
        modelo.Series.Add(grade);
        modelo.Series.Add(contorno);
        modelo.Series.Add(engaste);
        modelo.Series.Add(hachuras);
        ThemeService.ApplyToPlotModel(modelo);

        return modelo;
    }

    // ------------------------------------------------------------------------
    //  4. FUNÇÕES AUXILIARES
    // ------------------------------------------------------------------------

    // ---- Números e textos ----

    private static bool DentroDoLimite(int quantidade)
    {
        return quantidade is >= 1 and <= LimiteElementos;
    }

    private static bool PositivoFinito(double valor)
    {
        return valor > 0 && double.IsFinite(valor);
    }

    // Troca vírgula por ponto (quando existir) e converte usando ponto decimal, independente do idioma do Windows.
    private static bool TryParseNumero(string? texto, out double valor)
    {
        if (string.IsNullOrWhiteSpace(texto))
        {
            valor = 0;
            return false;
        }

        var normalizado = texto.Contains(',') ? texto.Replace(',', '.') : texto;
        return double.TryParse(normalizado, NumberStyles.Float, CultureInfo.InvariantCulture, out valor);
    }

    // Transforma bytes em texto legível. Ex.: 2500000 -> "2,38 MB (2.500.000 bytes)".
    private static string FormatarTamanho(long bytes)
    {
        double valor = bytes;
        var posicao = 0;

        while (valor >= 1024 && posicao < UnidadesTamanho.Length - 1)
        {
            valor /= 1024;
            posicao++;
        }

        var cultura = CultureInfo.CurrentCulture;
        return posicao == 0 ? $"{valor.ToString("N0", cultura)} {UnidadesTamanho[posicao]}" : $"{valor.ToString("N2", cultura)} {UnidadesTamanho[posicao]} ({bytes.ToString("N0", cultura)} bytes)";
    }

    // ---- Leitura segura do arquivo ----

    private static Result<string> LerTextoLimitado(FileStream fluxo)
    {
        if (fluxo.CanSeek)
        {
            switch (fluxo.Length)
            {
                case 0:
                    return Result.Fail<string>(MensagemArquivoVazio);
                case > TamanhoMaximoArquivoBytes:
                    return Result.Fail<string>(MensagemArquivoGrande);
            }
        }

        var tamanhoEstimado = fluxo.CanSeek ? (int)fluxo.Length : 4096;
        using var memoria = new MemoryStream(Math.Min(tamanhoEstimado, TamanhoBufferLeitura));
        var buffer = new byte[Math.Clamp(tamanhoEstimado, 4096, TamanhoBufferLeitura)];
        var primeiroBloco = true;
        var temBomMultibyte = false;

        while (true)
        {
            // No primeiro bloco, lê ao menos 4 bytes (quando disponíveis) para identificar BOM UTF-16/UTF-32.
            var lidos = primeiroBloco
                ? fluxo.ReadAtLeast(buffer, 4, throwOnEndOfStream: false)
                : fluxo.Read(buffer);

            if (lidos == 0)
                break;

            if (memoria.Length + lidos > TamanhoMaximoArquivoBytes)
                return Result.Fail<string>(MensagemArquivoGrande);

            var trecho = buffer.AsSpan(0, lidos);
            if (primeiroBloco)
            {
                primeiroBloco = false;
                temBomMultibyte = TemBomMultibyte(trecho);
            }

            // Rejeita arquivos binários (byte 0x00) logo no primeiro bloco, antes de alocar o buffer completo.
            if (!temBomMultibyte && trecho.Contains((byte)0))
                return Result.Fail<string>(MensagemFormatoBinario);

            if (memoria.Length == 0 && fluxo.CanSeek && tamanhoEstimado > memoria.Capacity)
                memoria.Capacity = tamanhoEstimado;

            memoria.Write(trecho);
        }

        if (memoria.Length == 0)
            return Result.Fail<string>(MensagemArquivoVazio);

        if (!temBomMultibyte)
        {
            var bytes = memoria.GetBuffer().AsSpan(0, (int)memoria.Length);
            if (bytes.StartsWith(Encoding.UTF8.Preamble))
                bytes = bytes[Encoding.UTF8.Preamble.Length..];

            return Result.Ok(Encoding.UTF8.GetString(bytes));
        }

        memoria.Position = 0;
        using var leitor = new StreamReader(memoria, detectEncodingFromByteOrderMarks: true);
        var conteudo = leitor.ReadToEnd();

        return conteudo.Contains('\0') ? Result.Fail<string>(MensagemFormatoBinario) : Result.Ok(conteudo);
    }

    private static bool TemBomMultibyte(ReadOnlySpan<byte> bytes)
    {
        // UTF-16 LE (FF FE), UTF-16 BE (FE FF), UTF-32 LE (FF FE 00 00) e UTF-32 BE (00 00 FE FF).
        return (bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF)))
               || (bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF);
    }

    // ---- Extração dos parâmetros do texto do arquivo ----

    // Tenta os três formatos, na ordem: JSON, chave=valor, valores delimitados.
    private static ParametrosTexto? ExtrairParametros(string conteudo, out string? erroFormato)
    {
        erroFormato = null;
        var texto = conteudo.AsSpan().Trim();

        if (!texto.StartsWith('{'))
            return LerChaveValor(texto) ?? LerDelimitado(texto);

        var viaJson = LerJson(conteudo, out var jsonMalformado);
        if (viaJson is not null)
            return viaJson;

        var alternativo = LerChaveValor(texto) ?? LerDelimitado(texto);
        if (alternativo is null && jsonMalformado)
            erroFormato =
                "O arquivo JSON selecionado possui sintaxe inválida. Verifique chaves, vírgulas e os campos nelx, nely, lx e ly.";

        return alternativo;
    }

    private static ParametrosTexto? LerJson(string json, out bool jsonMalformado)
    {
        jsonMalformado = false;
        try
        {
            using var documento = JsonDocument.Parse(json, OpcoesJsonLeitura);
            if (documento.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            var campos = new ParametrosTexto();
            foreach (var propriedade in documento.RootElement.EnumerateObject())
            {
                if (!EhChaveParametro(propriedade.Name))
                    continue;

                // Evita converter objetos/vetores gigantes para string; só números e textos podem ser válidos.
                var valorTexto = propriedade.Value.ValueKind switch
                {
                    JsonValueKind.Number => propriedade.Value.GetRawText(),
                    JsonValueKind.String => propriedade.Value.GetString() ?? string.Empty,
                    _ => string.Empty
                };
                campos.DefinirSeConhecida(propriedade.Name, valorTexto);
            }

            return campos.Completo ? campos : null;
        }
        catch (JsonException)
        {
            jsonMalformado = true;
            return null;
        }
    }

    // Aceita "nelx=60", "nelx: 60", comentários inline (# ou //) e vários por linha separados por ";".
    private static ParametrosTexto? LerChaveValor(ReadOnlySpan<char> texto)
    {
        var campos = new ParametrosTexto();
        foreach (var linhaBruta in texto.EnumerateLines())
        {
            var linha = RemoverComentario(linhaBruta);
            if (linha.IsEmpty)
                continue;

            var restante = linha;
            while (!restante.IsEmpty)
            {
                var fimTrecho = restante.IndexOf(';');
                var trecho = (fimTrecho < 0 ? restante : restante[..fimTrecho]).Trim();
                restante = fimTrecho < 0 ? default : restante[(fimTrecho + 1)..];

                var posicaoSeparador = trecho.IndexOfAny('=', ':');
                if (posicaoSeparador <= 0)
                    continue;

                var chave = trecho[..posicaoSeparador].Trim();
                if (!EhChaveParametro(chave))
                    continue;

                var valor = trecho[(posicaoSeparador + 1)..].Trim();
                campos.DefinirSeConhecida(chave, valor.ToString());
            }
        }

        return campos.Completo ? campos : null;
    }

    // Aceita exatamente quatro valores, na ordem nelx, nely, lx, ly.
    private static ParametrosTexto? LerDelimitado(ReadOnlySpan<char> texto)
    {
        // Descobre se alguma linha útil usa ";" (mais de 4 linhas com conteúdo já indica excesso de valores).
        var usaPontoEVirgula = false;
        var linhasComConteudo = 0;
        foreach (var linhaBruta in texto.EnumerateLines())
        {
            var linha = RemoverComentario(linhaBruta);
            if (linha.IsEmpty)
                continue;

            if (!linha.ContainsAnyExcept(TodosSeparadores))
                continue;

            if (linha.Contains(';'))
                usaPontoEVirgula = true;

            if (++linhasComConteudo > 4)
                return null;
        }

        if (linhasComConteudo == 0)
            return null;

        var campos = new ParametrosTexto();
        var encontrados = 0;
        foreach (var linhaBruta in texto.EnumerateLines())
        {
            var linha = RemoverComentario(linhaBruta);
            if (linha.IsEmpty)
                continue;

            // Com ";" no texto, só ele e as quebras de linha separam os valores (assim "1,5" continua sendo um número).
            var restante = linha;
            while (!restante.IsEmpty)
            {
                var pos = usaPontoEVirgula
                    ? restante.IndexOf(';')
                    : restante.IndexOfAny(SeparadoresPadrao);
                var trecho = (pos < 0 ? restante : restante[..pos]).Trim();
                restante = pos < 0 ? default : restante[(pos + 1)..];

                if (trecho.IsEmpty)
                    continue;
                if (encontrados == 4)
                    return null;

                campos.DefinirPorIndice(encontrados++, trecho.ToString());
            }
        }

        return encontrados == 4 ? campos : null;
    }

    private static bool EhChaveParametro(ReadOnlySpan<char> chave)
    {
        return chave.Equals("nelx", StringComparison.OrdinalIgnoreCase)
               || chave.Equals("nely", StringComparison.OrdinalIgnoreCase)
               || chave.Equals("lx", StringComparison.OrdinalIgnoreCase)
               || chave.Equals("ly", StringComparison.OrdinalIgnoreCase);
    }

    private static ReadOnlySpan<char> RemoverComentario(ReadOnlySpan<char> linha)
    {
        var posHash = linha.IndexOf('#');
        var posBarras = linha.IndexOf("//", StringComparison.Ordinal);
        var corte = (posHash >= 0, posBarras >= 0) switch
        {
            (true, true) => Math.Min(posHash, posBarras),
            (true, false) => posHash,
            (false, true) => posBarras,
            _ => -1
        };
        return (corte < 0 ? linha : linha[..corte]).Trim();
    }

    private struct ParametrosTexto
    {
        public string? Nelx;
        public string? Nely;
        public string? Lx;
        public string? Ly;

        public readonly bool Completo => Nelx is not null && Nely is not null && Lx is not null && Ly is not null;

        public void DefinirSeConhecida(ReadOnlySpan<char> chave, string valor)
        {
            if (chave.Equals("nelx", StringComparison.OrdinalIgnoreCase)) Nelx = valor;
            else if (chave.Equals("nely", StringComparison.OrdinalIgnoreCase)) Nely = valor;
            else if (chave.Equals("lx", StringComparison.OrdinalIgnoreCase)) Lx = valor;
            else if (chave.Equals("ly", StringComparison.OrdinalIgnoreCase)) Ly = valor;
        }

        public void DefinirPorIndice(int indice, string valor)
        {
            switch (indice)
            {
                case 0: Nelx = valor; break;
                case 1: Nely = valor; break;
                case 2: Lx = valor; break;
                case 3: Ly = valor; break;
            }
        }
    }

    // ---- Peças do gráfico ----

    private static MalhaLineSeries CriarLinha(OxyColor cor, double espessura, int capacidadePontos,
        EdgeRenderingMode modoRenderizacao = EdgeRenderingMode.Automatic)
    {
        return new MalhaLineSeries
        {
            Color = cor,
            StrokeThickness = espessura,
            EdgeRenderingMode = modoRenderizacao,
            Points = { Capacity = capacidadePontos }
        };
    }

    private sealed class MalhaLineSeries : LineSeries
    {
        public override TrackerHitResult? GetNearestPoint(ScreenPoint point, bool interpolate)
        {
            return null;
        }
    }

    internal static LinearAxis CriarEixo(AxisPosition posicao, string titulo)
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