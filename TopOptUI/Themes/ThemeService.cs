using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using OxyPlot;
using OxyPlot.Series;

namespace TopOptUI.Themes;

public enum AppTheme
{
    System,
    Light,
    Dark
}

internal enum PlotSeriesRole
{
    MalhaMsh,
    Grade,
    Contorno,
    Engaste,
    Hachuras
}

// Gerencia o tema ativo do aplicativo (Sistema, Claro ou Escuro), trocando o ResourceDictionary
// em Application.Resources.MergedDictionaries e reagindo a mudanças do tema do Windows.
public static class ThemeService
{
    private const string CaminhoRegistroPersonalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string ChaveAppsUseLightTheme = "AppsUseLightTheme";
    private const string SufixoClaro = "Themes/Light.xaml";
    private const string SufixoEscuro = "Themes/Dark.xaml";
    private const string UriClaro = $"pack://application:,,,/TopOptUI;component/{SufixoClaro}";
    private const string UriEscuro = $"pack://application:,,,/TopOptUI;component/{SufixoEscuro}";
    private const long TamanhoMaximoConfigBytes = 64 * 1024;
    private static readonly JsonSerializerOptions OpcoesJson = new() { WriteIndented = true };

    private static ResourceDictionary? _dicionarioAtual;
    private static volatile PlotThemePalette? _plotPalette;
    private static bool _observandoSistema;

    public static AppTheme CurrentTheme { get; private set; } = AppTheme.System;

    public static bool IsDarkActive { get; private set; }

    public static event EventHandler? ThemeChanged;

