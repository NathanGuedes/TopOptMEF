#pragma once
#include <array>
#include <vector>

struct MapeamentoGDL {
    // Assinatura: calcula o vetor de 8 graus de liberdade para um único elemento Eidx
    static std::array<int, 8> calcularGDLElemento(int Eidx, int nelx);

    // Assinatura: gera o "vetor de vetores" com os 8 GDLs de todos os elementos da malha
    static std::vector<std::array<int, 8>> gerarVetorGDLs(int nelx, int nely);
};