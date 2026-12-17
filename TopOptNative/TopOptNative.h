#pragma once
#ifdef TOPOPTNATIVE_EXPORTS
#define TOPOPT_API __declspec(dllexport)
#else
#define TOPOPT_API __declspec(dllimport)
#endif

// Estrutura de dados para sua pesquisa
struct DadosUI {
    double moduloElasticidade;
    double coefPo;
    int nelx;
    int nely;
};

// Estrutura de dados para sua pesquisa
struct DadosOtimizacao {
    double moduloElasticidade;
    double carga;
    int nelx;
    int nely;
};

// Exportação limpa para o C#
extern "C" {
    TOPOPT_API double ExecutarOtimizacao(DadosOtimizacao dados, double* resultados);
}

// Exportação limpa para o C#
extern "C" {
    TOPOPT_API void CalcularKe(DadosUI dados, double* resultados);
}

// Exportação limpa para o C#
extern "C" {
    TOPOPT_API void CalcularB(DadosUI dados, double* resultados);
}

// Exportação limpa para o C#
extern "C" {
    TOPOPT_API void CalcularJ(DadosUI dados, double* resultados);
}

extern "C" {
    // Função de inversão recebendo ponteiros brutos para os dados
    TOPOPT_API void InverterMatrizNativa(double* entrada, double* saida, int linhas, int colunas);
}
extern "C" {
    TOPOPT_API void CalcularD(DadosUI dados, double* resultados);
}
extern "C" {
	// Função para calcular a matriz global de rigidez K
    TOPOPT_API void CalcularKGlobal(DadosUI dados, double* resultados);
}