    public static string DefaultSettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TopOptUI",
            "settings.json");

    public static void Initialize()
    {
        Apply(LoadSavedTheme(), persist: false);
    }

    public static void Apply(AppTheme theme, bool persist = true)
    {
        var escolhaMudou = CurrentTheme != theme;
        CurrentTheme = theme;
        AtualizarObservadorSistema(theme == AppTheme.System);
        var efetivoMudou = AplicarEfetivo(ResolveIsDark(theme, ReadSystemPrefersDark()));

        if (persist)
            SaveTheme(theme);

        if (escolhaMudou && !efetivoMudou)
            ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    public static AppTheme LoadSavedTheme(string? caminho = null)
    {
        var arquivo = caminho ?? DefaultSettingsPath;
        try
        {
            if (!File.Exists(arquivo))
                return AppTheme.System;

            var info = new FileInfo(arquivo);
            if (info.Length == 0 || info.Length > TamanhoMaximoConfigBytes)
                return AppTheme.System;

            using var fluxo = File.OpenRead(arquivo);
            using var doc = JsonDocument.Parse(fluxo);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("theme", out var prop) ||
                prop.ValueKind != JsonValueKind.String)
                return AppTheme.System;

            var texto = prop.GetString();
            if (string.Equals(texto, "System", StringComparison.OrdinalIgnoreCase))
                return AppTheme.System;
            if (string.Equals(texto, "Light", StringComparison.OrdinalIgnoreCase))
                return AppTheme.Light;
            if (string.Equals(texto, "Dark", StringComparison.OrdinalIgnoreCase))
                return AppTheme.Dark;

            return AppTheme.System;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or ArgumentException or NotSupportedException)
        {
            Trace.TraceWarning($"Falha ao ler configuração de tema; usando Sistema. ({ex.Message})");
            return AppTheme.System;
        }
    }

    public static void SaveTheme(AppTheme theme, string? caminho = null)
    {
        var arquivo = caminho ?? DefaultSettingsPath;
        try
        {
            var pasta = Path.GetDirectoryName(arquivo);
            if (!string.IsNullOrEmpty(pasta))
                Directory.CreateDirectory(pasta);

            var json = JsonSerializer.Serialize(new ThemeConfig(theme.ToString()), OpcoesJson);
            File.WriteAllText(arquivo, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            Trace.TraceWarning($"Falha ao salvar configuração de tema. ({ex.Message})");
        }
    }

    public static void Shutdown()
    {
        AtualizarObservadorSistema(false);
    }

    internal static void ApplyToPlotModel(PlotModel? modelo)
    {
        if (modelo is null)
            return;

        var paleta = ObterPaletaPlot();
        if (paleta is null)
            return;

        modelo.Background = paleta.PlotBackground;
        modelo.PlotAreaBackground = paleta.PlotBackground;
        modelo.PlotAreaBorderColor = paleta.PlotAxisLine;
        modelo.PlotAreaBorderThickness = new OxyThickness(1);
        modelo.TextColor = paleta.TextPrimary;
        modelo.TitleColor = paleta.TextPrimary;
        modelo.SelectionColor = paleta.PlotNodeSelected;

        foreach (var eixo in modelo.Axes)
        {
            eixo.TextColor = paleta.TextSecondary;
            eixo.TitleColor = paleta.TextBody;
            eixo.TicklineColor = paleta.PlotAxisLine;
            eixo.AxislineColor = paleta.PlotAxisLine;
            eixo.AxislineThickness = 1;
            eixo.MajorGridlineColor = paleta.PlotGridlineMajor;
            eixo.MinorGridlineColor = paleta.PlotGridlineMinor;
            eixo.MajorGridlineThickness = 1;
            eixo.MinorGridlineThickness = 0.75;
            eixo.ExtraGridlineColor = paleta.PlotGridlineMajor;
        }

        foreach (var serie in modelo.Series)
        {
            if (serie is MalhaNodeSeries serieNos)
            {
                AplicarPaletaNos(serieNos, paleta);
                continue;
            }

            if (serie.Tag is not PlotSeriesRole papel)
                continue;

            var cor = papel switch
            {
                PlotSeriesRole.MalhaMsh => paleta.PlotMeshEdge,
                PlotSeriesRole.Grade => paleta.PlotGrid,
                PlotSeriesRole.Contorno => paleta.PlotContour,
                PlotSeriesRole.Engaste or PlotSeriesRole.Hachuras => paleta.PlotBoundaryCondition,
                _ => OxyColors.Automatic
            };

            if (serie is MalhaSegmentSeries serieSeg)
                serieSeg.Color = cor;
            else if (serie is LineSeries serieLinha)
                serieLinha.Color = cor;
        }
    }

    internal static void ApplyToNodeSeries(MalhaNodeSeries? serieNos)
    {
        if (serieNos is null)
            return;

        var paleta = ObterPaletaPlot();
        if (paleta is not null)
            AplicarPaletaNos(serieNos, paleta);
    }

    public static bool ResolveIsDark(AppTheme theme, bool systemPrefersDark)
    {
        return theme switch
        {
            AppTheme.Dark => true,
            AppTheme.Light => false,
            _ => systemPrefersDark
        };
    }

    public static bool ReadSystemPrefersDark()
    {
        try
        {
            using var chave = Registry.CurrentUser.OpenSubKey(CaminhoRegistroPersonalize);
            var valor = chave?.GetValue(ChaveAppsUseLightTheme);
            return valor is int numero && numero == 0;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException
                                       or ObjectDisposedException)
        {
            Trace.TraceWarning($"Falha ao ler tema do Windows no Registro; usando claro. ({ex.Message})");
            return false;
        }
    }

    private static bool AplicarEfetivo(bool usarEscuro)
    {
        var mudou = IsDarkActive != usarEscuro || _dicionarioAtual is null;
        IsDarkActive = usarEscuro;

        var app = Application.Current;
        if (app is not null && mudou)
        {
            var merged = app.Resources.MergedDictionaries;
            var novo = new ResourceDictionary
            {
                Source = new Uri(usarEscuro ? UriEscuro : UriClaro, UriKind.Absolute)
            };

            var indiceExistente = EncontrarIndiceDicionarioTema(merged);
            if (indiceExistente >= 0)
                merged[indiceExistente] = novo;
            else
                merged.Insert(0, novo);

            _dicionarioAtual = novo;
            _plotPalette = ExtrairPaletaPlot(novo);
        }

        if (mudou)
            ThemeChanged?.Invoke(null, EventArgs.Empty);

        return mudou;
    }

    private static PlotThemePalette? ObterPaletaPlot()
    {
        if (_plotPalette is { } existente)
            return existente;

        var app = Application.Current;
        if (app is not null && app.Dispatcher.CheckAccess())
        {
            var extraida = ExtrairPaletaPlot(app.Resources);
            _plotPalette = extraida;
            return extraida;
        }

        return null;
    }

    private static void AplicarPaletaNos(MalhaNodeSeries serieNos, PlotThemePalette paleta)
    {
        serieNos.NodeColor = paleta.PlotNode;
        serieNos.SelectedNodeColor = paleta.PlotNodeSelected;
        serieNos.SelectedNodeBorderColor = paleta.PlotNodeSelectedBorder;
    }

    private static PlotThemePalette ExtrairPaletaPlot(ResourceDictionary recursos)
    {
        return new PlotThemePalette(
            LerOxyColor(recursos, "PlotBackground"),
            LerOxyColor(recursos, "TextPrimary"),
            LerOxyColor(recursos, "TextBody"),
            LerOxyColor(recursos, "TextSecondary"),
            LerOxyColor(recursos, "PlotMeshEdge"),
            LerOxyColor(recursos, "PlotGrid"),
            LerOxyColor(recursos, "PlotGridlineMajor"),
            LerOxyColor(recursos, "PlotGridlineMinor"),
            LerOxyColor(recursos, "PlotContour"),
            LerOxyColor(recursos, "PlotBoundaryCondition"),
            LerOxyColor(recursos, "PlotAxisLine"),
            LerOxyColor(recursos, "PlotNode"),
            LerOxyColor(recursos, "PlotNodeSelected"),
            LerOxyColor(recursos, "PlotNodeSelectedBorder"));
    }

    private static OxyColor LerOxyColor(ResourceDictionary recursos, string chave)
    {
        if (recursos[chave] is SolidColorBrush brush)
        {
            var c = brush.Color;
            return OxyColor.FromArgb(c.A, c.R, c.G, c.B);
        }

        Trace.TraceWarning($"Token de tema '{chave}' não encontrado para o OxyPlot.");
        return OxyColors.Automatic;
    }

    private sealed record ThemeConfig(string theme);

    // Snapshot imutável de OxyColor (struct puro) para uso seguro em threads de fundo como Task.Run.
    private sealed record PlotThemePalette(
        OxyColor PlotBackground,
        OxyColor TextPrimary,
        OxyColor TextBody,
        OxyColor TextSecondary,
        OxyColor PlotMeshEdge,
        OxyColor PlotGrid,
        OxyColor PlotGridlineMajor,
        OxyColor PlotGridlineMinor,
        OxyColor PlotContour,
        OxyColor PlotBoundaryCondition,
        OxyColor PlotAxisLine,
        OxyColor PlotNode,
        OxyColor PlotNodeSelected,
        OxyColor PlotNodeSelectedBorder);

    private static int EncontrarIndiceDicionarioTema(Collection<ResourceDictionary> dicionarios)
    {
        for (var i = 0; i < dicionarios.Count; i++)
        {
            var dic = dicionarios[i];
            if (ReferenceEquals(dic, _dicionarioAtual))
                return i;

            var origem = dic.Source?.OriginalString;
            if (origem is not null &&
                (origem.EndsWith(SufixoClaro, StringComparison.OrdinalIgnoreCase) ||
                 origem.EndsWith(SufixoEscuro, StringComparison.OrdinalIgnoreCase)))
                return i;
        }

        return -1;
    }

    private static void AtualizarObservadorSistema(bool ativar)
    {
        if (ativar == _observandoSistema)
            return;

        if (ativar)
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        else
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

        _observandoSistema = ativar;
    }

    private static void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General || CurrentTheme != AppTheme.System)
            return;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            AplicarEfetivo(ReadSystemPrefersDark());
        else
            dispatcher.BeginInvoke(() => AplicarEfetivo(ReadSystemPrefersDark()));
    }
}
