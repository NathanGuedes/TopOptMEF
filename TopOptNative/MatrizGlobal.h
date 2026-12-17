#pragma once
#include <Eigen/Dense>
#include <Eigen/Sparse>

struct MatrizGlobal {
	static Eigen::SparseMatrix<double> montarMatrizGlobalK(
		int nelx, int nely, const Eigen::Matrix<double, 8, 8>& Ke);
};