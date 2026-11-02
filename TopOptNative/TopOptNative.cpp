#include "TopOptNative.h"
#include "ElementoQ4.h"
#include <Eigen/Dense>
#include <iostream>

using namespace Eigen;

extern "C" TOPOPT_API double ExecutarOtimizacao(DadosOtimizacao dados, double* resultados) {
    for (int i = 0; i < dados.nelx; i++) {
        resultados[i] += 1;
    }
    return dados.nelx * dados.nelx * dados.nely;
}

extern "C" TOPOPT_API void InverterMatrizNativa(double* entrada, double* saída, int linhas, int colunas) {
    Map<MatrixXd> matEntrada(entrada, linhas, colunas);
    Map<MatrixXd> matSaída(saída, linhas, colunas);
    matSaída = matEntrada.inverse();
}

// 1. Cálculo das derivadas das funções de forma
Eigen::Matrix<double, 2, 4> ElementoQ4::calcularDerivadasN(double xi, double eta) {
    Eigen::Matrix<double, 2, 4> derivadasN;
    derivadasN << -(1.0 - eta), (1.0 - eta), (1.0 + eta), -(1.0 + eta),
        -(1.0 - xi), -(1.0 + xi), (1.0 + xi), (1.0 - xi);
    return derivadasN * 0.25;
}

// 2. Cálculo da Matriz Jacobiana
Matrix2d ElementoQ4::calcularJacobiana(double xi, double eta, const Matrix<double, 4, 2>& coordenadasNos) {
    Matrix<double, 2, 4> dN = calcularDerivadasN(xi, eta);
    Matrix2d J = dN * coordenadasNos;
    return J;
}

// 3. IMPLEMENTAÇÃO QUE FALTAVA: Método estático calcularMatrizB pertencente à struct ElementoQ4
Eigen::Matrix<double, 3, 8> ElementoQ4::calcularMatrizB(double xi, double eta, const Eigen::Matrix<double, 4, 2>& coordenadasNos) {
    Eigen::Matrix2d J = calcularJacobiana(xi, eta, coordenadasNos);
    Eigen::Matrix2d J_inv = J.inverse();

    Eigen::Matrix<double, 2, 4> dN = calcularDerivadasN(xi, eta);
    Eigen::Matrix<double, 2, 4> dN_global = J_inv * dN;

    Eigen::Matrix<double, 3, 8> B = Eigen::Matrix<double, 3, 8>::Zero();

    for (int i = 0; i < 4; ++i) {
        int colX = 2 * i;
        int colY = 2 * i + 1;

        double dN_dx = dN_global(0, i);
        double dN_dy = dN_global(1, i);

        B(0, colX) = dN_dx;  B(0, colY) = 0.0;
        B(1, colX) = 0.0;    B(1, colY) = dN_dy;
        B(2, colX) = dN_dy;  B(2, colY) = dN_dx;
    }

    return B;
}

// 4. Função exportada para a Jacobiana (J)
extern "C" TOPOPT_API void CalcularJ(DadosUI dados, double* resultados) {
    double L = 10.0;
    double h = 5.0;

    double dx = L / (double)dados.nelx;
    double dy = h / (double)dados.nely;

    Matrix<double, 4, 2> nosElemento;
    nosElemento << 0.0, 0.0,
        dx, 0.0,
        dx, dy,
        0.0, dy;

    double xi = 0.57735026919;
    double eta = 0.57735026919;

    Matrix2d J = ElementoQ4::calcularJacobiana(xi, eta, nosElemento);

    resultados[0] = J(0, 0);
    resultados[1] = J(0, 1);
    resultados[2] = J(1, 0);
    resultados[3] = J(1, 1);
    resultados[4] = J.determinant();
}

// 5. Função exportada para a Matriz B
extern "C" TOPOPT_API void CalcularB(DadosUI dados, double* resultados) {
    double L = 10.0;
    double h = 5.0;

    double dx = L / (double)dados.nelx;
    double dy = h / (double)dados.nely;

    Eigen::Matrix<double, 4, 2> nosElemento;
    nosElemento << 0.0, 0.0,
        dx, 0.0,
        dx, dy,
        0.0, dy;

    double xi = 0.57735026919;
    double eta = 0.57735026919;

    // Utiliza diretamente a função recém-implementada
    Eigen::Matrix<double, 3, 8> B = ElementoQ4::calcularMatrizB(xi, eta, nosElemento);

    resultados[0] = B(0, 0);
    resultados[1] = B(1, 3);
}

// 6. Função exportada para a Matriz Constitutiva D
extern "C" TOPOPT_API void CalcularD(DadosUI dados, double* resultados) {
	// Vamos criar uma lista de materiais com seus respectivos módulos de elasticidade e coeficientes de Poisson, se nao tiver ele vai colocar os coeficientes manualmente
    double E = dados.moduloElasticidade;
    double v = dados.coefPo; // Use o nome correto da variável na sua struct (coefPo ou coeficientePoisson)

    Eigen::Matrix3d D = ElementoQ4::calcularMatrizD(E, v);

    // Achata a matriz 3x3 no vetor de 9 posições
    for (int r = 0; r < 3; ++r) {
        for (int c = 0; c < 3; ++c) {
            resultados[r * 3 + c] = D(r, c);
        }
    }
}

// 7. Função exportada para a Matriz de Rigidez Ke
extern "C" TOPOPT_API void CalcularKe(DadosUI dados, double* resultados) {
    double L = 10.0;
    double h = 5.0;
    double dx = L / (double)dados.nelx;
    double dy = h / (double)dados.nely;

    Eigen::Matrix<double, 4, 2> nosElemento;
    nosElemento << 0.0, 0.0,
        dx, 0.0,
        dx, dy,
        0.0, dy;

    double E = dados.moduloElasticidade;
    double v = dados.coefPo;

    Eigen::Matrix3d D = ElementoQ4::calcularMatrizD(E, v);
    Eigen::Matrix<double, 8, 8> Ke = Eigen::Matrix<double, 8, 8>::Zero();

    double pontosGauss[2] = { -0.577350269189626, 0.577350269189626 };

    for (int i = 0; i < 2; ++i) {
        for (int j = 0; j < 2; ++j) {
            double xi = pontosGauss[i];
            double eta = pontosGauss[j];

            Eigen::Matrix2d J = ElementoQ4::calcularJacobiana(xi, eta, nosElemento);
            Eigen::Matrix<double, 3, 8> B = ElementoQ4::calcularMatrizB(xi, eta, nosElemento);

            double detJ = J.determinant();

            Ke += B.transpose() * D * B * detJ;
        }
    }

    for (int r = 0; r < 8; ++r) {
        for (int c = 0; c < 8; ++c) {
            resultados[r * 8 + c] = Ke(r, c);
        }
    }
}