using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using TopOptUI.Themes;

namespace TopOptUI.Tests;

internal static class WpfStaRunner
{
    private static readonly BlockingCollection<ItemTrabalho> Fila = new();
    private static readonly Thread ThreadSta = IniciarThreadSta();

    public static void Run(Func<Task> acaoAssincrona)
    {
        _ = ThreadSta;
        using var concluido = new ManualResetEventSlim(false);
        var item = new ItemTrabalho(acaoAssincrona, concluido);
        Fila.Add(item);
        concluido.Wait();
        item.Erro?.Throw();
    }

    private static Thread IniciarThreadSta()
    {
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/TopOptUI;component/Themes/Light.xaml", UriKind.Absolute)
            });
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/TopOptUI;component/Themes/Styles.xaml", UriKind.Absolute)
            });
            ThemeService.Apply(AppTheme.Light, persist: false);

            foreach (var item in Fila.GetConsumingEnumerable())
            {
                try
                {
                    var quadro = new DispatcherFrame();
                    _ = ExecutarNoQuadroAsync(item, quadro);
                    Dispatcher.PushFrame(quadro);
                }
                finally
                {
                    item.Concluido.Set();
                }
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        return thread;
    }

    private static async Task ExecutarNoQuadroAsync(ItemTrabalho item, DispatcherFrame quadro)
    {
        try
        {
            await item.Acao();
        }
        catch (Exception ex)
        {
            item.Erro = ExceptionDispatchInfo.Capture(ex);
        }
        finally
        {
            quadro.Continue = false;
        }
    }

    private sealed class ItemTrabalho(Func<Task> acao, ManualResetEventSlim concluido)
    {
        public Func<Task> Acao { get; } = acao;
        public ManualResetEventSlim Concluido { get; } = concluido;
        public ExceptionDispatchInfo? Erro { get; set; }
    }
}
