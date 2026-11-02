#pragma once
#include <Eigen/Dense>

struct ElementoQ4 {
    // Apenas a assinatura das funções matemáticas do elemento finito Q4
    static Eigen::Matrix<double, 2, 4> calcularDerivadasN(double xi, double eta);
    static Eigen::Matrix2d calcularJacobiana(double xi, double eta, const Eigen::Matrix<double, 4, 2>& coordenadasNos);
    static Eigen::Matrix<double, 3, 8> calcularMatrizB(double xi, double eta, const Eigen::Matrix<double, 4, 2>& coordenadasNos);
    static Eigen::Matrix3d calcularMatrizD(double E, double v) {
        Eigen::Matrix3d D;

        // Fator escalar: ( E / (1 - (v^2)) )
        double constante = E / (1.0 - (v * v));

        // Preenchimento idêntico ao MATLAB
        D << 1.0, v, 0.0,
            v, 1.0, 0.0,
            0.0, 0.0, (1.0 - v) / 2.0;

        return D * constante;
    }
};
