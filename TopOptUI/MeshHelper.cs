using System.Globalization;
using System.IO;
using System.Text.Json;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;

namespace TopOptUI;

/// <summary>
///     Representa o conjunto validado de parâmetros geométricos e de discretização utilizados na geração da malha 2D.
/// </summary>
/// <param name="Nelx">
///     Quantidade de elementos finitos ao longo do eixo horizontal (X), limitada ao máximo permitido pelo
///     domínio.
/// </param>
/// <param name="Nely">
///     Quantidade de elementos finitos ao longo do eixo vertical (Y), limitada ao máximo permitido pelo
///     domínio.
/// </param>
/// <param name="Lx">Comprimento físico total do domínio estrutural na direção X.</param>
/// <param name="Ly">Altura/largura física total do domínio estrutural na direção Y.</param>
public sealed record MeshConfig(int Nelx, int Nely, double Lx, double Ly);

/// <summary>
///     Encapsula os metadados de exibição de um arquivo selecionado pelo usuário para posterior geração da malha.
/// </summary>
/// <param name="FullPath">Caminho absoluto do arquivo no sistema local, utilizado na leitura sob demanda.</param>
/// <param name="Name">Nome do arquivo com extensão exibido no cartão de seleção da interface.</param>
/// <param name="Extension">Extensão do arquivo ou indicador textual quando ausente.</param>
/// <param name="FormattedSize">Tamanho legível formatado conforme a cultura atual do sistema.</param>
public sealed record FileMetadata(string FullPath, string Name, string Extension, string FormattedSize);

/// <summary>
///     Encapsula o desfecho padronizado de operações de validação e leitura sem propagar falhas de negócio como exceções.
/// </summary>
/// <typeparam name="T">Tipo do valor produzido quando a operação é bem-sucedida.</typeparam>
/// <param name="Success">Indica se a validação ou leitura foi concluída sem erros.</param>
/// <param name="Value">
///     Instância resultante quando <paramref name="Success" /> é <see langword="true" />; caso contrário,
///     <see langword="null" />.
/// </param>
/// <param name="Error">Mensagem descritiva pronta para exibição nos banners de erro da interface.</param>
public sealed record Result<T>(bool Success, T? Value, string? Error)
{
    /// <summary>
    ///     Cria um resultado bem-sucedido transportando o valor validado.
    /// </summary>
    /// <param name="value">Objeto produzido pela operação.</param>
    /// <returns>Instância de <see cref="Result{T}" /> sinalizando sucesso.</returns>
    public static Result<T> Ok(T value)
    {
        return new Result<T>(true, value, null);
    }

    /// <summary>
    ///     Cria um resultado de falha contendo a mensagem de diagnóstico para o usuário.
    /// </summary>
    /// <param name="error">Descrição clara do motivo da falha ou validação.</param>
    /// <returns>Instância de <see cref="Result{T}" /> sinalizando erro.</returns>
    public static Result<T> Fail(string error)
    {
        return new Result<T>(false, default, error);
    }
}

/// <summary>
///     Centraliza as regras de validação de entrada, leitura de arquivos e construção do modelo gráfico da malha no
///     OxyPlot.
/// </summary>
public static class MeshHelper
{
    private const int LimiteElementos = 500;
    private const int MaxHachuras = 20;
    private const long TamanhoMaximoArquivoBytes = 10 * 1024 * 1024;

