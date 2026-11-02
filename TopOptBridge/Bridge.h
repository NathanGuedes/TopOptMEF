#pragma once

// Inclui o cabeçalho do motor nativo para conhecermos a struct e a função
#include "..\TopOptNative\TopOptNative.h" 

using namespace System;
using namespace System::Runtime::InteropServices;

namespace TopOptBridge {

    public ref class Solver
    {
    public:
        // Método que faz a ponte entre o C# (Managed) e o C++ (Native)
        static double Calcular(double modulo, double carga, int nelx, int nely, array<double>^ resultados)
        {
            // 1. Instancia a struct nativa definida no motor C++
            ::DadosOtimizacao dados;
            dados.moduloElasticidade = modulo;
            dados.carga = carga;
            dados.nelx = nelx;
            dados.nely = nely;

            // 2. Fixa o array do C# na memória (pinning)
            // Isso impede que o Garbage Collector do .NET mova o array enquanto o C++ escreve nele
            pin_ptr<double> pResultados = &resultados[0];

            // 3. Chama a função real do motor nativo (TopOptNative)
            return ::ExecutarOtimizacao(dados, pResultados);
        }
    public:
        // Método que faz a ponte entre o C# (Managed) e o C++ (Native)
        static int getKe(double modulo,double coefPo, int nelx, int nely, array<double>^ resultados)
        {
            // 1. Instancia a struct nativa definida no motor C++
            ::DadosUI dados;
            dados.moduloElasticidade = modulo;
            dados.coefPo = coefPo;
            dados.nelx = nelx;
            dados.nely = nely;
            // 2. Fixa o array do C# na memória (pinning)
            // Isso impede que o Garbage Collector do .NET mova o array enquanto o C++ escreve nele
            pin_ptr<double> pResultados = &resultados[0];
            // 3. Chama a função real do motor nativo (TopOptNative)
            CalcularKe(dados, pResultados);
			return 0; // Retorna 0 para indicar sucesso
        }
        static void getB(double modulo, double coefPo, int nelx, int nely, array<double>^ resultados)
        {
            ::DadosUI dados;
            dados.moduloElasticidade = modulo;
            dados.coefPo = coefPo;
            dados.nelx = nelx;
            dados.nely = nely;

            pin_ptr<double> pResultados = &resultados[0];
            CalcularB(dados, pResultados);
        }
        static void getD(double modulo, double coefPo, int nelx, int nely, array<double>^ resultados)
        {
            ::DadosUI dados;
            dados.moduloElasticidade = modulo;
            dados.coefPo = coefPo;
            dados.nelx = nelx;
            dados.nely = nely;

            pin_ptr<double> pResultados = &resultados[0];
            CalcularD(dados, pResultados);
        }
    public:
        // Novo Método: Chama a Jacobiana no C++ Nativo
        static void getJacobiana(int nelx, int nely, array<double>^ resultados)
        {
            // 1. Instancia a struct nativa definida no motor C++
            ::DadosUI dados;
            dados.nelx = nelx;
            dados.nely = nely;
            dados.moduloElasticidade = 0; // Não usado na Jacobiana, mas inicializado por segurança
            dados.coefPo = 0;              // Não usado na Jacobiana

            // 2. Fixa o array do C# na memória (pinning)
            pin_ptr<double> pResultados = &resultados[0];

            // 3. Chama a função real do motor nativo
            CalcularJ(dados, pResultados);
        }
    public:
        // Método estático de inversão adicionado à sua classe Solver
        static void InverterMatriz(array<double>^ entrada, array<double>^ saida, int linhas, int colunas) {
            // Fixa a memória dos arrays do C# (pinning)
            pin_ptr<double> pEntrada = &entrada[0];
            pin_ptr<double> pSaida = &saida[0];

            // Chama a função exportada do C++ Nativo
            InverterMatrizNativa(pEntrada, pSaida, linhas, colunas);
        }
    };
}
    
