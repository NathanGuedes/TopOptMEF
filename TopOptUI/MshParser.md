# Guia simples do `MshParser.cs`

## 1. O que esse arquivo faz

O `MshParser.cs` lê arquivos de malha no formato `.msh` (gerados pelo programa Gmsh, versões `2.2` e `4.1` em texto) e transforma os pontos e formas geométricas em um desenho 2D para mostrar na tela usando o OxyPlot.

A ideia principal dele é **nunca deixar o programa travar ou fechar** se o arquivo tiver algum problema: em vez disso, devolve um aviso em português para mostrar na tela (com o número da linha quando o erro ocorre em uma linha específica).

Passo a passo do que acontece:

1. **Abre o arquivo (`Ler`):** rejeita caminho vazio ou pasta, abre o arquivo em modo sequencial com buffer de 64 KB e lê **uma linha por vez** (sem carregar o arquivo inteiro na memória).
2. **Descobre a versão (`LerMalha` e `LerFormato`):** procura o bloco `$MeshFormat`, barra arquivos binários (e cabeçalhos inválidos) e aceita só as versões `"2.2"` ou `"4.1"`.
3. **Lê os pontos/nós (`LerNos` e `LerCoordenadasEAdicionarNo`):** lê o identificador (`id`) e valida `(x, y, z)` (além das coordenadas paramétricas extras na versão `4.1`, quando existirem). A coordenada `z` é descartada no desenho 2D.
4. **Lê as formas/elementos (`LerElementos` e `LerEAdicionarElemento`):** guarda apenas **triângulos** (3 pontos) e **quadriláteros** (4 pontos), sem nós repetidos nem colunas extras. Outras formas (como linhas soltas) são puladas sem perder a conta do arquivo. Blocos extras são ignorados por `PularSecao`.
5. **Confere se está tudo certo (`LerMalha`):** impede seções duplicadas (`$MeshFormat`, `$Nodes`, `$Elements`), garante que existem pontos e triângulos/quadriláteros, e verifica se todo ponto citado em um elemento existe em `$Nodes`.
6. **Monta o desenho (`CriarModelo`):** junta todos os lados (arestas) das formas sem repetir lados compartilhados por vizinhos e entrega o gráfico pronto para o OxyPlot.

---

## 2. Como é um arquivo `.msh` por dentro

Um arquivo `.msh` em texto funciona por blocos: cada bloco começa com `$Nome` e termina com `$EndNome`.

### Exemplo na versão 2.2 (1 triângulo)

```text
$MeshFormat
2.2 0 8
$EndMeshFormat
$Nodes
3
1 0 0 0
2 1 0 0
3 0 1 0
$EndNodes
$Elements
1
1 2 2 0 1 1 2 3
$EndElements
```

O que cada linha quer dizer:

- **`$MeshFormat` ... `$EndMeshFormat`**: cartão de apresentação do arquivo.
  - `2.2 0 8` → versão `2.2`; `0` significa arquivo em texto (`1` é binário); `8` é o tamanho padrão em bytes (precisa ser inteiro positivo).
- **`$Nodes` ... `$EndNodes`**: lista de pontos (nós).
  - `3` → quantos pontos vêm abaixo.
  - `1 0 0 0` → ponto número `1`, na posição `x=0`, `y=0`, `z=0` (`z` é validado e descartado no desenho 2D).
- **`$Elements` ... `$EndElements`**: lista de formas ligando esses pontos.
  - `1` → quantas formas vêm abaixo.
  - `1 2 2 0 1 1 2 3` → `id=1`, `tipo=2` (triângulo; `3` é quadrilátero), `qtdTags=2`, tags `0 1` (validadas como inteiros e ignoradas), nós `1 2 3`.

### Exemplo na versão 4.1 (o mesmo triângulo, separado em blocos)