    /// <summary>
    ///     Converte e valida os parâmetros textuais da malha informados na interface ou extraídos de arquivo.
    /// </summary>
    /// <param name="nelxTxt">Representação textual do número de elementos no eixo X.</param>
    /// <param name="nelyTxt">Representação textual do número de elementos no eixo Y.</param>
    /// <param name="lxTxt">Representação textual do comprimento físico X (aceita vírgula ou ponto decimal).</param>
    /// <param name="lyTxt">Representação textual da largura física Y (aceita vírgula ou ponto decimal).</param>
    /// <returns>Resultado contendo a configuração validada ou a mensagem de erro específica para exibição na aba.</returns>
    /// <remarks>
    ///     A validação impõe o limite máximo de 500 elementos por eixo para evitar degradação de renderização no gráfico
    ///     e normaliza separadores decimais antes do parsing em cultura invariante.
    /// </remarks>
    public static Result<MeshConfig> ValidarParametros(string? nelxTxt, string? nelyTxt, string? lxTxt, string? lyTxt)
    {
        if (!int.TryParse((nelxTxt ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var nelx) ||
            !int.TryParse((nelyTxt ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var nely) ||
            nelx < 1 || nely < 1 || nelx > LimiteElementos || nely > LimiteElementos)
            return Result<MeshConfig>.Fail($"Informe inteiros entre 1 e {LimiteElementos} para nelx e nely.");

        if (!TryParseNumero(lxTxt, out var lx) || !TryParseNumero(lyTxt, out var ly) ||
            !PositivoFinito(lx) || !PositivoFinito(ly))
            return Result<MeshConfig>.Fail(
                "Informe valores numéricos maiores que zero para o comprimento (Lx) e a largura (Ly).");

        return Result<MeshConfig>.Ok(new MeshConfig(nelx, nely, lx, ly));
    }

    /// <summary>
    ///     Inspeciona o sistema de arquivos para validar a existência do arquivo e extrair seus metadados sem abrir seu
    ///     conteúdo.
    /// </summary>
    /// <param name="caminho">Caminho completo obtido via seletor nativo ou operação de arrastar e soltar.</param>
    /// <returns>Metadados prontos para exibição no cartão de arquivo selecionado ou mensagem de falha amigável.</returns>
    /// <remarks>
    ///     Mantém a regra de negócio de não interpretar nem carregar o conteúdo do arquivo durante a etapa de seleção.
    /// </remarks>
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
            return Result<FileMetadata>.Ok(new FileMetadata(info.FullName, info.Name, extensao,
                FormatarTamanho(info.Length)));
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
    ///     Lê o conteúdo do arquivo selecionado sob demanda e extrai os parâmetros da malha para validação.
    /// </summary>
    /// <param name="caminho">Caminho absoluto do arquivo previamente selecionado na aba de envio.</param>
    /// <returns>
    ///     Configuração de malha validada ou mensagem indicando erro de acesso, formato binário ou ausência de
    ///     parâmetros.
    /// </returns>
    /// <remarks>
    ///     Suporta arquivos de texto estruturados até 10 MB nos formatos JSON, pares chave=valor (ou chave:valor)
    ///     e quatro valores delimitados por espaço, tabulação, vírgula ou ponto e vírgula, delegando a validação final a
    ///     <see cref="ValidarParametros" />.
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

            if (conteudo.Contains('\0'))
                return Result<MeshConfig>.Fail(
                    "Formato binário não suportado. Utilize um arquivo de texto estruturado (JSON, chave=valor ou valores delimitados).");

            if (!TentarExtrairParametros(conteudo, out var nelx, out var nely, out var lx, out var ly))
                return Result<MeshConfig>.Fail(
                    "Não foi possível identificar os parâmetros (nelx, nely, lx, ly) no arquivo selecionado.");

            return ValidarParametros(nelx, nely, lx, ly);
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

    /// <summary>
    ///     Constrói o modelo cartesiano do OxyPlot representando a grade da malha, o contorno do domínio e o engaste esquerdo.
    /// </summary>
    /// <param name="config">Parâmetros físicos e de discretização validados para o domínio.</param>
    /// <returns>Instância configurada de <see cref="PlotModel" /> pronta para atribuição ao <c>PlotView</c>.</returns>
    /// <exception cref="ArgumentNullException">Lançada quando <paramref name="config" /> for <see langword="null" />.</exception>
    public static PlotModel CriarModeloMalha(MeshConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var dx = config.Lx / config.Nelx;
        var dy = config.Ly / config.Nely;

        var modelo = new PlotModel
        {
            Title = $"Malha ({config.Nelx} × {config.Nely} elementos) — {config.Lx:G4} × {config.Ly:G4}",
            PlotType = PlotType.Cartesian
        };

        modelo.Axes.Add(Eixo(AxisPosition.Bottom, "x"));
        modelo.Axes.Add(Eixo(AxisPosition.Left, "y"));

        var malha = Linha(OxyColors.LightGray, 1);
        for (var i = 0; i <= config.Nelx; i++) Segmento(malha, i * dx, 0, i * dx, config.Ly);
        for (var j = 0; j <= config.Nely; j++) Segmento(malha, 0, j * dy, config.Lx, j * dy);

        var contorno = Linha(OxyColors.Black, 2);
        foreach (var (x, y) in new[] { (0.0, 0.0), (config.Lx, 0), (config.Lx, config.Ly), (0, config.Ly), (0, 0) })
            contorno.Points.Add(new DataPoint(x, y));

        var engaste = Linha(OxyColors.Firebrick, 5);
        Segmento(engaste, 0, 0, 0, config.Ly);

        var hachuras = Linha(OxyColors.Firebrick, 1.5);
        var n = Math.Min(config.Nely, MaxHachuras);
        for (var k = 0; k <= n; k++)
        {
            var y = k * config.Ly / n;
            Segmento(hachuras, 0, y, -config.Lx * 0.02, y - config.Ly * 0.02);
        }

        modelo.Series.Add(malha);
        modelo.Series.Add(contorno);
        modelo.Series.Add(engaste);
        modelo.Series.Add(hachuras);
        return modelo;
    }

    private static bool TryParseNumero(string? t, out double v)
    {
        return double.TryParse((t ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture,
            out v);
    }

    private static bool PositivoFinito(double v)
    {
        return v > 0 && !double.IsNaN(v) && !double.IsInfinity(v);
    }

    private static string FormatarTamanho(long bytes)
    {
        string[] unidades = ["B", "KB", "MB", "GB", "TB"];
        double valor = bytes;
        var idx = 0;

        while (valor >= 1024 && idx < unidades.Length - 1)
        {
            valor /= 1024;
            idx++;
        }

        var ci = CultureInfo.CurrentCulture;
        return idx == 0
            ? $"{valor.ToString("N0", ci)} {unidades[idx]}"
            : $"{valor.ToString("N2", ci)} {unidades[idx]} ({bytes.ToString("N0", ci)} bytes)";
    }

    private static bool TentarExtrairParametros(string conteudo, out string? nelx, out string? nely, out string? lx,
        out string? ly)
    {
        var texto = conteudo.Trim();
        if (texto.StartsWith('{') && TentarJson(texto, out nelx, out nely, out lx, out ly)) return true;

        return TentarChaveValor(texto, out nelx, out nely, out lx, out ly) ||
               TentarDelimitado(texto, out nelx, out nely, out lx, out ly);
    }

    private static bool TentarJson(string json, out string? nelx, out string? nely, out string? lx, out string? ly)
    {
        nelx = nely = lx = ly = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;

            var mapa = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in doc.RootElement.EnumerateObject()) mapa[prop.Name] = prop.Value.ToString();

            return LerMapa(mapa, out nelx, out nely, out lx, out ly);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TentarChaveValor(string texto, out string? nelx, out string? nely, out string? lx,
        out string? ly)
    {
        nelx = nely = lx = ly = null;
        var mapa = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var trecho in texto.Split(['\r', '\n', ';'],
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (trecho.StartsWith('#') || trecho.StartsWith("//", StringComparison.Ordinal)) continue;
            var sep = trecho.IndexOfAny(['=', ':']);
            if (sep <= 0) continue;

            var chave = trecho[..sep].Trim();
            var valor = trecho[(sep + 1)..].Trim();
            if (!string.IsNullOrEmpty(chave)) mapa[chave] = valor;
        }

        return LerMapa(mapa, out nelx, out nely, out lx, out ly);
    }

    private static bool TentarDelimitado(string texto, out string? nelx, out string? nely, out string? lx,
        out string? ly)
    {
        nelx = nely = lx = ly = null;
        var linhas = texto
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !l.StartsWith('#') && !l.StartsWith("//", StringComparison.Ordinal))
            .ToArray();

        if (linhas.Length == 0) return false;

        var tudo = string.Join(' ', linhas);
        var tokens = tudo.Contains(';')
            ? tudo.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : tudo.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (tokens.Length != 4) return false;

        nelx = tokens[0];
        nely = tokens[1];
        lx = tokens[2];
        ly = tokens[3];
        return true;
    }

    private static bool LerMapa(IReadOnlyDictionary<string, string> mapa, out string? nelx, out string? nely,
        out string? lx, out string? ly)
    {
        return mapa.TryGetValue("nelx", out nelx) &
               mapa.TryGetValue("nely", out nely) &
               mapa.TryGetValue("lx", out lx) &
               mapa.TryGetValue("ly", out ly);
    }

    private static LineSeries Linha(OxyColor cor, double espessura)
    {
        return new LineSeries { Color = cor, StrokeThickness = espessura };
    }

    private static void Segmento(LineSeries s, double x1, double y1, double x2, double y2)
    {
        s.Points.Add(new DataPoint(x1, y1));
        s.Points.Add(new DataPoint(x2, y2));
        s.Points.Add(DataPoint.Undefined);
    }

    private static LinearAxis Eixo(AxisPosition pos, string titulo)
    {
        return new LinearAxis
        {
            Position = pos,
            Title = titulo,
            MinimumPadding = 0.05,
            MaximumPadding = 0.05
        };
    }
}