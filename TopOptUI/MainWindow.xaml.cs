using System;
using System.Text;
using System.Windows;
using TopOptBridge; // Permite o acesso à DLL ponte C++/CLI

namespace TopOptUI
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }

        // 1. Cálculo da Matriz de Rigidez Elementar Ke (8x8)
        private void btnCalcularKe_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                double modulo = double.Parse(txtModulo.Text);
                double v = double.Parse(txtPoisson.Text);
                int nelx = int.Parse(txtNelx.Text);
                int nely = int.Parse(txtNely.Text);

                double[] KeFlat = new double[64];

                TopOptBridge.Solver.getKe(modulo, v, nelx, nely, KeFlat);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("MATRIZ DE RIGIDEZ ELEMENTAR Ke (8x8):\n");

                for (int i = 0; i < 8; i++)
                {
                    sb.Append("[ ");
                    for (int j = 0; j < 8; j++)
                    {
                        double val = KeFlat[i * 8 + j];
                        sb.Append($"{val,13:E3} "); // Alinhamento em notação científica
                    }
                    sb.AppendLine("]");
                }

                txtResultadoMatriz.Text = sb.ToString();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao calcular a matriz Ke:\n" + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // 2. Teste do cálculo da Jacobiana (J)
        private void btnCalcularJacobiana_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                int nelx = int.Parse(txtNelx.Text);
                int nely = int.Parse(txtNely.Text);

                double[] resultadosJ = new double[5];

                TopOptBridge.Solver.getJacobiana(nelx, nely, resultadosJ);

                // Cálculo das dimensões locais usando as globais fixas L=10, h=5 do motor
                double dx = 10.0 / nelx;
                double dy = 5.0 / nely;

                txtResultadoMatriz.Text = $"MATRIZ JACOBIANA VALIDADA (dx = {dx:F3}, dy = {dy:F3}):\n\n" +
                                         $"[ {resultadosJ[0],10:F5}   {resultadosJ[1],10:F5} ]\n" +
                                         $"[ {resultadosJ[2],10:F5}   {resultadosJ[3],10:F5} ]\n\n" +
                                         $"Determinante (det J): {resultadosJ[4]:F6}";
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao calcular Jacobiana:\n" + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // 3. Teste da Matriz B (Deformação-Deslocamento)
        private void btnMostrarMatrizB_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                double modulo = double.Parse(txtModulo.Text);
                double v = double.Parse(txtPoisson.Text);
                int nelx = int.Parse(txtNelx.Text);
                int nely = int.Parse(txtNely.Text);

                double[] resultadoB = new double[2];

                TopOptBridge.Solver.getB(modulo, v, nelx, nely, resultadoB);

                txtResultadoMatriz.Text = $"MATRIZ B (Deformação - Deslocamento):\n\n" +
                                         $"Amostra dos valores calculados no C++:\n\n" +
                                         $"B(0, 0) = {resultadoB[0]:F6}\n" +
                                         $"B(1, 3) = {resultadoB[1]:F6}";
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar a Matriz B:\n" + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // 4. Teste da Matriz D (Constitutiva do Material)
        private void btnMostrarMatrizD_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                double modulo = double.Parse(txtModulo.Text);
                double v = double.Parse(txtPoisson.Text);
                int nelx = int.Parse(txtNelx.Text);
                int nely = int.Parse(txtNely.Text);

                double[] DFlat = new double[9];

                TopOptBridge.Solver.getD(modulo, v, nelx, nely, DFlat);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine($"MATRIZ CONSTITUTIVA D (3x3) - [E = {modulo}, v = {v}]:\n");

                for (int i = 0; i < 3; i++)
                {
                    sb.Append("[ ");
                    for (int j = 0; j < 3; j++)
                    {
                        double val = DFlat[i * 3 + j];
                        sb.Append($"{val,14:E4} ");
                    }
                    sb.AppendLine("]");
                }

                txtResultadoMatriz.Text = sb.ToString();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar a Matriz D:\n" + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}