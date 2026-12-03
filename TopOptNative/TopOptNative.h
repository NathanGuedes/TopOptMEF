#pragma once

#ifdef TOPOPTNATIVE_EXPORTS
#define TOPOPT_API __declspec(dllexport)
#else
#define TOPOPT_API __declspec(dllimport)
#endif

// Estrutura de dados para sua pesquisa
struct dados_otimizacao
{
    double modulo_elasticidade;
    double carga;
    int max_iteracoes;
};

// Exportação limpa para o C#
extern "C" {
TOPOPT_API double executar_otimizacao(const dados_otimizacao& dados, double* resultados);
}
