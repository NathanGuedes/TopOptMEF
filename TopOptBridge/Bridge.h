#pragma once

// Inclui o cabeçalho do motor nativo para conhecermos a struct e a função
#include "../TopOptNative/TopOptNative.h"

using namespace System;
using namespace System::Runtime::InteropServices;

namespace top_opt_bridge
{
    public ref class solver
    {
    public:
        // Método que faz a ponte entre o C# (Managed) e o C++ (Native)
        static double calcular(const double modulo, const double carga, const int iteracoes, array<double>^ resultados)
        {
            if (!Double::IsFinite(modulo) || modulo <= 0.0)
                throw gcnew ArgumentOutOfRangeException("modulo", "O modulo de elasticidade deve ser finito e maior que zero.");
            if (!Double::IsFinite(carga))
                throw gcnew ArgumentOutOfRangeException("carga", "A carga deve ser um valor numerico finito.");
            if (iteracoes < 0)
                throw gcnew ArgumentOutOfRangeException("iteracoes", "O numero de iteracoes nao pode ser negativo.");
            if (resultados == nullptr)
                throw gcnew ArgumentNullException("resultados");
            if (resultados->Length < iteracoes)
                throw gcnew ArgumentException("O vetor de resultados deve comportar ao menos 'iteracoes' elementos.", "resultados");

            // 1. Instancia a struct nativa definida no motor C++
            dados_otimizacao dados;
            dados.modulo_elasticidade = modulo;
            dados.carga = carga;
            dados.max_iteracoes = iteracoes;

            if (iteracoes == 0)
                return executar_otimizacao(dados, nullptr);

            // 2. Fixa o array do C# na memória (pinning)
            // Isso impede que o Garbage Collector do .NET mova o array enquanto o C++ escreve nele
            const pin_ptr<double> p_resultados = &resultados[0];

            // 3. Chama a função real do motor nativo (TopOptNative)
            return executar_otimizacao(dados, p_resultados);
        }
    };
}
