using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using Xunit;

namespace TopOptUI.Tests;

public sealed class MainWindowRegressionTests : IDisposable
{
    private readonly string _pastaTemp;

    public MainWindowRegressionTests()
    {
        _pastaTemp = Path.Combine(Path.GetTempPath(), $"TopOptUI_UiTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_pastaTemp);
    }

    public void Dispose()
    {
        if (Directory.Exists(_pastaTemp))
            Directory.Delete(_pastaTemp, recursive: true);
    }

    [Fact]
    public void GerarMalhaArquivoAsync_EnquantoProcessa_BloqueiaMenusERemoverArquivoSemCrash()
    {
        var caminhoMsh = CriarMshGrande("grande.msh", lados: 60);

        WpfStaRunner.Run(async () =>
        {
            var janela = new MainWindow();
            Task? tarefaGerar = null;
            try
            {
                SelecionarArquivoInterno(janela, caminhoMsh);

                tarefaGerar = InvocarTarefaPrivada(janela, "GerarMalhaArquivoAsync");

                // Menus e Aba 1 devem ficar bloqueados imediatamente ao iniciar o processamento assíncrono.
                Assert.False(janela.MenuRemoverArquivo.IsEnabled);
                Assert.False(janela.MenuGerarMalha.IsEnabled);
                Assert.False(janela.BtnGerarMalhaParametros.IsEnabled);

                // Mesmo que ExecutarRemoverArquivo seja chamado durante o processamento, deve ser ignorado sem NullReferenceException.
                InvocarMetodoPrivado(janela, "ExecutarRemoverArquivo");

                await tarefaGerar;
                Assert.NotNull(janela.PlotView.Model);
            }
            finally
            {
                if (tarefaGerar is not null)
                    await tarefaGerar.ConfigureAwait(
                        ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
                janela.Close();
            }
        });
    }

    [Fact]
    public void LimparEDesfazer_NaAbaParametros_PreservaExibirNosENoSelecionadoEMostraBannerVisivel()
    {
        WpfStaRunner.Run(async () =>
        {
            var janela = new MainWindow();
            try
            {
                await InvocarTarefaPrivada(janela, "GerarMalhaParametrosAsync");
                Assert.NotNull(janela.PlotView.Model);

                InvocarMetodoPrivado(janela, "DefinirExibicaoNos", true);
                InvocarMetodoPrivado(janela, "DefinirNoSelecionado", new NoSelecionado(0, 1, 0.0, 0.0), true);
                Assert.True(janela.BtnExibirNos.IsChecked);
                Assert.Equal(Visibility.Visible, janela.BadgeNoSelecionado.Visibility);

                InvocarMetodoPrivado(janela, "ExecutarLimparMalhaParametros");
                Assert.Null(janela.PlotView.Model);
                // BannerDesfazer não pode ficar escondido dentro da Aba 2 inativa.
                Assert.True(janela.BannerDesfazer.Visibility == Visibility.Visible &&
                            !EstaContidoEm(janela.BannerDesfazer, janela.TabArquivo));

                InvocarMetodoPrivado(janela, "DesfazerUltimaLimpeza");
                Assert.NotNull(janela.PlotView.Model);
                Assert.True(janela.BtnExibirNos.IsChecked);
                Assert.Equal(Visibility.Visible, janela.BadgeNoSelecionado.Visibility);
            }
            finally
            {
                janela.Close();
            }
        });
    }

    [Fact]
    public void RemoverArquivoEDesfazer_ComMalhaNaTela_NaoDesmarcaNoSelecionado()
    {
        var caminhoParams = Path.Combine(_pastaTemp, "params.json");
        File.WriteAllText(caminhoParams, """{ "nelx": 10, "nely": 5, "lx": 2.0, "ly": 1.0 }""", Encoding.UTF8);

        WpfStaRunner.Run(async () =>
        {
            var janela = new MainWindow();
            try
            {
                await InvocarTarefaPrivada(janela, "GerarMalhaParametrosAsync");
                InvocarMetodoPrivado(janela, "DefinirExibicaoNos", true);
                InvocarMetodoPrivado(janela, "DefinirNoSelecionado", new NoSelecionado(0, 1, 0.0, 0.0), true);

                SelecionarArquivoInterno(janela, caminhoParams);
                InvocarMetodoPrivado(janela, "ExecutarRemoverArquivo");
                Assert.Equal(Visibility.Visible, janela.BadgeNoSelecionado.Visibility);

                InvocarMetodoPrivado(janela, "DesfazerUltimaLimpeza");
                // Desfazer apenas a remoção de arquivo não deve apagar o nó selecionado no gráfico.
                Assert.Equal(Visibility.Visible, janela.BadgeNoSelecionado.Visibility);
            }
            finally
            {
                janela.Close();
            }
        });
    }

    [Fact]
    public void MalhaDeArquivoDeParametros_PermiteLimparNaAbaParametrosSemApagarArquivoDaAba2()
    {
        var caminhoParams = Path.Combine(_pastaTemp, "params.json");
        File.WriteAllText(caminhoParams, """{ "nelx": 12, "nely": 4, "lx": 3.0, "ly": 1.0 }""", Encoding.UTF8);

        WpfStaRunner.Run(async () =>
        {
            var janela = new MainWindow();
            try
            {
                SelecionarArquivoInterno(janela, caminhoParams);
                await InvocarTarefaPrivada(janela, "GerarMalhaArquivoAsync");
                Assert.NotNull(janela.PlotView.Model);

                janela.AbasLaterais.SelectedItem = janela.TabParametros;
                InvocarMetodoPrivado(janela, "AtualizarEstadoGraficoEMenus");

                Assert.True(janela.BtnLimparMalhaParametros.IsEnabled);
                InvocarMetodoPrivado(janela, "ExecutarLimparMalhaAtiva");

                Assert.Null(janela.PlotView.Model);
                Assert.Equal(Visibility.Visible, janela.CardArquivoSelecionado.Visibility);
            }
            finally
            {
                janela.Close();
            }
        });
    }

    [Fact]
    public void BotaoCompactoStyle_AplicaPaddingReduzidoNoBorderDoTemplate()
    {
        WpfStaRunner.Run(() =>
        {
            var janela = new MainWindow();
            try
            {
                janela.BtnZoomIn.ApplyTemplate();
                var border = (System.Windows.Controls.Border)janela.BtnZoomIn.Template.FindName("Border", janela.BtnZoomIn);
                Assert.Equal(new Thickness(8, 2, 8, 2), border.Padding);
            }
            finally
            {
                janela.Close();
            }

            return Task.CompletedTask;
        });
    }

    [Fact]
    public void FiltroDialogoArquivos_IncluiMshJsonTxtECsvPorPadrao()
    {
        Assert.Contains("*.msh", MainWindow.FiltroDialogoArquivos);
        Assert.Contains("*.json", MainWindow.FiltroDialogoArquivos);
        Assert.Contains("*.txt", MainWindow.FiltroDialogoArquivos);
        Assert.Contains("*.csv", MainWindow.FiltroDialogoArquivos);
    }

    private static void SelecionarArquivoInterno(MainWindow janela, string caminho)
    {
        var meta = MeshHelper.LerMetadadosArquivo(caminho);
        Assert.True(meta.Success);
        InvocarMetodoPrivado(janela, "AplicarResultadoSelecao", meta, false);
    }

    private static bool EstaContidoEm(DependencyObject filho, DependencyObject ancestralProibido)
    {
        var atual = filho;
        while (atual is not null)
        {
            if (ReferenceEquals(atual, ancestralProibido))
                return true;
            atual = LogicalTreeHelper.GetParent(atual);
        }

        return false;
    }

    private static void InvocarMetodoPrivado(object instancia, string nome, params object?[] argumentos)
    {
        var metodo = instancia.GetType().GetMethod(nome, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                     ?? throw new MissingMethodException(instancia.GetType().Name, nome);
        metodo.Invoke(instancia, argumentos);
    }

    private static Task InvocarTarefaPrivada(object instancia, string nome)
    {
        var metodo = instancia.GetType().GetMethod(nome, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                     ?? throw new MissingMethodException(instancia.GetType().Name, nome);
        return (Task)metodo.Invoke(instancia, null)!;
    }

    private string CriarMshGrande(string nome, int lados)
    {
        var sb = new StringBuilder();
        sb.AppendLine("$MeshFormat\n2.2 0 8\n$EndMeshFormat");
        var cols = lados + 1;
        var totalNos = cols * cols;
        sb.AppendLine("$Nodes");
        sb.AppendLine(totalNos.ToString(CultureInfo.InvariantCulture));
        var id = 1;
        for (var j = 0; j < cols; j++)
        for (var i = 0; i < cols; i++)
            sb.AppendLine(CultureInfo.InvariantCulture, $"{id++} {i} {j} 0");
        sb.AppendLine("$EndNodes");

        var totalElem = lados * lados;
        sb.AppendLine("$Elements");
        sb.AppendLine(totalElem.ToString(CultureInfo.InvariantCulture));
        var elemId = 1;
        for (var j = 0; j < lados; j++)
        for (var i = 0; i < lados; i++)
        {
            var n1 = j * cols + i + 1;
            var n2 = n1 + 1;
            var n3 = n2 + cols;
            var n4 = n1 + cols;
            sb.AppendLine(CultureInfo.InvariantCulture, $"{elemId++} 3 0 {n1} {n2} {n3} {n4}");
        }

        sb.AppendLine("$EndElements");
        var caminho = Path.Combine(_pastaTemp, nome);
        File.WriteAllText(caminho, sb.ToString(), Encoding.UTF8);
        return caminho;
    }
}