```text
$MeshFormat
4.1 0 8
$EndMeshFormat
$Nodes
1 3 1 3
2 1 0 3
1
2
3
0 0 0
1 0 0
0 1 0
$EndNodes
$Elements
1 1 1 1
2 1 2 1
1 1 2 3
$EndElements
```

O que muda na versão `4.1`: os itens vêm organizados em **blocos** (grupos):

- **`$Nodes`**:
  - `1 3 1 3` → `1` bloco, `3` pontos ao todo, menor id `1`, maior id `3`. O parser confere se a soma dos blocos bate com o total e se cada id está dentro de `[idMin, idMax]`.
  - `2 1 0 3` → `dimensão=2`, `entidade=1`, `paramétrico=0` (se for `1`, espera `dimensão` coordenadas extras após `z`), `3` pontos no bloco.
  - Primeiro vêm todos os `ids` (um por linha) e depois todas as coordenadas `x y z` na mesma ordem.
- **`$Elements`**:
  - `1 1 1 1` → `1` bloco, `1` elemento ao todo, menor id `1`, maior id `1`.
  - `2 1 2 1` → `dimensão=2`, `entidade=1`, `tipo=2` (triângulo), `1` elemento no bloco.
  - `1 1 2 3` → id do elemento (`1`) seguido pelos nós (`1 2 3`).

---

## 3. Explicação do código (`TopOptUI/MshParser.cs`)

### Começo do arquivo e tipos de dados

- **Linhas 1 a 7 (`using` e `namespace`):** importa `System.Globalization`, `System.IO`, `OxyPlot`, `OxyPlot.Axes` e `TopOptUI.Themes`, e declara o namespace `TopOptUI`.
- **Linha 11 (`MalhaMsh`):** `record` imutável que guarda `Nos` (`Dictionary<int, DataPoint>`) e `Elementos` (`List<int[]>`).
- **Linhas 13 a 19 (`MshParser` e constantes):** define `TipoTriangulo = 2`, `TipoQuadrilatero = 3`, `TamanhoBufferLeitura = 64 * 1024`, `BytesMinimosPorNo = 7` e `BytesMinimosPorElemento = 7` (usados para limitar a pré-alocação de memória).

### Função 1: `Ler` (linha 23) — abre o arquivo e protege a tela contra erros

- Devolve falha se `caminho` for nulo, vazio ou só espaços (`string?`).
- Se o caminho apontar para uma pasta (`Directory.Exists`), retorna aviso específico em vez de erro genérico de permissão.
- Abre `FileStream` com `FileOptions.SequentialScan` e buffer de 64 KB, envolve em `StreamReader` (com detecção de BOM) e cria `LeitorLinhas` para rastrear o número da linha atual. Passa o tamanho do arquivo (`fluxo.CanSeek ? fluxo.Length : 0`) para `LerMalha`.
- Converte exceções em `Result.Fail<MalhaMsh>` em português:
  - `InvalidDataException`, `FormatException` e `OverflowException` recebem o prefixo `Linha N: ` via `ComLinha` quando o erro está em uma linha específica.
  - `FileNotFoundException`/`DirectoryNotFoundException`, `PathTooLongException`, `IOException`, `UnauthorizedAccessException` e `ArgumentException`/`NotSupportedException` viram mensagens legíveis para a tela.

### Função 2: `CriarModelo` (linha 82) — transforma a malha em gráfico do OxyPlot

