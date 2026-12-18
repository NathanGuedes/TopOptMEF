using top_opt_bridge;
using Xunit;

namespace TopOptUI.Tests;

public sealed class BridgeTests
{
    [Fact]
    public void Calcular_ParametrosValidos_PreencheResultadosViaMotorNativo()
    {
        var resultados = new double[5];

        var retorno = solver.calcular(210e9, 100.0, 5, resultados);

        Assert.Equal(5.0, retorno);
        Assert.All(resultados, valor => Assert.Equal(1.0, valor));
    }

    [Fact]
    public void Calcular_ZeroIteracoesComVetorVazio_NaoFalhaNoPinPtr()
    {
        var retorno = solver.calcular(210e9, 0.0, 0, []);
        Assert.Equal(0.0, retorno);
    }

    [Fact]
    public void Calcular_ArgumentosInvalidosOuBufferCurto_LancaExcecaoGerenciada()
    {
        Assert.Throws<ArgumentNullException>(() => solver.calcular(1.0, 1.0, 1, null!));
        Assert.Throws<ArgumentException>(() => solver.calcular(1.0, 1.0, 4, new double[3]));
        Assert.Throws<ArgumentOutOfRangeException>(() => solver.calcular(1.0, 1.0, -1, new double[1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => solver.calcular(0.0, 1.0, 1, new double[1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => solver.calcular(double.NaN, 1.0, 1, new double[1]));
        Assert.Throws<ArgumentOutOfRangeException>(() => solver.calcular(1.0, double.PositiveInfinity, 1, new double[1]));
    }
}
