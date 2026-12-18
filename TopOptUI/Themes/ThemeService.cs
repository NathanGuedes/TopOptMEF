using System.Diagnostics;
using System.IO;
using System.Security;
using System.Windows;
using Microsoft.Win32;

namespace TopOptUI.Themes;

public enum AppTheme
{
    System,
    Light,
    Dark
}

// Gerencia o tema ativo do aplicativo (Sistema, Claro ou Escuro), trocando o ResourceDictionary
// em Application.Resources.MergedDictionaries e reagindo a mudanças do tema do Windows.
public static class ThemeService
{
    private const string CaminhoRegistroPersonalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string ChaveAppsUseLightTheme = "AppsUseLightTheme";
    private const string UriClaro = "Themes/Light.xaml";
    private const string UriEscuro = "Themes/Dark.xaml";

    private static ResourceDictionary? _dicionarioAtual;
    private static bool _observandoSistema;

    public static AppTheme CurrentTheme { get; private set; } = AppTheme.System;

    public static bool IsDarkActive { get; private set; }

    public static event EventHandler? ThemeChanged;

    public static void Apply(AppTheme theme)
    {
        CurrentTheme = theme;
        AtualizarObservadorSistema(theme == AppTheme.System);
        AplicarEfetivo(ResolveIsDark(theme, ReadSystemPrefersDark()));
    }

    public static void Shutdown()
    {
        AtualizarObservadorSistema(false);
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

    private static void AplicarEfetivo(bool usarEscuro)
    {
        var mudou = IsDarkActive != usarEscuro || _dicionarioAtual is null;
        IsDarkActive = usarEscuro;

        var app = Application.Current;
        if (app is not null && mudou)
        {
            var merged = app.Resources.MergedDictionaries;
            var novo = new ResourceDictionary
            {
                Source = new Uri(usarEscuro ? UriEscuro : UriClaro, UriKind.Relative)
            };

            var indiceExistente = EncontrarIndiceDicionarioTema(merged);
            if (indiceExistente >= 0)
                merged[indiceExistente] = novo;
            else
                merged.Insert(0, novo);

            _dicionarioAtual = novo;
        }

        if (mudou)
            ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    private static int EncontrarIndiceDicionarioTema(IList<ResourceDictionary> dicionarios)
    {
        for (var i = 0; i < dicionarios.Count; i++)
        {
            var dic = dicionarios[i];
            if (ReferenceEquals(dic, _dicionarioAtual))
                return i;

            var origem = dic.Source?.OriginalString;
            if (origem is not null &&
                (origem.EndsWith(UriClaro, StringComparison.OrdinalIgnoreCase) ||
                 origem.EndsWith(UriEscuro, StringComparison.OrdinalIgnoreCase)))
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