- Valida que `malha`, `malha.Nos` e `malha.Elementos` não são nulos.
- Pré-aloca `HashSet<(int, int)>` com estimativa de `elementos.Count * 2` arestas. Mantém tupla `(int, int)` (em vez de `long` empacotado) porque `long.GetHashCode()` faz XOR dos 32 bits altos e baixos, gerando colisões em massa em malhas regulares (ex.: arestas `(i, i + 1)`).
- Ignora elementos nulos ou com menos de 2 nós, começa por `elemento[^1]` para fechar o contorno sem usar `%`, ignora autoarestas (`noAnterior == noAtual`) e guarda sempre o menor id primeiro.
- Monta uma `List<DataPoint>` com pares `(noA, noB)` (`checked(arestas.Count * 2)`, sem `DataPoint.Undefined`) e cria uma `MalhaSegmentSeries` (`TopOptUI/MalhaSegmentSeries.cs`, espessura `1`, `Tag = PlotSeriesRole.MalhaMsh`, estilizada com o token dinâmico `PlotMeshEdge` via `ThemeService.ApplyToPlotModel`). Ela desenha as arestas visíveis em lotes de até `2.000` segmentos via `DrawLineSegments` (poucos `Path`/`StreamGeometry` no WPF, evitando o limite de 16 bits do pipeline Direct3D 9), aplica descarte de arestas fora da área visível (viewport culling), desativa o tracker no clique esquerdo e mantém `PreferGeometricAccuracy` (anti-aliasing, evitando `EdgeMode.Aliased`).
- Cria o `PlotModel` cartesiano (1:1) e reaproveita `MeshHelper.CriarEixo` para os eixos `x` e `y`.

### Função 3: `LerMalha` (linha 135) — percorre o arquivo bloco por bloco

- Lê a primeira linha não vazia (falha se o arquivo estiver vazio) e controla `versao`, `leuNos` e `leuElementos`.
- Faz `switch` diretamente sobre `ReadOnlySpan<char>` (`linhaBruta.AsSpan().Trim()`, sem alocar string). Garante que `$MeshFormat` venha antes de `$Nodes`/`$Elements` e rejeita seções duplicadas. Qualquer outro bloco válido iniciado por `$` (que não comece com `$End`) é pulado por `PularSecao`.
- Confere se `$MeshFormat`, nós e triângulos/quadriláteros foram encontrados.
- Usa dois `foreach` aninhados (sem alocações de LINQ) para garantir que todos os nós citados nos elementos existam em `nos`.

### Função 4: `LerFormato` (linha 217) — confere versão e rejeita binário

- Lê exatamente 3 campos (`versao`, `tipoArquivo`, `tamanhoDados`) e chama `GarantirFimDaLinha`.
- Rejeita `tipoArquivo == 1` (binário), qualquer `tipoArquivo != 0` ou `tamanhoDados <= 0`, versões diferentes de `"2.2"`/`"4.1"` e ausência de `$EndMeshFormat`.

### Função 5: `LerNos` (linha 243) — lê os pontos na versão 2.2 ou 4.1

- **Versão 2.2:** lê `quantidade` (`LerContagem`, rejeita negativos), pré-aloca `nos` com `CalcularCapacidadeSegura` e lê `id` + coordenadas com `LerCoordenadasEAdicionarNo`.
- **Versão 4.1:** lê `quantidadeBlocos`, `totalNos`, `idMin` e `idMax` (valida `idMin <= idMax` quando `totalNos > 0`). Reutiliza uma única lista `idsBloco` (`Clear()` a cada bloco), valida `parametrico` (`0` ou `1`, com `dimensao <= 3` quando `1`), impede que a soma dos blocos ultrapasse ou fique abaixo de `totalNos`, valida cada `id` dentro de `[idMin, idMax]` e lê `x y z` mais as coordenadas paramétricas extras.
- Exige `$EndNodes` ao final.

### Função 6: `LerElementos` (linha 326) — lê triângulos e quadriláteros

- **Versão 2.2:** lê `quantidade`, pré-aloca `elementos` com `CalcularCapacidadeSegura`, valida `id` do elemento, `tipo > 0` e cada tag como inteiro. Para tipos ignorados, apenas garante que ainda há ao menos um token de nó na linha; para triângulos/quadriláteros chama `LerEAdicionarElemento`.
- **Versão 4.1:** lê `quantidadeBlocos`, `totalElementos`, `idMin` e `idMax`, valida `tipo > 0` e a soma exata dos blocos. Em blocos de tipos ignorados, pula as linhas sem converter números (mas falha se alguma começar com `$`, indicando corte). Em blocos de triângulos/quadriláteros, pré-aloca `elementos`, valida `id` em `[idMin, idMax]` e chama `LerEAdicionarElemento`.
- Exige `$EndElements` ao final.

