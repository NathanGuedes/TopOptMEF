#include "TopOptNative.h"

extern "C" TOPOPT_API double executar_otimizacao(const dados_otimizacao& dados, double* resultados)
{
    // Exemplo: preencher o array de resultados com um valor base
    for (int i = 0; i < dados.max_iteracoes; i++)
    {
        resultados[i] = +1;
    }
    // Retorna um valor de volume (exemplo)
    return dados.max_iteracoes;
}