### Funções auxiliares e `LeitorLinhas`

- **`PularSecao` (linha 431):** monta `"$End" + abertura[1..]` e avança até encontrar o fechamento ou falhar no fim do arquivo.
- **`LerCoordenadasEAdicionarNo` (linha 443):** lê e valida `x`, `y`, `z` e eventuais colunas paramétricas, exige fim da linha e insere `(x, y)` com `nos.TryAdd` (barrando id duplicado).
- **`LerEAdicionarElemento` (linha 458):** lê 3 ou 4 inteiros, rejeita nó repetido dentro do mesmo elemento, exige fim da linha e adiciona o vetor.
- **`QuantidadeNosPorTipo` (linha 477):** devolve `3` para triângulo, `4` para quadrilátero e `0` para outros tipos.
- **`CalcularCapacidadeSegura` (linha 488):** limita a pré-alocação ao máximo que cabe fisicamente no arquivo (`tamanhoArquivoBytes / bytesMinimosPorItem`), evitando `OutOfMemoryException` com cabeçalhos forjados.
- **Leitura de tokens sem alocação (`ProximoCampoObrigatorio`, `LerInteiro`, `LerContagem`, `LerDecimalFinito`, `GarantirFimDaLinha`, a partir da linha 499):** operam diretamente sobre `ReadOnlySpan<char>`, sem `string.Split`. `LerDecimalFinito` usa `NumberStyles.Float` + `double.IsFinite`, rejeitando vírgula como separador de milhar.
- **`ComLinha` (linha 543) e `LeitorLinhas` (linha 548):** encapsula `StreamReader` contando `NumeroLinha`, pula linhas em branco e zera `NumeroLinha` ao atingir o fim do arquivo para que erros globais não apontem para a última linha.

---

## 4. O que o leitor NÃO faz (Limitações atuais)

Classificação usada abaixo:
- **escopo:** comportamento esperado, porque o programa só desenha malhas 2D de triângulos e quadriláteros.
- **risco:** o arquivo é lido sem erro, mas pode gerar desenho enganoso ou consumo elevado de memória.
- **custo:** afeta velocidade, memória ou suavização visual.

1. **Só aceita versões `"2.2"` e `"4.1"` em texto (`LerFormato`)** — arquivos binários ou outras versões (`2.0`, `4.0`, `4.2`) são recusados. *(escopo)*
2. **Não aceita comentários nem linhas soltas fora de bloco (`LerMalha`)** — linhas fora de `$...` / `$End...` geram erro. *(escopo)*
3. **Pula blocos extras (`$PhysicalNames`, `$Entities`, `$NodeData`, etc.) (`PularSecao`)** — grupos físicos, condições de contorno e resultados são ignorados. *(escopo)*
4. **Descarta a coordenada `z` após validá-la (`LerCoordenadasEAdicionarNo`)** — malhas 3D continuam projetadas no plano `xy` sem aviso. *(risco)*
5. **Só desenha triângulos (tipo 2) e quadriláteros (tipo 3) (`QuantidadeNosPorTipo`)** — pontos, linhas, tetraedros, hexaedros e elementos de ordem superior são ignorados. Na versão `4.1`, as linhas desses blocos ignorados têm apenas o início verificado (não começam com `$`), sem validar cada número interno nem o intervalo `[idMin, idMax]`. *(escopo)*
6. **Não verifica IDs de elementos duplicados (`LerElementos`)** — o parser valida que o ID é inteiro (e está em `[idMin, idMax]` na v4.1), mas não mantém um `HashSet<int>` extra para evitar custo adicional de memória. *(risco)*
7. **Nós isolados não aparecem no desenho, mas entram na contagem do título (`CriarModelo`)** — um nó declarado em `$Nodes` e não usado em nenhum elemento não gera aresta, mas é contado em `(N nós, M elementos)`. *(risco)*
8. **A ordem dos pontos define o contorno (`CriarModelo`)** — um quadrilátero com vértices cruzados (`1 2 4 3`) continua sendo desenhado em "X". *(risco)*
9. **IDs só vão até `2.147.483.647` (`int` de 32 bits)** — IDs de 64 bits geram `OverflowException` convertida em falha. *(escopo)*
10. **`CriarModelo` confia que a malha já foi validada (`CriarModelo`)** — se uma `MalhaMsh` for montada manualmente com um nó inexistente, lança `KeyNotFoundException`. *(escopo)*
11. **Sem limite de tamanho de arquivo ou comprimento de linha (`Ler`)** — um arquivo binário gigante sem quebras de linha (`\n`) pode consumir bastante memória durante `ReadLine()`. *(risco)*
12. **`Ler` e `CriarModelo` são síncronos (sem progresso nem cancelamento)** — na `MainWindow`, ambos rodam fora da thread de UI dentro de `Task.Run` para não travar a tela. *(custo)*
13. **Lotes fixos de 2.000 segmentos com anti-aliasing (`MalhaSegmentSeries`)** — em vez de um único `StreamGeometry` monolítico ou `EdgeMode.Aliased`, divide o desenho em lotes de até `2.000` segmentos (ex.: ~38 `Path`s para 75 mil arestas) com `PreferGeometricAccuracy` para evitar corrupção na GPU do WPF. *(custo)*
14. **Visual único (aramado) e sem tooltip no clique (`MalhaSegmentSeries`)** — desenha apenas arestas na cor do tema ativo (`PlotMeshEdge`: `#356E9E` no claro e `#6CB2EB` no escuro), sem preenchimento/cores por região, e desativa o tracker ao clicar com o botão esquerdo (`GetNearestPoint` retorna `null`). *(escopo)*

---

## 5. O que mudou na revisão mais recente

- **Correções de validação (antigas limitações 3, 9, 11, 12 e 15 resolvidas):**
  - Vírgula em coordenada não vira mais separador de milhar (`NumberStyles.Float` rejeita `1,5`).
  - `z` e coordenadas paramétricas extras da versão `4.1` passaram a ser validados.
  - Contagens negativas, seções duplicadas (`$MeshFormat`, `$Nodes`, `$Elements`), nós repetidos no mesmo elemento, IDs de elemento inválidos, colunas extras e divergências nos totais/`[idMin, idMax]` da versão `4.1` passaram a falhar com mensagem clara.
  - Erros de leitura/formato agora mostram o número da linha (`Linha N: ...`).
  - `Ler` aceita `string?` e trata pastas, arquivo/diretório ausente, caminho longo e `NotSupportedException` em português; `CriarModelo` valida `malha.Nos` e `malha.Elementos`.
- **Desempenho e memória:**
  - Parsing por `ReadOnlySpan<char>` no lugar de `string.Split`, buffer sequencial de 64 KB, remoção do LINQ na validação de referências, pré-alocação segura (`CalcularCapacidadeSegura`), reutilização de `idsBloco` e salto direto de blocos de elementos ignorados na v4.1.
  - Em `CriarModelo`: pré-alocação do `HashSet<(int, int)>`, fechamento de contorno por `elemento[^1]` (sem `%`), reúso de `MeshHelper.CriarEixo` e troca de `LineSeries` + `DataPoint.Undefined` por `MalhaSegmentSeries` (`DrawLineSegments` em lotes de até 2.000 segmentos, viewport culling, bounds em O(1) e `PreferGeometricAccuracy`).
