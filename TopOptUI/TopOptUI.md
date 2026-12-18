# Manual Técnico Completo e Guia de Manutenção — `TopOptUI`

> **Para quem é este documento?**
> Este manual foi escrito para que **qualquer desenvolvedor** — inclusive um novo mantenedor sem experiência prévia com WPF, OxyPlot, arquivos `.msh` (Gmsh) ou interoperabilidade C++/CLI — consiga entender **100% do módulo `TopOptUI`** de forma independente: por que cada decisão existe, o que cada arquivo e método faz, como compilar, como depurar problemas e como adicionar novos recursos sem introduzir regressões.
>
> **Escopo:** este documento substitui e incorpora integralmente o antigo `MshParser.md`, centralizando toda a documentação técnica do módulo `TopOptUI`.

---

## Sumário

1. [Visão Geral, Ecossistema `TopOptMEF` e Glossário Didático](#1-visão-geral-ecossistema-topoptmef-e-glossário-didático)
2. [Ambiente, Estrutura da Solução e Como Compilar](#2-ambiente-estrutura-da-solução-e-como-compilar)
3. [Decisões Arquiteturais (AD-1 a AD-8 — O que Não Quebrar)](#3-decisões-arquiteturais-ad-1-a-ad-8--o-que-não-quebrar)
4. [Fluxos Ponta a Ponta (Diagramas de Sequência)](#4-fluxos-ponta-a-ponta-diagramas-de-sequência)
5. [Referência Completa — Núcleo de Lógica, Parsers e Séries OxyPlot](#5-referência-completa--núcleo-de-lógica-parsers-e-séries-oxyplot)
   - [5.1 Ponto de Entrada (`TopOptUI.csproj`, `App.xaml`, `App.xaml.cs`, `AssemblyInfo.cs`)](#51-ponto-de-entrada)
   - [5.2 Controlador de Sessão (`MeshSession.cs`)](#52-controlador-de-sessão-meshsessioncs)
   - [5.3 Parâmetros e Malha Retangular (`MeshHelper.cs`)](#53-parâmetros-e-malha-retangular-meshhelpercs)
   - [5.4 Leitor de Malhas Gmsh (`MshParser.cs`) — Guia Completo](#54-leitor-de-malhas-gmsh-mshparsercs--guia-completo)
   - [5.5 Séries Customizadas do OxyPlot (`MalhaSegmentSeries.cs` e `MalhaNodeSeries.cs`)](#55-séries-customizadas-do-oxyplot)
6. [Referência Completa — Interface WPF (`MainWindow` e `ShortcutsHelpWindow`)](#6-referência-completa--interface-wpf-mainwindow-e-shortcutshelpwindow)
7. [Sistema de Temas, Paleta WCAG AA e Estilos XAML (`Themes/*`)](#7-sistema-de-temas-paleta-wcag-aa-e-estilos-xaml-themes)
8. [Fronteira C++/CLI, Complexidade, Memória e Tabela de Constantes](#8-fronteira-ccli-complexidade-memória-e-tabela-de-constantes)
9. [Receitas Práticas para Novos Mantenedores ("Como Fazer...")](#9-receitas-práticas-para-novos-mantenedores)
10. [Guia de Troubleshooting, Roteiro de QA Manual e Checklist](#10-guia-de-troubleshooting-roteiro-de-qa-manual-e-checklist)

---

## 1. Visão Geral, Ecossistema `TopOptMEF` e Glossário Didático

O **TopOptMEF** é um aplicativo desktop Windows desenvolvido no Instituto Federal Fluminense (IFF) para **Otimização Topológica e Método dos Elementos Finitos (MEF)**. A solução `TopOptMEF.slnx` é dividida em **3 projetos** com papéis bem definidos:

| Projeto | Linguagem / Stack | Responsabilidade |
| :--- | :--- | :--- |
| **`TopOptUI`** | C# / WPF (`.NET 10`, `net10.0-windows`, `x64`) | Interface gráfica: entrada de parâmetros de domínio retangular, importação de arquivos `.msh` (Gmsh) e arquivos de parâmetros em texto, renderização 2D interativa no OxyPlot, exibição/seleção de nós, desfazer não-bloqueante, atalhos de teclado e temas Claro/Escuro/Sistema. |
| **`TopOptBridge`** | C++/CLI (`NetCore`, `v145`, `x64`) | Ponte entre código gerenciado (C#) e código nativo (C++). Recebe arrays gerenciados do C#, valida argumentos/limites, fixa a memória com `pin_ptr` e chama a DLL C++. |
| **`TopOptNative`** | C++20 (DLL nativa, `v145`, `x64`) | Motor numérico de otimização em C++ puro (`executar_otimizacao`), exportado via `extern "C"`, pronto para receber o algoritmo de otimização topológica/MEF. |

```mermaid
flowchart LR
    User["Usuário (Mouse / Teclado / Arquivos)"] --> MW["MainWindow (XAML + Code-Behind)"]
    MW --> MS["MeshSession (Estado, Undo, Câmera)"]
    MW --> MH["MeshHelper (Parâmetros e Grade 2D)"]
    MW --> MP["MshParser (Leitor Gmsh 2.2 / 4.1)"]
    MH --> Oxy["OxyPlot (MalhaSegmentSeries / MalhaNodeSeries / MalhaLineSeries)"]
    MP --> Oxy
    MW --> TS["ThemeService + WindowTitleBarTheme (DWM)"]
    MW -. "Integração futura do solver" .-> BR["TopOptBridge (C++/CLI)"]
    BR --> NAT["TopOptNative (C++20 DLL)"]
```

### Glossário Didático (Conceitos Fundamentais do Projeto)

Se você está vendo C# / WPF / OxyPlot pela primeira vez, esta tabela traduz os termos que aparecem o tempo todo no código:

| Termo | Explicação simples | Onde aparece no projeto |
| :--- | :--- | :--- |
| **WPF (Windows Presentation Foundation)** | Framework nativo da Microsoft para telas desktop no Windows. Separa o visual (`.xaml`) da lógica (`.xaml.cs`, chamado de *Code-Behind*). | `App.xaml`, `MainWindow.xaml`, `ShortcutsHelpWindow.xaml` |
| **XAML** | Linguagem XML usada para descrever janelas, botões, layouts (`Grid`, `StackPanel`, `DockPanel`) e estilos (`Style`, `ControlTemplate`). | Todos os arquivos `.xaml` |
| **`StaticResource` vs `DynamicResource`** | `StaticResource` lê o valor **uma vez** na criação do controle (usado em tamanhos de fonte e `Style`). `DynamicResource` **reage a mudanças em tempo real** (obrigatório em todas as cores/pincéis para o modo escuro funcionar sem reiniciar). | `MainWindow.xaml`, `Styles.xaml`, `ShortcutsHelpWindow.xaml` |
| **`ControlTemplate` e `PART_*`** | Define a aparência visual interna de um controle WPF (ex.: bordas arredondadas de um `Button` ou `TextBox`). Nomes começando com `PART_` (ex.: `PART_ContentHost`, `PART_Popup`, `PART_Track`) são nomes especiais exigidos internamente pelo WPF para o controle continuar funcionando. | `Themes/Styles.xaml` |
| **`TemplateBinding`** | Dentro de um `ControlTemplate`, repassa uma propriedade definida no controle real (como `Padding`, `Background`, `BorderBrush`) para um elemento interno do template. Se você escrever um valor fixo no lugar, estilos filhos (`BasedOn`) não conseguem sobrescrever. | `Themes/Styles.xaml` |
| **`record` / `readonly record struct`** | Classe ou struct imutável do C# criada para carregar dados puros com igualdade por valor (`==`) automática (parecido com `@dataclass` em Python). | `MeshConfig`, `FileMetadata`, `Result<T>`, `MalhaMsh`, `NoSelecionado`, `UndoSnapshot`, `PlotThemePalette` |
| **Padrão `Result<T>`** | Retorno explícito de sucesso (`Result.Ok(valor)`) ou erro amigável (`Result.Fail<T>("mensagem")`) em vez de lançar exceções em falhas esperadas (arquivo inválido, texto fora do limite). | `MeshHelper.cs`, `MshParser.cs`, `MainWindow.xaml.cs` |
| **`ReadOnlySpan<char>`** | Fatia leve na stack que aponta para caracteres já existentes na memória **sem copiar nem alocar string**. Essencial para ler arquivos `.msh` com centenas de milhares de linhas rapidamente. | `MshParser.cs`, `MeshHelper.cs` |
| **Thread de UI (`Dispatcher`) vs `Task.Run`** | No WPF, **só a thread principal** pode alterar controles da tela (`TextBox`, `Button`, `PlotView`). Operações pesadas rodam fora dela com `await Task.Run(...)` para a tela não congelar. Ao retornar do `await`, o código volta automaticamente para a thread de UI. | `MainWindow.GerarMalhaArquivoAsync`, `ThemeService.OnUserPreferenceChanged` |
| **OxyPlot (`PlotModel` / `PlotView`)** | Biblioteca de gráficos 2D. `PlotModel` contém os dados (eixos, séries, cores) em C# puro; `PlotView` é o controle WPF que desenha o `PlotModel` na tela. | `MeshHelper.cs`, `MshParser.cs`, `Malha*Series.cs`, `MeshSession.cs` |
| **Viewport Culling** | Técnica de renderização que ignora arestas/nós fora do retângulo visível atual (`ClipMinimum..ClipMaximum`) antes de desenhá-los, mantendo zoom/pan fluidos em malhas grandes. | `MalhaSegmentSeries.cs`, `MalhaNodeSeries.cs` |
| **DWM (`dwmapi.dll`)** | *Desktop Window Manager* do Windows. Chamamos uma única função Win32 (`DwmSetWindowAttribute`) para pintar a barra de título nativa da janela de escuro. | `Themes/WindowTitleBarTheme.cs` |
| **C++/CLI e `pin_ptr`** | Dialeto da Microsoft que compila C++ junto com `.NET`. O `pin_ptr<double>` "prende" temporariamente um `double[]` do C# na memória para o Garbage Collector não movê-lo enquanto a DLL C++ escreve nele. | `TopOptBridge/Bridge.h` |

---

## 2. Ambiente, Estrutura da Solução e Como Compilar

### Pré-requisitos de Máquina
1. **Windows 10 ou 11 (64 bits — `x64`)**.
2. **.NET 10 SDK** (`net10.0-windows`).
3. **Visual Studio** (ou *Visual Studio Build Tools*) com:
   - Workload **Desenvolvimento para desktop com C++**;
   - Conjunto de ferramentas **MSVC v145**;
   - Componente **Suporte a C++/CLI para ferramentas de build v145**.
4. IDE recomendada: **JetBrains Rider** ou **Visual Studio**.

### Mapa Completo de Arquivos do Módulo `TopOptUI`

```text
TopOptMEF/
├── TopOptMEF.slnx                     # Solution (mapeia x64 e Any CPU -> x64)
├── README.md                          # Regras de colaboração Git (branches, --no-ff, sem force push)
├── TopOptNative/                      # Motor C++20 nativo (TopOptNative.dll)
├── TopOptBridge/                      # Ponte C++/CLI (TopOptBridge.dll)
├── Build/                             # Saída de compilação (ignorada no Git)
│   └── x64/
│       ├── Debug/net10.0-windows/     # TopOptUI.exe + TopOptBridge.dll + TopOptNative.dll + OxyPlot*.dll
│       └── Release/net10.0-windows/   # Idem otimizado para Release
└── TopOptUI/                          # <<< MÓDULO DOCUMENTADO AQUI >>>
    ├── TopOptUI.csproj                # Definição do projeto WPF (.NET 10, x64)
    ├── AssemblyInfo.cs                # ThemeInfo padrão do WPF
    ├── App.xaml / App.xaml.cs         # Bootstrap: tema salvo -> cria MainWindow -> shutdown limpo
    ├── MainWindow.xaml / .cs          # Tela principal (464 linhas XAML + 1.203 linhas C#)
    ├── MeshSession.cs                 # Estado de sessão, 4 origens, Undo e câmera OxyPlot (373 linhas)
    ├── MeshHelper.cs                  # Parâmetros, leitura de arquivos de texto e grade 2D (694 linhas)
    ├── MshParser.cs                   # Parser Gmsh 2.2/4.1 ASCII em streaming (579 linhas)
    ├── MalhaSegmentSeries.cs          # Série OxyPlot em lotes de 2.000 segmentos (137 linhas)
    ├── MalhaNodeSeries.cs             # Série OxyPlot em lotes de 2.000 nós + hit-test (268 linhas)
    ├── ShortcutsHelpWindow.xaml / .cs # Modal de Ajuda F1 (atalhos + formatos aceitos)
    ├── TopOptUI.md                    # Este manual técnico completo do módulo TopOptUI
    ├── Exemplos/
    │   ├── triangulos_v22.msh         # Malha de exemplo Gmsh 2.2 (4 nós, 2 triângulos, 1 linha 1D)
    │   └── quadrilateros_v41.msh      # Malha de exemplo Gmsh 4.1 (6 nós, 2 quadriláteros)
    └── Themes/
        ├── Light.xaml                 # 52 tokens semânticos de cor (tema Claro, WCAG AA)
        ├── Dark.xaml                  # 52 tokens semânticos de cor (tema Escuro, WCAG AA)
        ├── Styles.xaml                # Tipografia + estilos/templates de todos os controles (777 linhas)
        ├── ThemeService.cs            # Troca de tema, settings.json, Registro do Windows, OxyPlot (376 linhas)
        └── WindowTitleBarTheme.cs     # Interop dwmapi.dll para barra de título escura (41 linhas)
```

### Como Compilar e Executar

> **Por que `dotnet build` falha?**
> `TopOptUI.csproj` referencia `TopOptBridge.vcxproj` (um projeto MSBuild de C++). A CLI `dotnet build` não carrega `Microsoft.Cpp.Default.props` (`error MSB4278`). Por isso, na linha de comando use sempre o **`MSBuild.exe`** do Visual Studio (ou compile diretamente pelo **Rider** / **Visual Studio**, que já usam o `MSBuild.exe` completo).

```powershell
# Localizar MSBuild.exe (ajuste o caminho se usar outra edição/versão do Visual Studio)
$msbuild = "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe"

# 1) Build rápido de desenvolvimento (Debug x64)
& $msbuild "TopOptMEF.slnx" /t:Build /p:Configuration=Debug /p:Platform=x64 /v:minimal

# 2) Build estrito de verificação (Release x64 + Roslyn Analyzers + warnings como erro)
& $msbuild "TopOptMEF.slnx" /t:Rebuild /p:Configuration=Release /p:Platform=x64 /p:AnalysisLevel=latest-recommended /p:TreatWarningsAsErrors=true /v:minimal

# 3) Executar o aplicativo gerado
& "Build\x64\Debug\net10.0-windows\TopOptUI.exe"
```

### Por que `TopOptMEF.slnx` Mapeia `Any CPU` e `x64` para `x64`
O motor C++ (`TopOptNative.dll`) e a ponte C++/CLI (`TopOptBridge.dll`) são compilados em 64 bits para `Build\x64\{Config}\net10.0-windows\`. Se `TopOptUI` compilasse como `Any CPU` na pasta `Build\Debug\net10.0-windows\`, o executável ficaria **sem `TopOptNative.dll`** no mesmo diretório, causando `FileNotFoundException` assim que a ponte fosse chamada. Por isso, todos os projetos na `.slnx` apontam para `x64`, e todos os arquivos de projeto usam caminhos relativos (`$(MSBuildThisFileDirectory)` / `$(ProjectDir)`) em vez de `$(SolutionDir)`.

---

## 3. Decisões Arquiteturais (AD-1 a AD-8 — O que Não Quebrar)

Antes de refatorar qualquer arquivo, leia estas 8 decisões — cada uma nasceu de um problema real no WPF, no OxyPlot ou no .NET:

### AD-1: Separação `MainWindow` (View) vs `MeshSession` (Estado) com 4 Estados Exclusivos
- **Por quê:** manter booleanos independentes (`_temMalha`, `_ehMsh`, `_veioDeParametros`) gerava combinações contraditórias (por exemplo, malha gerada por JSON deixando o botão *Limpar* da Aba 1 desabilitado enquanto `Ctrl+L` apagava o arquivo da Aba 2).
- **Como funciona:** `MeshSession` centraliza o estado usando `OrigemMalha` (`Nenhuma`, `Parametros`, `ArquivoParametros`, `ArquivoMsh`). Todas as permissões da UI (`ParametrosHabilitados`, `PodeLimparParametros`, `PodeLimparArquivo`, `PodeRemoverArquivo`, `PodeExibirNos`, `PodeDesfazer`) são derivadas em um único lugar. `MainWindow.AtualizarEstadoGraficoEMenus()` apenas copia esses booleanos para a tela.

### AD-2: `Result<T>` + Fábrica Não-Genérica `Result` em vez de Exceções de Fluxo
- **Por quê:** entradas do usuário (digitação ou arquivos externos) falham com frequência. Lançar exceções até a tela causaria crashes em handlers `async void` do WPF.
- **Detalhe técnico:** os métodos `Ok<T>` e `Fail<T>` ficam na classe estática **não-genérica** `Result` (e não dentro de `Result<T>`) para respeitar a regra de design `.NET` `CA1000` e permitir inferência automática de tipo (`Result.Ok(malha)`).

### AD-3: Batching de `2.000` Primitivos nas Séries OxyPlot (Limite de 16 bits do WPF/D3D9)
- **Por quê:**
  1. Usar `LineSeries` padrão com `DataPoint.Undefined` gera 1 `Path` WPF por segmento → 75.000 objetos na árvore visual → interface travada.
  2. Colocar todas as arestas em um único `StreamGeometry` estoura o limite de **65.535 vértices/índices de 16 bits** do pipeline Direct3D 9 (`milcore`) do WPF, gerando linhas desaparecendo ou artefatos de GPU.
  3. `EdgeMode.Aliased` (`PreferSpeed`) aciona defeitos de rasterização em hardware no WPF.
- **Solução adotada:** `MalhaSegmentSeries` e `MalhaNodeSeries` quebram o desenho em lotes de `2.000` segmentos (`4.000` pontos) ou `2.000` retângulos, com `EdgeRenderingMode.PreferGeometricAccuracy` e *viewport culling*. Não aumente `MaxSegmentosPorLote` / `MaxNosPorLote` arbitrariamente.

### AD-4: Desativação Uniforme do Tracker do OxyPlot (`GetNearestPoint => null`)
- **Por quê:** o clique esquerdo padrão do OxyPlot dispara um *tracker* interpolado que varre todas as arestas e exibe coordenadas fictícias sobre linhas wireframe. Além de `MalhaSegmentSeries` e `MalhaNodeSeries`, `MeshHelper.CriarLinha` usa `MalhaLineSeries` (subclasse mínima de `LineSeries` que retorna `null` em `GetNearestPoint`) para que contorno e engaste mantenham junções perfeitas nos cantos sem exibir tracker.

### AD-5: Parsing Zero-Alocação, Tupla `(int, int)` e Limites Anti-OOM
- **`ReadOnlySpan<char>`:** tanto `MshParser` quanto `MeshHelper` operam em fatias de memória sem `string.Split`.
- **Tupla `(int, int)` no `HashSet` de arestas (`MshParser.cs:94`):** empacotar dois `int` em um `long` parece mais rápido, mas `long.GetHashCode()` faz `XOR` entre os 32 bits altos e baixos — em malhas regulares onde arestas são `(i, i+1)`, isso gera colisões em massa. A tupla `(int, int)` usa `HashCode.Combine` e mantém inserção $O(1)$.
- **Sem LINQ na validação de referências (`MshParser.cs:206`):** o comentário `// ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator` impede que o cleanup automático do Rider transforme os `foreach` aninhados de volta em LINQ com alocações.
- **Defesa contra arquivos maliciosos:** `MshParser.CalcularCapacidadeSegura` limita pré-alocações ao tamanho físico do arquivo; `MeshHelper.LerTextoLimitado` impõe teto de 10 MB **durante** o stream (sem TOCTOU) e barra byte `0x00` já no primeiro bloco.

### AD-6: Temas Thread-Safe com `PlotThemePalette` `volatile` e Pack URIs Absolutos
- **Por quê:** `MshParser.CriarModelo` e `MalhaNodeSeries.CriarDeMalhaMsh` rodam dentro de `Task.Run` (fora da thread de UI), onde ler `Application.Current.Resources` é inseguro. `ThemeService` pré-extrai um `record` imutável `PlotThemePalette` contendo apenas structs `OxyColor` e o armazena em campo `volatile`.
- **Reaplicação na UI:** ao voltar do `Task.Run`, `MeshSession.AplicarMalhaMsh` chama `PrepararNosParaModelo` e `ConfigurarApresentacaoModelo` na thread de UI, garantindo que mesmo que o usuário troque o tema enquanto um `.msh` gigante está carregando, gráfico e nós sempre terminam sincronizados com o tema atual.
- **Pack URIs absolutos (`pack://application:,,,/TopOptUI;component/Themes/...`):** impedem falhas de resolução de recurso se o assembly de entrada não for `TopOptUI.exe`.

### AD-7: Eixo Y Horizontal (`TxtLabelEixoY`) e Folga Esquerda (`64 px`)
- **Por quê:** o título nativo do eixo Y do OxyPlot é girado em `-90°` e frequentemente cortado. O modelo mantém `eixoY.Title = null` e a janela sobrepõe `TxtLabelEixoY` (`IsHitTestVisible="False"`) à esquerda com `PlotMargins.Left = 64`.

### AD-8: Gráfico Inicial Vazio e Nós da Grade Criados Sob Demanda (*Lazy*)
- **Por quê:** uma grade `500 × 500` tem apenas `1.002` segmentos de linha, mas `251.001` nós (`501 × 501`). Criar os vetores de nós somente quando o usuário ativa a chave *Nós* mantém a geração instantânea.

---

## 4. Fluxos Ponta a Ponta (Diagramas de Sequência)

### 4.1 Inicialização da Aplicação (`App` → `ThemeService` → `MainWindow`)

```mermaid
sequenceDiagram
    participant WPF as Runtime WPF
    participant App as App.xaml.cs
    participant TS as ThemeService
    participant MW as MainWindow
    participant DWM as WindowTitleBarTheme

    WPF->>App: Carrega App.xaml (Light.xaml + Styles.xaml)
    WPF->>App: OnStartup()
    App->>TS: Initialize()
    TS->>TS: LoadSavedTheme() lê %LocalAppData%\TopOptUI\settings.json
    TS->>TS: ReadSystemPrefersDark() (se AppTheme.System)
    TS->>TS: AplicarEfetivo() troca ResourceDictionary + extrai PlotThemePalette
    App->>MW: new MainWindow()
    MW->>MW: InitializeComponent() + assina TextChanged + ThemeChanged
    App->>MW: Show()
    MW->>DWM: SourceInitialized -> Apply(this, IsDarkActive)
    MW->>MW: Loaded -> BeginInvoke(TxtNelx.Focus + SelectAll)
```

### 4.2 Geração de Malha por Parâmetros (Aba 1)

```mermaid
sequenceDiagram
    participant U as Usuário
    participant MW as MainWindow
    participant MH as MeshHelper
    participant MS as MeshSession
    participant PV as PlotView

    U->>MW: Clique em "Gerar Malha" / Enter / F5
    MW->>MH: ValidarParametros(TxtNelx, TxtNely, TxtLx, TxtLy)
    alt Parâmetros inválidos
        MH-->>MW: Result.Fail("mensagem PT-BR")
        MW->>MW: Banner erro + DestacarEFocarPrimeiroCampoInvalido() (Tag="Error")
    else Parâmetros válidos
        MH-->>MW: Result.Ok(MeshConfig)
        MW->>MW: OcultarEInvalidarUndo() + _sessao.ProcessandoParametros = true
        MW->>MW: AtualizarEstadoGraficoEMenus() + await Task.Yield()
        MW->>MH: CriarModeloMalha(config)
        MH-->>MW: PlotModel (Grade, Contorno, Engaste, Hachuras)
        MW->>MS: AplicarMalhaParametrica(config, modelo)
        MW->>PV: PlotView.Model = modelo
        MW->>MW: finally -> ProcessandoParametros = false + AtualizarEstadoGraficoEMenus()
    end
```

### 4.3 Importação Assíncrona de `.msh` (Fronteira Thread de UI vs `Task.Run`)

```mermaid
sequenceDiagram
    participant U as Usuário
    participant UI as MainWindow (Thread de UI)
    participant BG as Task.Run (ThreadPool)
    participant MP as MshParser
    participant NS as MalhaNodeSeries
    participant MS as MeshSession

    U->>UI: Clique "Gerar Malha" na Aba 2 (.msh selecionado)
    UI->>UI: Captura caminho e nomeArquivo em variáveis locais
    UI->>UI: _sessao.ProcessandoArquivo = true + AtualizarEstadoGraficoEMenus()
    Note over UI: Menus, Aba 1, Remover, Limpar e DropZone ficam bloqueados
    UI->>BG: await Task.Run(...)
    BG->>MP: MshParser.Ler(caminho) (streaming 64 KB)
    MP-->>BG: Result<MalhaMsh>
    BG->>MP: MshParser.CriarModelo(malha, nomeArquivo) (usa PlotThemePalette volatile)
    BG->>NS: MalhaNodeSeries.CriarDeMalhaMsh(malha.Nos)
    BG-->>UI: (leitura, modeloMsh, serieNosMsh)
    UI->>MS: AplicarMalhaMsh(nomeArquivo, nNos, nElem, modeloMsh, serieNosMsh)
    Note over MS: Reaplica tema atual na Thread de UI (cobre troca durante Task.Run)
    UI->>UI: PlotView.Model = modeloMsh + SincronizarEstadoNosVisual()
    UI->>UI: finally -> ProcessandoArquivo = false + AtualizarEstadoGraficoEMenus()
```

### 4.4 Exibição e Seleção de Nós (`Ctrl+N` + Clique Esquerdo + `Esc`)

```mermaid
sequenceDiagram
    participant U as Usuário
    participant MW as MainWindow
    participant MS as MeshSession
    participant NS as MalhaNodeSeries
    participant PV as PlotView

    U->>MW: Liga chave "Nós" ou pressiona Ctrl+N
    MW->>MS: DefinirExibicaoNos(true)
    alt Grade paramétrica sem MalhaNodeSeries ainda
        MS->>NS: MalhaNodeSeries.CriarDeGrade(ConfigGradeAtual)
        MS->>MS: Adiciona série ao PlotModel + aplica tema
    end
    MS->>NS: IsVisible = true
    MW->>PV: InvalidatePlot(updateData: true) -> executa UpdateMaxMin()
    U->>MW: Clique esquerdo em (px, py) dentro de PlotArea
    MW->>MS: ProcessarCliqueNo(ScreenPoint(px, py), RaioSelecaoNoPx=10)
    MS->>NS: TentarEncontrarNoMaisProximo() (filtro em dados -> distância em px)
    NS-->>MS: NoSelecionado (Indice, Id, X, Y)
    MS->>NS: IndiceSelecionado = no.Indice
    MW->>MW: SincronizarBadgeNoSelecionado() + InvalidatePlot(false)
    U->>MW: Pressiona Esc
    MW->>MS: DefinirNoSelecionado(null) -> oculta badge e redesenha
```

### 4.5 Desfazer (`Ctrl+Z`) — Remoção de Arquivo vs Limpeza de Malha

```mermaid
sequenceDiagram
    participant U as Usuário
    participant MW as MainWindow
    participant MS as MeshSession

    U->>MW: Ctrl+Z ou botão "Desfazer" no BannerDesfazer
    MW->>MS: TentarDesfazer(out modeloSubstituido)
    MS->>MS: Restaura ArquivoSelecionado do snapshot
    alt Ação desfeita foi "Arquivo removido." (PlotModel é o mesmo)
        MS-->>MW: true (modeloSubstituido = false)
        MW->>MW: SincronizarCartaoArquivo() — zoom e nó selecionado intactos!
    else Ação desfeita foi "Malha removida." (PlotModel havia virado null)
        MS->>MS: Restaura Origem, ExibirNosAtivo, SerieNosAtual, NoSelecionado e tema
        MS-->>MW: true (modeloSubstituido = true)
        MW->>MW: PlotView.Model = ModeloAtual + SincronizarEstadoNosVisual() + InvalidatePlot(false)
    end
    MW->>MW: AtualizarEstadoGraficoEMenus() + "Restaurado."
```

---

## 5. Referência Completa — Núcleo de Lógica, Parsers e Séries OxyPlot

### 5.1 Ponto de Entrada

#### `TopOptUI.csproj` (21 linhas)
| Propriedade / Item | Valor | Motivo |
| :--- | :--- | :--- |
| `OutputType` | `WinExe` | Aplicativo desktop sem janela de console. |
| `TargetFramework` | `net10.0-windows` | Habilita APIs WPF e Windows (Registro, Win32). |
| `Nullable` | `enable` | Análise estática de referências nulas em todo o módulo. |
| `ImplicitUsings` | `enable` | Importa automaticamente namespaces básicos do .NET. |
| `UseWPF` | `true` | Compila `.xaml` em BAML e gera `*.g.cs`. |
| `BaseOutputPath` | `$(MSBuildThisFileDirectory)..\Build\` | Unifica a saída na pasta `Build\` da raiz, independente de `$(SolutionDir)`. |
| `Platforms` / `PlatformTarget` | `AnyCPU;x64` / `x64` | Garante compatibilidade com as DLLs nativas 64 bits. |
| `PackageReference` | `OxyPlot.Wpf` `2.2.0` | Renderização do gráfico 2D. |
| `ProjectReference` | `..\TopOptBridge\TopOptBridge.vcxproj` | Ponte C++/CLI para o motor nativo. |

#### `App.xaml` (12 linhas) e `App.xaml.cs` (26 linhas)
- **`App.xaml`**: declara `MergedDictionaries` com `Themes/Light.xaml` (índice `0`) e `Themes/Styles.xaml` (índice `1`). Não usa `StartupUri` de propósito, para permitir inicializar o tema salvo antes da criação da janela.
- **`OnStartup(StartupEventArgs e)` (L11)**: chama `ThemeService.Initialize()`, cria `new MainWindow()`, atribui `MainWindow = janelaPrincipal` e chama `Show()`.
- **`OnExit(ExitEventArgs e)` (L21)**: chama `ThemeService.Shutdown()` para desregistrar o evento estático `SystemEvents.UserPreferenceChanged`.

#### `AssemblyInfo.cs` (10 linhas)
- Define `[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]`.

---

### 5.2 Controlador de Sessão (`MeshSession.cs`)

`MeshSession` (`internal sealed class`, 373 linhas) é o **cérebro do estado da interface**. Não referencia nenhum namespace `System.Windows.*`, facilitando leitura, manutenção e eventual cobertura por testes unitários.

#### Enum `OrigemMalha` (L6)
- `Nenhuma`: nenhum gráfico exibido (`PlotView.Model == null`).
- `Parametros`: malha retangular gerada pela Aba 1.
- `ArquivoParametros`: malha retangular gerada a partir de arquivo de parâmetros (JSON / `chave=valor` / delimitado) na Aba 2.
- `ArquivoMsh`: malha não-estruturada/estruturada importada de arquivo Gmsh `.msh` na Aba 2 (bloqueia a Aba 1).

#### Propriedades de Estado e Permissões (L22–L64)
| Propriedade | Tipo | Significado / Regra |
| :--- | :--- | :--- |
| `ArquivoSelecionado` | `FileMetadata?` | Arquivo atualmente selecionado no cartão da Aba 2 (independente de já ter gerado malha ou não). |
| `Origem` | `OrigemMalha` | Estado atual da máquina de 4 estados. |
| `ModeloAtual` | `PlotModel?` | Modelo OxyPlot ativo na tela. |
| `SerieNosAtual` | `MalhaNodeSeries?` | Série de nós anexada ao `ModeloAtual` (pode ser `null` em malha paramétrica até ligar *Nós*). |
| `ConfigGradeAtual` | `MeshConfig?` | Guardada para criar `MalhaNodeSeries.CriarDeGrade` sob demanda em malhas paramétricas (`null` em `.msh`). |
| `ExibirNosAtivo` | `bool` | Se a camada de nós está ligada. |
| `NoSelecionado` | `NoSelecionado?` | Nó atualmente destacado (sempre `null` quando `ExibirNosAtivo == false`). |
| `ResumoGrafico` | `string` | Texto exibido em `TxtTituloGrafico` (ex.: `"Malha 30 × 10 (3 × 1)"` ou `"quad.msh (6 nós, 2 elementos)"`). |
| `ProcessandoParametros` / `ProcessandoArquivo` | `bool` | Flags mutáveis controladas em `try / finally` durante geração assíncrona. |
| `EstaProcessando` | `bool` | `ProcessandoParametros || ProcessandoArquivo`. Trava todas as ações concorrentes. |
| `TemGrafico` | `bool` | `ModeloAtual is not null && Origem != OrigemMalha.Nenhuma`. |
| `MshImportadoAtivo` | `bool` | `Origem == OrigemMalha.ArquivoMsh`. Controla o bloqueio da Aba 1 e o aviso `TxtAvisoMalhaImportada`. |
| `ParametrosHabilitados` | `bool` | `!MshImportadoAtivo && !EstaProcessando`. |
| `ArquivoHabilitado` | `bool` | `!EstaProcessando`. |
| `PodeRemoverArquivo` | `bool` | `ArquivoHabilitado && ArquivoSelecionado is not null`. |
| `PodeLimparParametros` | `bool` | `!EstaProcessando && TemGrafico && Origem is Parametros or ArquivoParametros`. |
| `PodeLimparArquivo` | `bool` | `!EstaProcessando && TemGrafico && Origem is ArquivoMsh or ArquivoParametros`. |
| `PodeExibirNos` | `bool` | `TemGrafico && !EstaProcessando`. |
| `PodeDesfazer` | `bool` | `!EstaProcessando && _ultimoUndo is not null`. |
| `DescricaoUndo` | `string?` | Texto do `BannerDesfazer` (`"Malha removida."` ou `"Arquivo removido."`). |

#### Métodos Detalhados (`MeshSession.cs`)
- **`SelecionarArquivo(FileMetadata arquivo)` (L66):** descarta undo anterior (`InvalidarUndo()`) e atualiza `ArquivoSelecionado`.
- **`AplicarMalhaParametrica(MeshConfig config, PlotModel modelo)` (L73):** invalida undo, chama `PrepararNosParaModelo(modelo, null, config)` e `ConfigurarApresentacaoModelo(modelo)`, define `Origem = Parametros` e formata `ResumoGrafico = $"Malha {Nelx} × {Nely} ({Lx:G4} × {Ly:G4})"`.
- **`AplicarMalhaArquivoParametros(string nomeArquivo, MeshConfig config, PlotModel modelo)` (L87):** mesmo fluxo para arquivo de texto de parâmetros; define `Origem = ArquivoParametros` e `ResumoGrafico = $"{nomeArquivo} ({Nelx} × {Nely} elementos)"`.
- **`AplicarMalhaMsh(string nomeArquivo, int quantidadeNos, int quantidadeElementos, PlotModel modelo, MalhaNodeSeries serieNos)` (L101):** anexa `serieNos` **antes** de `ConfigurarApresentacaoModelo(modelo)` (para que `ThemeService.ApplyToPlotModel` estilize arestas, eixos e nós juntos na thread de UI), define `Origem = ArquivoMsh` e `ResumoGrafico = $"{nomeArquivo} ({quantidadeNos} nós, {quantidadeElementos} elementos)"`.
- **`TentarRemoverArquivo()` (L116):** retorna `false` se `!PodeRemoverArquivo`. Caso contrário, salva `CriarSnapshotUndo("Arquivo removido.")` e define `ArquivoSelecionado = null` (mantendo eventual gráfico na tela).
- **`TentarLimparMalhaParametros()` (L126):** retorna `false` se `!PodeLimparParametros`. Salva `CriarSnapshotUndo("Malha removida.")` **antes** de `LimparGraficoENos()`, preservando `ArquivoSelecionado`.
- **`TentarLimparMalhaArquivo()` (L136):** retorna `false` se `EstaProcessando` ou não houver nem malha de arquivo nem arquivo selecionado. Salva `CriarSnapshotUndo("Malha removida.")`, limpa gráfico/nós e limpa `ArquivoSelecionado`.
- **`TentarDesfazer(out bool modeloSubstituido)` (L147):**
  - Se `!PodeDesfazer`, retorna `false`.
  - Consome `_ultimoUndo` e restaura `ArquivoSelecionado`.
  - Verifica `ReferenceEquals(ModeloAtual, snapshot.ModeloGrafico)`:
    - Se for o **mesmo modelo** (desfazendo apenas remoção de arquivo), `modeloSubstituido = false` — preservando zoom, pan, chave de nós e nó selecionado.
    - Se o modelo mudou (desfazendo limpeza de malha), `modeloSubstituido = true`, restaura `Origem`, `ConfigGradeAtual`, `ResumoGrafico`, `ExibirNosAtivo`, `SerieNosAtual` (materializando via `CriarDeGrade` se necessário), aplica `ThemeService.ApplyToPlotModel`, chama `ResetAllAxes()`, define `ModeloAtual` e restaura `NoSelecionado` (se `ExibirNosAtivo`).
- **`InvalidarUndo()` (L192):** zera `_ultimoUndo` (permitindo que o GC colete `PlotModel` antigo de malhas grandes).
- **`DefinirExibicaoNos(bool ativo)` (L197):** grava `ExibirNosAtivo`. Se `ModeloAtual` for nulo, retorna `false`. Se `ativo`, cria `SerieNosAtual` sob demanda quando `ConfigGradeAtual != null`, aplica tema (`ApplyToNodeSeries`) e marca `IsVisible = true`. Se `!ativo`, chama `DefinirNoSelecionado(null)` e marca `IsVisible = false`.
- **`DefinirNoSelecionado(NoSelecionado? no)` (L227):** evita trabalho redundante se `NoSelecionado == no`, atualiza `NoSelecionado` e `SerieNosAtual.IndiceSelecionado = no?.Indice`.
- **`ProcessarCliqueNo(ScreenPoint pontoTela, double raioMaximoPx)` (L239):** exige `ExibirNosAtivo`, `SerieNosAtual != null` e `ModeloAtual != null`. Busca nó mais próximo via `TentarEncontrarNoMaisProximo`; se o usuário clicar no mesmo `Id` já selecionado, alterna para `null` (desmarca); se clicar fora de qualquer nó e houver seleção, desmarca.
- **`ConfigurarApresentacaoModelo(PlotModel modelo)` *(static)* (L253):** aplica `ThemeService.ApplyToPlotModel`, zera `modelo.Title`, impõe `PlotType.Cartesian`, define `Padding = (8, 12, 16, 12)` e `PlotMargins = (64, 14, 18, 44)`, configura eixo X (`Title = "x"`, `AxisTitleDistance = 10`, `ClipTitle = false`, `TitleFontSize = 12`, padding 5%) e eixo Y (`Title = null`, `AxisTickToLabelDistance = 6`, padding 5%).
- **`ZoomModelo(PlotModel? modelo, double fator)` *(static)* (L290):** chama `eixo.ZoomAtCenter(fator)` em cada eixo (`1.25` aproxima, `0.8` afasta).
- **`MoverModelo(PlotModel? modelo, double fracaoX, double fracaoY)` *(static)* (L301):** calcula `passo = (ActualMaximum - ActualMinimum) * fracao` e desloca a janela dos eixos horizontal/vertical via `eixo.Zoom(min + passo, max + passo)`.
- **`PrepararNosParaModelo` (L323), `LimparGraficoENos` (L340), `CriarSnapshotUndo` (L351) e `UndoSnapshot` (L364):** auxiliares privados que garantem invariantes consistentes em todas as transições.

---

### 5.3 Parâmetros e Malha Retangular (`MeshHelper.cs`)

`MeshHelper` (`public static class`, 694 linhas) contém os modelos de dados, validação, leitura defensiva de arquivos de parâmetros e construção da malha retangular 2D.

#### Tipos Públicos (L23–L61)
- `MeshConfig(int Nelx, int Nely, double Lx, double Ly)`: configuração validada.
- `FileMetadata(string FullPath, string Name, string Extension, string FormattedSize)`: dados do arquivo para a interface.
- `Result<T>(bool Success, T? Value, string? Error)` + `Result.Ok<T>(value)` / `Result.Fail<T>(error)`.

#### Métodos Detalhados (`MeshHelper.cs`)
1. **`ValidarParametros(string? nelxTxt, string? nelyTxt, string? lxTxt, string? lyTxt)` (L107):**
   - Chama `TryParseQuantidadeElementos` (L121: `int.TryParse(..., NumberStyles.Integer, InvariantCulture)` + `DentroDoLimite` `[1..500]`).
   - Chama `TryParseDimensao` (L128: `TryParseNumero` + `PositivoFinito`: `valor > 0 && double.IsFinite(valor)`).
   - Em falha, devolve mensagem clara em português indicando o intervalo esperado.
2. **`LerMetadadosArquivo(string? caminho)` (L142):**
   - Rejeita caminho vazio ou diretório (`Directory.Exists`), verifica `FileInfo.Exists`, trata arquivo sem extensão (`"Sem extensão"`), formata o tamanho via `FormatarTamanho` (L374: `B`, `KB`, `MB`, `GB`, `TB` com número exato de bytes entre parênteses acima de 1 KB) e converte todas as exceções de sistema de arquivos em `Result.Fail<FileMetadata>`.
3. **`LerParametrosArquivo(string? caminho)` (L196):**
   - Abre `FileStream` uma única vez (`FileMode.Open`, `FileAccess.Read`, `FileShare.Read`, `FileOptions.SequentialScan`).
   - Delega leitura com proteção de tamanho e detecção de binário para `LerTextoLimitado(fluxo)` (L391):
     - Se `fluxo.CanSeek`, rejeita de imediato arquivo vazio (`0`) ou `> 10 MB`.
     - Lê em chunks de até 64 KB usando `ReadAtLeast(buffer, 4, ...)` no primeiro bloco para inspecionar BOM multibyte via `TemBomMultibyte` (L459: UTF-16 LE `FF FE`, UTF-16 BE `FE FF`, UTF-32 LE `FF FE 00 00`, UTF-32 BE `00 00 FE FF`).
     - Se o total acumulado ultrapassar `10 MB` durante o stream, aborta imediatamente (evita TOCTOU).
     - Se não houver BOM multibyte e aparecer qualquer byte `0x00`, rejeita como arquivo binário logo no primeiro bloco antes de alocar o buffer completo.
     - Sem BOM multibyte: remove BOM UTF-8 (`EF BB BF`) se presente e decodifica com `Encoding.UTF8.GetString` diretamente sobre `memoria.GetBuffer()`.
     - Com BOM multibyte: decodifica com `StreamReader(..., detectEncodingFromByteOrderMarks: true)` e rejeita se contiver caractere nulo `\0`.
   - Extrai os 4 textos via `ExtrairParametros(conteudo, out erroFormato)` (L469):
     - **Se começar com `{`:** tenta `LerJson(conteudo, out jsonMalformado)` (L489) usando `OpcoesJsonLeitura` (`AllowTrailingCommas = true`, `CommentHandling = JsonCommentHandling.Skip`). Só aceita propriedades de `ValueKind` `Number` (via `GetRawText()`) ou `String`, ignorando arrays/objetos gigantes. Se `JsonException` ocorrer e os fallbacks não encontrarem os parâmetros, devolve erro explícito de sintaxe JSON.
     - **`LerChaveValor(ReadOnlySpan<char>)` (L524):** percorre linha a linha, remove comentários `#` e `//` (linha inteira ou inline) via `RemoverComentario` (L619), divide múltiplos pares na mesma linha por `;`, separa chave e valor no primeiro `=` ou `:` e reconhece `nelx`, `nely`, `lx`, `ly` sem diferenciar maiúsculas/minúsculas (`EhChaveParametro`, L611).
     - **`LerDelimitado(ReadOnlySpan<char>)` (L557):** faz 2 passadas sobre `ReadOnlySpan<char>`: a primeira conta até 4 linhas úteis (após `RemoverComentario`) e detecta se `;` é usado; a segunda extrai exatamente 4 tokens. Quando há `;`, vírgula deixa de ser separador de coluna para preservar decimais brasileiros (`3,5`).
   - Por fim, chama `ValidarParametros(campos.Nelx, campos.Nely, campos.Lx, campos.Ly)`.
4. **`CriarModeloMalha(MeshConfig config)` (L256):**
   - Valida defensivamente `config` (lança `ArgumentNullException` / `ArgumentOutOfRangeException` se chamada diretamente fora de `ValidarParametros`).
   - Calcula `dx = Lx / Nelx` e `dy = Ly / Nely`.
   - Monta 4 séries em ordem de profundidade (fundo → frente):
     1. **`grade` (`MalhaSegmentSeries`, `Tag = PlotSeriesRole.Grade`, `PreferSharpness`, espessura `1`):** `Nelx + 1` linhas verticais + `Nely + 1` linhas horizontais. Na última iteração usa `config.Lx` / `config.Ly` exatos para evitar desvio de arredondamento.
     2. **`contorno` (`MalhaLineSeries`, `Tag = PlotSeriesRole.Contorno`, `PreferSharpness`, espessura `2`):** retângulo fechado `(0,0) → (Lx,0) → (Lx,Ly) → (0,Ly) → (0,0)`.
     3. **`engaste` (`MalhaLineSeries`, `Tag = PlotSeriesRole.Engaste`, `PreferSharpness`, espessura `5`):** linha vertical grossa na borda esquerda `(0,0) → (0,Ly)`.
     4. **`hachuras` (`MalhaSegmentSeries`, `Tag = PlotSeriesRole.Hachuras`, `PreferGeometricAccuracy`, espessura `1.5`):** `min(Nely, 20) + 1` traços inclinados a 45° de comprimento `min(Lx, Ly) * 0.03` saindo de `(0, y)` para `(-tam, y - tam)`.
   - Aplica `ThemeService.ApplyToPlotModel(modelo)` e retorna.
5. **`TryParseNumero` (L361), `CriarLinha` (L664), `MalhaLineSeries` (L676) e `CriarEixo` (L684):** utilitários internos/privados; `CriarEixo` também é chamado por `MshParser.CriarModelo` para garantir eixos idênticos nos dois fluxos.

---

### 5.4 Leitor de Malhas Gmsh (`MshParser.cs`) — Guia Completo

O `MshParser.cs` (579 linhas) lê malhas no formato `.msh` do **Gmsh** (versões `2.2` e `4.1` em texto ASCII) e gera um `PlotModel` 2D com arestas deduplicadas. Assim como `MeshHelper`, nunca lança exceção em arquivos inválidos no método `Ler`: retorna `Result<MalhaMsh>` em português com o número da linha quando o erro ocorre em uma linha específica.

#### Anatomia do Formato `.msh` com os Arquivos Reais de `TopOptUI/Exemplos/`

**1. Exemplo Real — Versão `2.2` (`Exemplos/triangulos_v22.msh`):**
```text
$MeshFormat
2.2 0 8             # versão=2.2 | tipo=0 (ASCII; 1=binário) | tamanhoDados=8 bytes
$EndMeshFormat
$Nodes
4                   # total de nós
1 0 0 0             # id=1  x=0  y=0  z=0 (z é validado como finito e descartado no 2D)
2 1 0 0             # id=2  x=1  y=0  z=0
3 1 1 0             # id=3  x=1  y=1  z=0
4 0 1 0             # id=4  x=0  y=1  z=0
$EndNodes
$Elements
3                   # total de elementos
1 1 2 0 1 1 2       # id=1 | tipo=1 (linha 1D -> ignorado) | 2 tags (0, 1) | nós 1 2
2 2 2 0 1 1 2 3     # id=2 | tipo=2 (triângulo -> aceito)  | 2 tags (0, 1) | nós 1 2 3
3 2 2 0 1 1 3 4     # id=3 | tipo=2 (triângulo -> aceito)  | 2 tags (0, 1) | nós 1 3 4
$EndElements
```
Resultado em `MalhaMsh`: **4 nós**, **2 elementos** (a linha 1D é pulada) e **5 arestas únicas** (a diagonal `(1, 3)` compartilhada entre os dois triângulos é desenhada apenas uma vez).

**2. Exemplo Real — Versão `4.1` (`Exemplos/quadrilateros_v41.msh`):**
```text
$MeshFormat
4.1 0 8             # versão=4.1 | ASCII | 8 bytes
$EndMeshFormat
$Nodes
1 6 1 6             # 1 bloco | 6 nós no total | idMin=1 | idMax=6
2 1 0 6             # dimensão=2 | entidade=1 | paramétrico=0 | 6 nós neste bloco
1                   # --- primeiro vêm TODOS os IDs do bloco (um por linha) ---
2
3
4
5
6
0 0 0               # --- depois vêm TODAS as coordenadas x y z na mesma ordem ---
1 0 0
2 0 0
0 1 0
1 1 0
2 1 0
$EndNodes
$Elements
1 2 1 2             # 1 bloco | 2 elementos no total | idMin=1 | idMax=2
2 1 3 2             # dimensão=2 | entidade=1 | tipo=3 (quadrilátero) | 2 elementos no bloco
1 1 2 5 4           # elemId=1 | nós 1, 2, 5, 4
2 2 3 6 5           # elemId=2 | nós 2, 3, 6, 5
$EndElements
```
*(Se `paramétrico=1` em `$Nodes` v4.1, cada linha de coordenada traz `dimensão` números extras após `z` — por exemplo `x y z u v` quando `dimensão=2` — que o parser valida como finitos e descarta.)*

#### Explicação Método a Método (`MshParser.cs`)
| Método / Tipo | Linha | Responsabilidade detalhada |
| :--- | :---: | :--- |
| `MalhaMsh(Nos, Elementos)` | L11 | `record` com `Dictionary<int, DataPoint> Nos` e `List<int[]> Elementos`. |
| `Ler(string? caminho)` | L23 | Valida caminho/diretório, abre `FileStream` sequencial (64 KB) + `StreamReader` + `LeitorLinhas`, invoca `LerMalha` e traduz 9 famílias de exceções para `Result.Fail<MalhaMsh>` (prefixando `Linha N:` em `InvalidDataException`, `FormatException` e `OverflowException`). |
| `CriarModelo(MalhaMsh, string)` | L82 | Pré-aloca `HashSet<(int, int)>` com `min(elementos.Count * 2, Array.MaxLength)`, ignora elementos nulos ou `< 2` nós, percorre o contorno começando por `elemento[^1]` (fechando o polígono sem `%`), ignora autoarestas (`noAnterior == noAtual`), guarda sempre `(menor, maior)`, monta `List<DataPoint>` com `checked(arestas.Count * 2)`, cria `MalhaSegmentSeries` (`Tag = PlotSeriesRole.MalhaMsh`), adiciona eixos via `MeshHelper.CriarEixo` e aplica `ThemeService.ApplyToPlotModel`. |
| `LerMalha(LeitorLinhas, long)` | L138 | Loop principal de blocos usando `switch` em `ReadOnlySpan<char>`. Garante `$MeshFormat` antes de `$Nodes`/`$Elements`, barra seções duplicadas, pula blocos desconhecidos (`$PhysicalNames`, `$Entities`, etc.) via `PularSecao`, exige pelo menos 1 nó e 1 triângulo/quadrilátero, e valida com dois `foreach` aninhados (sem LINQ) se todo nó referenciado em `elementos` existe em `nos`. |
| `LerFormato(LeitorLinhas)` | L221 | Lê `versao`, `tipoArquivo` e `tamanhoDados`, exige fim da linha, rejeita binário (`tipoArquivo == 1`), rejeita `tipoArquivo != 0` ou `tamanhoDados <= 0`, aceita somente `"2.2"` ou `"4.1"` e exige `$EndMeshFormat`. |
| `LerNos(...)` | L247 | **v2.2:** lê `quantidade`, pré-aloca via `CalcularCapacidadeSegura` e lê `id x y z`. **v4.1:** lê `quantidadeBlocos`, `totalNos`, `idMin`, `idMax`, valida `idMin <= idMax`, reutiliza `idsBloco` (`Clear()` por bloco), valida `parametrico in {0, 1}`, impede soma dos blocos diferente de `totalNos`, valida cada `id` em `[idMin, idMax]` e lê coordenadas + colunas paramétricas. Exige `$EndNodes`. |
| `LerElementos(...)` | L330 | **v2.2:** lê `quantidade`, valida `id`, `tipo > 0` e cada tag como inteiro; tipos ignorados conferem apenas que há ao menos 1 token restante na linha. **v4.1:** lê cabeçalho global e por bloco, valida `tipo > 0` e soma exata dos blocos; em blocos de tipos ignorados pula `quantidadeNoBloco` linhas checando apenas `linha[0] != '$'`; em blocos aceitos pré-aloca `elementos`, valida `id` em `[idMin, idMax]` e lê conectividade. Exige `$EndElements`. |
| `PularSecao(...)` | L435 | Calcula `"$End" + abertura[1..]` e avança até encontrá-lo (ou falha se EOF). |
| `LerCoordenadasEAdicionarNo(...)` | L447 | Lê `x`, `y`, `z` + `colunasParametricas` finitos, exige fim da linha e insere com `nos.TryAdd` (rejeitando ID duplicado). |
| `LerEAdicionarElemento(...)` | L462 | Lê 3 ou 4 inteiros, rejeita nó repetido no mesmo elemento (`for j = 0..i-1`), exige fim da linha e adiciona o vetor. |
| `QuantidadeNosPorTipo(int)` | L481 | `2 → 3` (triângulo), `3 → 4` (quadrilátero), outros → `0` (ignorado). |
| `CalcularCapacidadeSegura(...)` | L492 | Retorna `min(quantidadeDesejada, tamanhoArquivoBytes / bytesMinimosPorItem, Array.MaxLength)`, impedindo OOM por cabeçalhos forjados. |
| `ProximoCampoObrigatorio`, `LerInteiro`, `LerContagem`, `LerDecimalFinito`, `GarantirFimDaLinha` | L503–L537 | Tokenização manual sem alocação sobre `ref ReadOnlySpan<char>`. `LerContagem` barra negativos; `LerDecimalFinito` usa `NumberStyles.Float` + `double.IsFinite` (rejeitando vírgula como separador de milhar). |
| `ComLinha` e `LeitorLinhas` | L543–L578 | `LeitorLinhas` rastreia `NumeroLinha`, pula linhas em branco, zera `NumeroLinha = 0` no EOF (para erros globais não citarem a última linha), e fornece `LerObrigatoria()` e `ExigirFechamento(secao, fechamento)`. |

#### Catálogo Completo das 14 Limitações Conhecidas do `MshParser`
Classificação: **escopo** (intencional para malhas 2D), **risco** (aceito sem erro, mas exige cuidado), **custo** (trade-off de desempenho/memória).

1. **Apenas versões `"2.2"` e `"4.1"` em ASCII (`LerFormato`)** — binários e versões `2.0`, `4.0`, `4.2` são rejeitados. *(escopo)*
2. **Sem comentários nem texto solto fora de blocos `$...` (`LerMalha`)** — geram erro estrutural. *(escopo)*
3. **Blocos extras (`$PhysicalNames`, `$Entities`, `$NodeData`, etc.) são pulados (`PularSecao`)** — grupos físicos e resultados ainda não são lidos. *(escopo)*
4. **Coordenada `z` é validada e descartada (`LerCoordenadasEAdicionarNo`)** — malhas 3D ficam projetadas no plano `xy` sem aviso. *(risco)*
5. **Somente triângulos (tipo 2) e quadriláteros (tipo 3) entram no modelo (`QuantidadeNosPorTipo`)** — linhas, pontos, tetraedros, hexaedros e elementos de alta ordem são ignorados (na v4.1, suas linhas só verificam não começar com `$`). *(escopo)*
6. **Não verifica IDs duplicados de elementos (`LerElementos`)** — evita alocar um `HashSet<int>` extra para grandes malhas. *(risco)*
7. **Nós isolados entram na contagem do título (`CriarModelo`)** — só ficam visíveis quando o usuário ativa *Exibir nós* (e passam a entrar no enquadramento via `MalhaNodeSeries.UpdateMaxMin`). *(risco)*
8. **Ordem dos vértices define o polígono (`CriarModelo`)** — um quadrilátero com nós cruzados (`1 2 4 3`) é desenhado em "X". *(risco)*
9. **IDs de 32 bits (`int`, até `2.147.483.647`)** — IDs de 64 bits retornam erro legível de overflow. *(escopo)*
10. **`CriarModelo` confia em malha já validada por `Ler`** — `MalhaMsh` construída manualmente com ID inexistente lança `KeyNotFoundException`. *(escopo)*
11. **Sem limite fixo de tamanho de arquivo `.msh` ou tamanho de linha em `ReadLine()`** — arquivo gigantesco sem `\n` pode consumir muita RAM durante `ReadLine()`. *(risco)*
12. **`Ler` e `CriarModelo` são síncronos (sem `CancellationToken` nem progresso)** — rodam em `Task.Run` na `MainWindow`. *(custo)*
13. **Lotes fixos de `2.000` segmentos com anti-aliasing (`MalhaSegmentSeries`)** — evita corrupção no D3D9/WPF. *(custo)*
14. **Visual aramado único sem preenchimento por região e sem tracker no clique** — usa o token `PlotMeshEdge` (`#356E9E` no claro e `#6CB2EB` no escuro). *(escopo)*

---

### 5.5 Séries Customizadas do OxyPlot

#### `MalhaSegmentSeries.cs` (137 linhas)
| Membro | Linha | Detalhe |
| :--- | :---: | :--- |
| Construtor | L23 | Valida `segmentos != null` e quantidade par (`(Count & 1) == 0`); pré-calcula `_minX`, `_maxX`, `_minY`, `_maxY` em $O(n)$. |
| `Color` / `StrokeThickness` / `Segmentos` | L54–L58 | `Color` tem `internal set` para `ThemeService.ApplyToPlotModel` recolorir sem recriar a série. |
| `GetNearestPoint` | L61 | Retorna `null` (desativa tracker). |
| `UpdateMaxMin` | L74 | Define `MinX/MaxX/MinY/MaxY` em $O(1)$ com os extremos pré-calculados. |
| `Render(IRenderContext rc)` | L86 | 1) Sai em $O(1)$ se o bounding box inteiro está fora da viewport; 2) calcula `tudoVisivel`; 3) percorre pares `(a, b)`, descarta segmentos cuja AABB está fora de `[xMin, xMax] × [yMin, yMax]`, projeta para `ScreenPoint` em `_bufferTela` (reutilizado para evitar GC) e chama `DesenharLote` (L132) a cada `2.000` segmentos (`4.000` pontos) via `rc.DrawLineSegments(..., LineJoin.Bevel)`. |

#### `MalhaNodeSeries.cs` (268 linhas)
| Membro | Linha | Detalhe |
| :--- | :---: | :--- |
| `NoSelecionado` | L7 | `internal readonly record struct NoSelecionado(int Indice, int Id, double X, double Y)`. |
| Construtor privado | L30 | Armazena arrays paralelos `_ids`, `_xs`, `_ys` (compactos e amigáveis à cache de CPU), inicia `IsVisible = false`, pré-calcula `_minX.._maxY` e aplica `ThemeService.ApplyToNodeSeries(this)`. |
| `IndiceSelecionado` | L75 | Valida `0 <= idx < _ids.Length` antes de gravar. |
| `CriarDeMalhaMsh(Dictionary<int, DataPoint>)` | L86 | Copia nós do `.msh` para os 3 vetores paralelos. |
| `CriarDeGrade(MeshConfig)` | L105 | Gera `(Nelx + 1) × (Nely + 1)` nós numerados `1..total` linha a linha (`j` de `0..Nely`, `i` de `0..Nelx`), usando `Lx`/`Ly` exatos na borda final. |
| `TentarEncontrarNoMaisProximo(ScreenPoint, double, out NoSelecionado)` | L134 | Algoritmo em 2 etapas: (1) converte `raioMaximoPx` para tolerância no espaço de dados (`tolX = raio / |XAxis.Scale|`), intersepta com `[ClipMinimum, ClipMaximum]` e descarta nós fora dessa janela com 4 comparações simples; (2) projeta apenas os candidatos remanescentes e escolhe o menor `dx² + dy² < raio²`. |
| `UpdateMaxMin()` | L196 | Publica `_minX.._maxY` quando a série está visível (`IsVisible = true`), incluindo nós isolados no enquadramento. |
| `Render(IRenderContext rc)` | L208 | Aplica culling global e por ponto, agrupa retângulos `3×3 px` em `_bufferTela` e chama `DesenharLote` (`rc.DrawRectangles`) a cada `2.000` nós. Por fim, se `_indiceSelecionado` estiver visível, desenha por cima a elipse de destaque `9×9 px` com borda `1.8 px`. |

---

## 6. Referência Completa — Interface WPF (`MainWindow` e `ShortcutsHelpWindow`)

### 6.1 Mapa de Controles `x:Name` e Ordem de Foco (`MainWindow.xaml`)

A janela principal (`Width="1100"`, `Height="680"`, `MinWidth="880"`, `MinHeight="580"`, `UseLayoutRounding="True"`) é composta por 4 faixas horizontais. Abaixo estão **todos os controles nomeados (`x:Name`)** e qual código os manipula:

#### Barra de Menus (`Grid.Row="0"`)
| `x:Name` | Tipo | Atalho / Papel | Controlado em `MainWindow.xaml.cs` |
| :--- | :--- | :--- | :--- |
| `MenuPrincipal` | `Menu` | Barra clássica acessível por `Alt+A / M / V / J` | — |
| `MenuSelecionarArquivo` | `MenuItem` | `Ctrl+O` — texto alterna entre `_Selecionar` e `_Substituir arquivo...` | `SincronizarCartaoArquivo`, `AtualizarEstadoGraficoEMenus` |
| `MenuRemoverArquivo` | `MenuItem` | Remove arquivo selecionado (`PodeRemoverArquivo`) | `AtualizarEstadoGraficoEMenus`, `MenuRemoverArquivo_Click` |
| `MenuDesfazer` | `MenuItem` | `Ctrl+Z` (`PodeDesfazer`) | `ExibirBannerUndo`, `OcultarEInvalidarUndo`, `AtualizarEstadoGraficoEMenus` |
| `MenuGerarMalha` | `MenuItem` | `F5` — espelha `BtnGerarMalhaParametros` ou `BtnGerarMalhaArquivo` conforme aba ativa | `AtualizarEstadoGraficoEMenus`, `MenuGerarMalha_Click` |
| `MenuLimparMalha` | `MenuItem` | `Ctrl+L` — habilitado quando qualquer botão Limpar está ativo | `AtualizarEstadoGraficoEMenus`, `MenuLimparMalha_Click` |
| `MenuRestaurarPadrao` | `MenuItem` | Restaura `30`, `10`, `3,0`, `1,0` (`ParametrosHabilitados`) | `AtualizarEstadoGraficoEMenus`, `MenuRestaurarPadrao_Click` |
| `MenuZoomIn` / `MenuZoomOut` / `MenuResetarZoom` | `MenuItem` | `Ctrl++` / `Ctrl+-` / `Ctrl+0` (`TemGrafico`) | `AtualizarEstadoGraficoEMenus`, `MenuZoom*_Click` |
| `MenuExibirNos` | `MenuItem` (`IsCheckable`) | `Ctrl+N` (`PodeExibirNos`), sincronizado com `BtnExibirNos` | `SincronizarEstadoNosVisual`, `AtualizarEstadoGraficoEMenus` |
| `MenuTemaSistema` / `MenuTemaClaro` / `MenuTemaEscuro` | `MenuItem` (`IsCheckable`) | Seleção exclusiva do tema ativo | `AtualizarMenuTema`, `MenuTema*_Click` |

#### Painel Lateral Esquerdo (`Grid.Column="0"`, largura `300 px`, `260..420`)
| `x:Name` | Tipo | `TabIndex` | Papel |
| :--- | :--- | :---: | :--- |
| `AbasLaterais` | `TabControl` | — | Estilo `AbaLateralControlStyle` (`UniformGrid` de 2 abas iguais). |
| `TabParametros` | `TabItem` | — | Aba 1 (`Ctrl+1`): *Parâmetros de Execução*. |
| `TxtAvisoMalhaImportada` | `TextBlock` | — | Visível apenas quando `_sessao.MshImportadoAtivo == true`. |
| `TxtNelx` / `TxtNely` / `TxtLx` / `TxtLy` | `TextBox` | `10`..`13` | Campos de entrada (`30`, `10`, `3,0`, `1,0`). `Tag="Error"` aciona borda/fundo vermelhos. |
| `BannerStatusParametros` / `ProgressParametros` / `TxtStatusParametros` | `Border` / `ProgressBar` / `TextBlock` | — | Feedback de carregamento, sucesso (4 s) ou erro da Aba 1. |
| `BtnGerarMalhaParametros` / `BtnLimparMalhaParametros` | `Button` | `14` / `15` | Ação primária verde (`BotaoGerarMalhaStyle`) e limpar neutro da Aba 1. |
| `TabArquivo` | `TabItem` | — | Aba 2 (`Ctrl+2`): *Envio de Arquivo*. |
| `DropZoneArquivo` / `TxtDropZoneTitulo` / `BtnSelecionarArquivo` | `Border` / `TextBlock` / `Button` | `20` | Área de arrastar-e-soltar (`AllowDrop="True"`). O botão oculta quando já há arquivo selecionado. |
| `CardArquivoSelecionado` / `TxtArquivoNome` / `TxtArquivoTamanho` | `Border` / `TextBlock` | — | Cartão exibindo nome (com `ToolTip = FullPath`) e tamanho formatado. |
| `BtnSubstituirArquivo` / `BtnRemoverArquivo` | `Button` | `21` / `22` | Ações sobre o arquivo no cartão. |
| `TxtNenhumArquivo` | `TextBlock` | — | Estado vazio quando não há arquivo selecionado. |
| `BannerFeedbackSelecao` / `TxtFeedbackSelecao` | `Border` / `TextBlock` | — | Aviso temporário (4 s em sucesso; fixo em erro) ao selecionar/soltar arquivo. |
| `BannerStatusArquivo` / `ProgressArquivo` / `TxtStatusArquivo` | `Border` / `ProgressBar` / `TextBlock` | — | Feedback de processamento/sucesso/erro ao gerar malha a partir do arquivo. |
| `BtnGerarMalhaArquivo` / `BtnLimparMalha` | `Button` | `24` / `25` | Ação primária verde e limpar malha/arquivo da Aba 2. |
| `BannerDesfazer` / `BtnDesfazer` / `TxtMensagemDesfazer` | `Border` / `Button` / `TextBlock` | `26` | Barra compartilhada no rodapé da coluna esquerda (fora do `TabControl`), visível em **ambas as abas** por até 8 s após remoção/limpeza. |

#### Painel do Gráfico (`Grid.Column="2"`) e Barra de Status (`Grid.Row="3"`)
| `x:Name` | Tipo | `TabIndex` | Papel |
| :--- | :--- | :---: | :--- |
| `CardGrafico` | `Border` | — | Recebe borda `FieldFocusBorder` quando `PlotView` ganha foco de teclado. |
| `TxtTituloGrafico` | `TextBlock` | — | Exibe `_sessao.ResumoGrafico` com `CharacterEllipsis`. |
| `BadgeNoSelecionado` / `TxtNoSelecionado` | `Border` / `TextBlock` | — | Pill semântica `Warning*` exibindo `Nó #Id (X; Y)` e tooltip com 10 dígitos (`G10`). |
| `BtnExibirNos` | `ToggleButton` | `IsTabStop="False"` | Switch compacto (`ChaveCompactaStyle`) sincronizado com `MenuExibirNos`. |
| `BtnZoomOut` / `BtnZoomIn` / `BtnResetarZoom` | `Button` | `IsTabStop="False"` | Controles rápidos (`BotaoCompactoStyle`, `Padding="8,2"`). |
| `PlotView` | `oxy:PlotView` | `30` | Gráfico interativo focado por `Tab` ou menu *Alternar foco*. |
| `TxtLabelEixoY` | `TextBlock` | — | Rótulo `"y"` horizontal fixo (`IsHitTestVisible="False"`). |
| `OverlayGraficoVazio` | `StackPanel` | — | Mensagem `"Nenhuma malha exibida"` enquanto `PlotView.Model == null`. |
| `TxtStatusGlobal` | `TextBlock` | — | Barra de status à esquerda (retorna a `"Pronto"` após 4 s). |

### 6.2 Referência Completa de Métodos (`MainWindow.xaml.cs`, 1.203 linhas)

| Grupo | Métodos (Linha) | Comportamento e Cuidados |
| :--- | :--- | :--- |
| **Inicialização e Foco** | `MainWindow()` (L35), `MainWindow_Loaded` (L68), `AbasLaterais_SelectionChanged` (L77), `CampoParametro_GotKeyboardFocus` (L85), `CampoParametro_PreviewMouseLeftButtonDown` (L91), `CampoParametro_KeyDown` (L100), `Parametro_TextChanged` (L109) | `TextChanged` é assinado **após** `InitializeComponent()` para não disparar na carga do XAML. `PreviewMouseLeftButtonDown` chama `Focus()` com `e.Handled = true` quando o campo ainda não tinha foco, impedindo que o clique desfaça o `SelectAll()` feito por `GotKeyboardFocus`. |
| **Atalhos Globais** | `MainWindow_PreviewKeyDown` (L124) | Intercepta teclas no túnel (`Preview`) antes dos controles filhos: `F1`, `F5`, `Esc` (prioridade: desmarcar nó → devolver foco ao painel → fechar banners), `Ctrl+Shift+OemPlus` (`Ctrl++` sem NumPad) e `Ctrl` + `1/2/O/L/N/Z/+/-/0`. `Ctrl+Z` só aciona undo global se o `TextBox` focado não tiver `CanUndo`. |
| **Aba 1 (Parâmetros)** | `BtnGerarMalhaParametros_Click` (L243), `BtnLimparMalhaParametros_Click` (L248), `ExecutarLimparMalhaParametros` (L253), `GerarMalhaParametrosAsync` (L272), `LimparErrosCamposParametros` (L316), `DestacarEFocarPrimeiroCampoInvalido` (L324), `RestaurarParametrosPadrao` (L359) | `GerarMalhaParametrosAsync` usa `await Task.Yield()` para garantir que o `ProgressBar` seja renderizado antes da geração da malha e usa `try / finally` para sempre liberar `_sessao.ProcessandoParametros`. |
| **Aba 2 (Arquivo e Drag-and-Drop)** | `BtnSelecionarArquivo_Click` (L381), `BtnSubstituirArquivo_Click` (L386), `BtnRemoverArquivo_Click` (L391), `BtnLimparMalha_Click` (L396), `ExecutarRemoverArquivo` (L401), `ExecutarLimparMalha` (L415), `BtnGerarMalhaArquivo_Click` (L431), `GerarMalhaArquivoAsync` (L436), `DropZoneArquivo_DragEnterOrOver` (L526), `DropZoneArquivo_DragLeave` (L534), `DropZoneArquivo_Drop` (L539), `SelecionarArquivoViaDialogo` (L564), `AplicarResultadoSelecao` (L584), `SincronizarCartaoArquivo` (L608) | `GerarMalhaArquivoAsync` captura `caminho` e `nomeArquivo` **antes** do `await Task.Run(...)` e trava a tela com `_sessao.ProcessandoArquivo = true` + `AtualizarEstadoGraficoEMenus()`. Se extensão for `.msh` (case-insensitive), usa `MshParser`; caso contrário, usa `MeshHelper.LerParametrosArquivo`. |
| **Desfazer (Undo)** | `ExibirBannerUndo` (L641), `OcultarEInvalidarUndo` (L661), `BtnDesfazer_Click` (L669), `DesfazerUltimaLimpeza` (L674) | `ExibirBannerUndo` cria `DispatcherTimer` de 8 s que apenas **oculta** `BannerDesfazer` (mantendo `Ctrl+Z` e `MenuDesfazer` funcionais até a próxima ação que chame `OcultarEInvalidarUndo`). |
| **Navegação e Foco** | `IrParaAbaParametros` (L701), `IrParaAbaArquivo` (L722), `SelecionarOuSubstituirArquivoGlobal` (L739), `GerarMalhaAbaAtiva` (L747), `ExecutarLimparMalhaAtiva` (L755), `AlternarFocoPainelGrafico` (L765), `FocarPainelAtivo` (L779), `PlotView_GotKeyboardFocus` (L802), `PlotView_LostKeyboardFocus` (L807) | Usa `Dispatcher.BeginInvoke(DispatcherPriority.Input, ...)` ao trocar de aba para que o WPF monte o conteúdo da nova `TabItem` antes de mover o foco de teclado. |
| **Nós e Câmera OxyPlot** | `BtnExibirNos_Click` (L812), `MenuExibirNos_Click` (L817), `DefinirExibicaoNos` (L822), `DefinirNoSelecionado` (L836), `SincronizarEstadoNosVisual` (L853), `SincronizarBadgeNoSelecionado` (L860), `PlotView_PreviewMouseLeftButtonDown` (L876), `PlotView_PreviewKeyDown` (L899), `ZoomGrafico` (L951), `MoverGrafico` (L960), `ResetarZoomGrafico` (L966) | `DefinirExibicaoNos` chama `PlotView.InvalidatePlot(true)` (`updateData: true`) para que `MalhaNodeSeries.UpdateMaxMin()` atualize os limites dos eixos; `DefinirNoSelecionado` e câmera usam `InvalidatePlot(false)` (redesenho rápido sem recalcular dados). |
| **Temas, Menus e Ajuda** | `OnThemeChanged` (L975), `MenuTema*_Click` (L990–L992), `SelecionarTema` (L994), `AtualizarMenuTema` (L1000), `Menu*_Click` (L1007–L1021), `AbrirAjuda` (L1023) | `OnThemeChanged` compara `_temaEscuroAplicado == ThemeService.IsDarkActive` para evitar redesenhar o gráfico quando o usuário alterna entre `System` (claro) e `Light` (mesma paleta efetiva). `AbrirAjuda` salva e restaura `Keyboard.FocusedElement` ao fechar o modal. |
| **Sincronização, Banners e Timers** | `AtualizarEstadoGraficoEMenus` (L1035), `AtualizarStatusGlobal` (L1082), `OcultarBannersVisiveis` (L1091), `MostrarFeedbackSelecao` (L1123), `EsconderFeedbackSelecao` (L1135), `AtualizarBannerStatus` (L1141), `AgendarSumicoAviso` (L1162), `PararTemporizadorAviso` (L1177), `AtualizarDestaqueDropZone` (L1183), `AplicarTemaBanner` (L1189) | `_temporizadoresAviso` mapeia cada `UIElement` ao seu `DispatcherTimer` ativo; `PararTemporizadorAviso` sempre cancela o timer anterior antes de criar um novo, impedindo que um timer antigo feche prematuramente uma mensagem nova. `AplicarTemaBanner` usa `SetResourceReference` (equivalente em C# a `{DynamicResource}`) para banners reagirem à troca de tema mesmo enquanto visíveis. |

### 6.3 Janela de Ajuda (`ShortcutsHelpWindow.xaml` e `.cs`)
- **Controles `x:Name`:** `AbasAjuda`, `TabAtalhos`, `ListaAtalhosGlobais`, `ListaAtalhosGrafico`, `ListaTeclasAlt`, `TabFormatos`, `BtnFechar`.
- **Métodos (`ShortcutsHelpWindow.xaml.cs`, 65 linhas):**
  - `ShortcutsHelpWindow(bool abrirAbaFormatos)` (L11): preenche os 3 `ItemsControl` com `ShortcutDocItem(Tecla, Descricao)`, seleciona `TabFormatos` quando aberta por *Ajuda > Formatos de arquivo aceitos*, aplica `WindowTitleBarTheme.Apply` em `SourceInitialized` e assina/desassina `ThemeService.ThemeChanged`.
  - `OnThemeChanged` (L49): atualiza a barra de título DWM se o tema mudar com a ajuda aberta.
  - `Window_Loaded` (L54): foca `BtnFechar` (`IsCancel="True" IsDefault="True"`).
  - `BtnFechar_Click` (L59): chama `Close()`.

---

## 7. Sistema de Temas, Paleta WCAG AA e Estilos XAML (`Themes/*`)

### 7.1 `Themes/ThemeService.cs` (376 linhas) — Método a Método

| Membro | Linha | Detalhe |
| :--- | :---: | :--- |
| `AppTheme` / `PlotSeriesRole` | L14 / L21 | Enums de escolha do usuário (`System`, `Light`, `Dark`) e papel visual da série (`MalhaMsh`, `Grade`, `Contorno`, `Engaste`, `Hachuras`). |
| `DefaultSettingsPath` | L53 | `%LocalAppData%\TopOptUI\settings.json`. |
| `Initialize()` | L57 | Chama `Apply(LoadSavedTheme(), persist: false)` no `App.OnStartup`. |
| `Apply(AppTheme, bool persist = true)` | L62 | Atualiza `CurrentTheme`, ativa/desativa listener do Windows (`theme == AppTheme.System`), chama `AplicarEfetivo`, persiste no JSON se `persist == true`, e garante o disparo de `ThemeChanged` caso a escolha mude sem mudar claro/escuro. |
| `LoadSavedTheme(string?)` | L76 | Se o arquivo não existe, está vazio ou excede `64 KB`, retorna `AppTheme.System`. Faz parsing estrito de `{ "theme": "..." }` aceitando apenas `"System"`, `"Light"` ou `"Dark"` (case-insensitive). |
| `SaveTheme(AppTheme, string?)` | L113 | Garante criação do diretório, serializa `ThemeConfig` indentado e grava em disco (erros de I/O geram apenas `Trace.TraceWarning`, sem travar o app). |
| `Shutdown()` | L132 | Remove listener de `SystemEvents.UserPreferenceChanged` no `App.OnExit`. |
| `ApplyToPlotModel(PlotModel?)` | L137 | Aplica cores de fundo, borda, título, seleção, todos os eixos (`TextColor`, `TitleColor`, `TicklineColor`, `AxislineColor`, `Major/Minor/ExtraGridlineColor`) e todas as séries (`MalhaNodeSeries` ou `MalhaSegmentSeries`/`LineSeries` via `serie.Tag is PlotSeriesRole`). |
| `ApplyToNodeSeries(MalhaNodeSeries?)` | L195 | Aplica `PlotNode`, `PlotNodeSelected` e `PlotNodeSelectedBorder` usando o snapshot `ObterPaletaPlot()`. |
| `ResolveIsDark(AppTheme, bool)` | L205 | Função pura: `Dark → true`, `Light → false`, `System → systemPrefersDark`. |
| `ReadSystemPrefersDark()` | L215 | Lê `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme` (`0` = escuro; qualquer erro faz fallback para claro). |
| `AplicarEfetivo(bool usarEscuro)` | L231 | Carrega `pack://application:,,,/TopOptUI;component/Themes/{Light,Dark}.xaml`, substitui no índice encontrado por `EncontrarIndiceDicionarioTema` (L334, usando `Collection<ResourceDictionary>` sem aviso `CA1859`), atualiza `_plotPalette = ExtrairPaletaPlot(novo)` (L284 / `LerOxyColor`, L303) e dispara `ThemeChanged`. |
| `ObterPaletaPlot()` | L261 | Lê `_plotPalette` (`volatile`) em $O(1)$ de qualquer thread; se ainda nulo e estiver na UI thread, extrai sob demanda de `Application.Current.Resources`. |
| `AtualizarObservadorSistema` / `OnUserPreferenceChanged` | L352 / L365 | Registra/desregistra `SystemEvents.UserPreferenceChanged` e reage a mudanças do Windows (`UserPreferenceCategory.General`) via `Dispatcher.BeginInvoke`. |

### 7.2 `Themes/WindowTitleBarTheme.cs` (41 linhas)
- `Apply(Window window, bool useDarkMode)` (L15): lê `HWND` via `WindowInteropHelper(window).Handle`, tenta `DwmSetWindowAttribute(hwnd, 20, ref valor, sizeof(int))` (Windows 10 20H1+/11) e faz fallback para atributo `19` (builds antigas do Windows 10), protegendo contra `DllNotFoundException` / `EntryPointNotFoundException`.

### 7.3 Catálogo Completo dos 52 Tokens de Cor (`Light.xaml` vs `Dark.xaml`)

Todos os 28 pares críticos de contraste foram verificados matematicamente por luminância relativa sRGB e atendem **WCAG AA** (`>= 4,5:1` para texto; `>= 3,0:1` para controles/gráfico):

| Grupo | Token (`x:Key`) | `Light.xaml` | `Dark.xaml` | Uso Principal / Contraste Medido |
| :--- | :--- | :---: | :---: | :--- |
| **Superfícies** | `Surface` | `#F4F6F8` | `#1E2023` | Fundo base das janelas (`MainWindow`, `ShortcutsHelpWindow`) |
| | `SurfaceAlt` | `#FFFFFF` | `#24272B` | Painel lateral, menus, popups, cartões, `CardGrafico` |
| | `SurfaceSubtle` | `#FAFBFD` | `#282C31` | Dropzone, cabeçalho do gráfico, `BannerDesfazer`, blocos de código na Ajuda |
| | `StatusBarBackground` | `#F8FAFC` | `#1B1D20` | Barra de status inferior |
| | `PlotBackground` | `#FFFFFF` | `#1B1D20` | Fundo do `PlotView` e `PlotArea` do OxyPlot |
| **Textos** | `TextPrimary` | `#1F2933` | `#E6E8EB` | Títulos, texto em `TextBox`, botões neutros (**13,62:1** / **13,30:1** sobre `Surface`) |
| | `TextBody` | `#333C45` | `#D0D4D9` | Corpo de texto, labels, itens de menu (**11,21:1** / **10,07:1** sobre `SurfaceAlt`) |
| | `TextSecondary` | `#52606D` | `#A3ACB5` | Subtítulos, dicas, atalhos, eixos (**6,46:1** / **6,52:1** sobre `SurfaceAlt`) |
| | `TextDisabled` | `#7A8694` | `#727A84` | Itens de menu e campos desabilitados |
| **Bordas** | `Border` | `#D5DBE1` | `#3A3F46` | Divisores principais, cartões, popups |
| | `BorderSubtle` | `#E2E7EC` | `#31363C` | Separadores suaves de menu e linhas da Ajuda |
| | `BorderStrong` | `#8A96A3` | `#6F7882` | Preview do `GridSplitter`, borda de `TrackerControl` |
| **Cabeçalho IFF** | `HeaderBackground` | `#1E5631` | `#173F25` | Faixa superior institucional |
| | `HeaderBorder` | `#163F24` | `#102D1A` | Linha inferior da faixa institucional |
| | `HeaderText` | `#FFFFFF` | `#E6ECE8` | Título `"Instituto Federal Fluminense"` (**8,64:1** / **9,88:1**) |
| | `HeaderSubtitle` | `#D4E7DA` | `#B8D4C1` | Subtítulo `"Otimização Topológica e MEF"` (**6,68:1** / **7,45:1**) |
| **Ação Primária** | `Accent` | `#237A32` | `#268036` | Botões *Gerar Malha*, `ProgressBar`, switch ligado (**5,38:1** / **3,02:1** sobre `SurfaceAlt`) |
| | `AccentHover` | `#1C6328` | `#1F6B2D` | Hover do botão primário |
| | `AccentPressed` | `#154D1F` | `#185523` | Pressionado do botão primário |
| | `AccentText` | `#FFFFFF` | `#F4F7F5` | Texto do botão primário e polegar do switch (**5,38:1** / **4,61:1** sobre `Accent`) |
| **Campos** | `FieldBackground` | `#FFFFFF` | `#1B1D20` | Fundo do `TextBox` |
| | `FieldDisabledBackground` | `#ECEFF3` | `#202327` | Fundo do `TextBox` quando bloqueado por `.msh` |
| | `FieldBorder` | `#86929E` | `#6F7882` | Borda padrão de `TextBox` e botões neutros (**3,17:1** / **3,35:1**) |
| | `FieldHoverBorder` | `#5C6975` | `#8F98A3` | Borda em hover |
| | `FieldFocusBorder` | `#1E5631` | `#43A854` | Anel de foco de teclado, cursor (`CaretBrush`), aba selecionada, checkmark de menu |
| **Controles** | `ButtonNeutralBackground` | `#F5F6F7` | `#2D3136` | Fundo dos botões neutros/compactos e pills de atalho |
| | `ButtonNeutralHover` | `#E9EDF1` | `#353A40` | Hover de botões neutros, menus e abas |
| | `ButtonNeutralPressed` | `#DCE2E8` | `#3E444B` | Pressionado de botões neutros |
| | `SwitchTrackOff` | `#808C98` | `#7B848E` | Trilha do switch *Nós* desligado (**3,17:1** / **3,45:1** sobre `ButtonNeutralBackground`) |
| | `ProgressTrack` | `#DDE7DF` | `#2A352D` | Trilha do `ProgressBar` |
| | `Disabled` | `#9AA5B1` | `#5A6169` | Token genérico de estado desabilitado |
| **Semânticos** | `Success` / `SuccessBackground` / `SuccessBorder` | `#1B5E2E` / `#EFF7F1` / `#7FB58E` | `#9BE0AE` / `#1B3122` / `#336642` | Banners de sucesso, switch ligado, destaque da DropZone (**7,16:1** / **9,06:1**) |
| | `Danger` / `DangerBackground` / `DangerBorder` | `#A61B1B` / `#FEF2F2` / `#C93B3B` | `#F7A1A1` / `#381E20` / `#EF6461` | Banners de erro e `TextBox` com `Tag="Error"` (**6,87:1** / **7,69:1**) |
| | `Warning` / `WarningBackground` / `WarningBorder` | `#8A4B08` / `#FFFBEB` / `#D97706` | `#F6CF7B` / `#362B16` / `#B8862D` | `BadgeNoSelecionado` (**6,55:1** / **9,33:1**) |
| **Outros UI** | `SelectionBackground` | `#C6E7CE` | `#245230` | Seleção de texto em `TextBox` (`SelectionOpacity="0.85"`) |
| | `TooltipBackground` / `TooltipBorder` / `TooltipText` | `#1F2933` / `#333C45` / `#F4F6F8` | `#2F3338` / `#4A5058` / `#E6E8EB` | Tooltips globais |
| | `ScrollBarTrack` / `ScrollBarThumb` / `ScrollBarThumbHover` | `#F0F2F5` / `#B8C1CA` / `#8E99A4` | `#202327` / `#4B525A` / `#636B75` | Barra de rolagem fina (`10 px`) |
| **OxyPlot** | `PlotMeshEdge` | `#356E9E` | `#6CB2EB` | Arestas de malhas `.msh` |
| | `PlotGrid` | `#C8D0D8` | `#464C54` | Grade interna da malha paramétrica |
| | `PlotGridlineMajor` / `PlotGridlineMinor` | `#E2E7EC` / `#EEF1F4` | `#2E333A` / `#25292F` | Linhas de grade principais e secundárias dos eixos |
| | `PlotContour` | `#1F2933` | `#D8DDE2` | Retângulo de contorno da malha paramétrica |
| | `PlotBoundaryCondition` | `#B22222` | `#EF6461` | Engaste e hachuras na borda esquerda |
| | `PlotAxisLine` | `#4B5563` | `#6E7681` | Moldura `PlotArea`, linhas e ticks dos eixos |
| | `PlotNode` | `#E06D06` | `#FFA726` | Pontos dos nós (**3,30:1** / **8,69:1** sobre `PlotBackground`) |
| | `PlotNodeSelected` / `PlotNodeSelectedBorder` | `#15803D` / `#FFFFFF` | `#22C55E` / `#1B1D20` | Círculo de destaque do nó selecionado e sua borda de separação |

### 7.4 Guia de `Themes/Styles.xaml` (777 linhas)

Cuidados importantes ao editar `Styles.xaml`:
1. **Nomes `PART_*` obrigatórios:** nunca renomeie `PART_Popup` (`MenuItem`), `PART_Track` (`ScrollBar`), `PART_ContentHost` (`TextBox`) ou `PART_SelectedContentHost` (`TabControl`) — o WPF busca esses nomes exatos internamente para conectar o comportamento nativo.
2. **Ordem de `ControlTemplate.Triggers` importa no WPF:** o último trigger verdadeiro vence! Exemplo no `TextBox` (L417–L435): `IsMouseOver` → `IsKeyboardFocused` → `Tag="Error"` → `IsEnabled="False"`. Assim, um campo com erro continua vermelho mesmo quando focado, mas fica visualmente desabilitado se `IsEnabled="False"`.
3. **`Padding="{TemplateBinding Padding}"`:** mantido tanto em `BotaoGerarMalhaStyle` (L463) quanto em `BotaoNeutroStyle` (L508) para que estilos derivados como `BotaoCompactoStyle` (`Padding="8,2"`) funcionem de fato.
4. **MenuItem (`OverridesDefaultStyle="True"`):** usa 4 `ControlTemplate` distintos selecionados pelo `Trigger Property="Role"`: `TopLevelHeader`, `TopLevelItem`, `SubmenuHeader` (com seta à direita) e `SubmenuItem` (com coluna `20 px` para checkmark + `SharedSizeGroup="MenuItemIGTColumnGroup"` para alinhar todos os atalhos à direita).

---

## 8. Fronteira C++/CLI, Complexidade, Memória e Tabela de Constantes

### 8.1 Fronteira `TopOptBridge` (`Bridge.h`) e `TopOptNative` (`TopOptNative.h/.cpp`)
```cpp
// TopOptNative/TopOptNative.h
struct dados_otimizacao {
    double modulo_elasticidade;
    double carga;
    int max_iteracoes;
};
extern "C" TOPOPT_API double executar_otimizacao(const dados_otimizacao& dados, double* resultados);
```
```cpp
// TopOptBridge/Bridge.h — assinatura chamada pelo C#:
// double retorno = top_opt_bridge.solver.calcular(modulo, carga, iteracoes, resultados);
```
Validações já garantidas na ponte antes de fixar o vetor gerenciado com `pin_ptr<double>`:
- `modulo` finito e `> 0.0`; `carga` finito; `iteracoes >= 0`;
- `resultados != nullptr` e `resultados->Length >= iteracoes`;
- Quando `iteracoes == 0`, chama `executar_otimizacao(dados, nullptr)` sem indexar `&resultados[0]`.

### 8.2 Complexidade e Consumo de Memória Estimado

| Operação | Tempo | Memória Principal | Observação |
| :--- | :---: | :--- | :--- |
| `MshParser.Ler` | $O(N + E)$ | ~32 B/nó (`Dictionary`) + ~48 B/elem (`int[]`) | Streaming em buffer de 64 KB; ~8 MB para 100k nós + 100k quads. |
| `MshParser.CriarModelo` | $O(E)$ médio | `HashSet<(int,int)>` (~2E) + `List<DataPoint>` (~4E × 16 B) | ~13 MB para 200k arestas únicas. |
| `MalhaSegmentSeries.Render` | $O(A_{\text{total}})$ culling / $O(A_{\text{vis}})$ desenho | `_bufferTela` reutilizável (máx. 4.000 `ScreenPoint` ≈ 64 KB) | Lotes de 2.000 segmentos; zero alocação de `List` por frame. |
| `MalhaNodeSeries.CriarDeGrade` | $O(N_x \cdot N_y)$ | 20 B/nó (`int` + 2 `double`) | Para `500 × 500` (`251.001` nós): ~5 MB; criado só ao ligar *Nós*. |
| `MalhaNodeSeries.TentarEncontrarNoMaisProximo` | $O(N)$ varredura linear leve | $O(1)$ | 4 comparações de `double` por nó; ~1 ms mesmo com 250k nós. |

### 8.3 Tabela Consolidada de Todas as Constantes do `TopOptUI`

| Constante | Valor | Arquivo / Linha | Por que esse valor? |
| :--- | :---: | :--- | :--- |
| `NelxPadrao`, `NelyPadrao`, `LxPadrao`, `LyPadrao` | `"30"`, `"10"`, `"3,0"`, `"1,0"` | `MainWindow.xaml.cs:24–27` | Viga engastada 3:1 clássica de otimização topológica (MBB/cantilever). |
| `RaioSelecaoNoPx` | `10.0` px | `MainWindow.xaml.cs:28` | Área confortável de clique ao redor de um nó de `3×3 px`. |
| `LimiteElementos` | `500` | `MeshHelper.cs:72` | Limita grade paramétrica a no máximo `500 × 500` (`251.001` nós) para fluidez. |
| `MaxHachuras` | `20` | `MeshHelper.cs:73` | Evita poluição visual no engaste quando `nely` é alto. |
| `TamanhoBufferLeitura` | `64 KB` | `MeshHelper.cs:74`, `MshParser.cs:17` | Reduz syscalls de leitura sequencial em arquivos grandes. |
| `TamanhoMaximoArquivoBytes` | `10 MB` | `MeshHelper.cs:75` | Teto de segurança para arquivos de texto de parâmetros. |
| `TipoTriangulo` / `TipoQuadrilatero` | `2` / `3` | `MshParser.cs:15–16` | Códigos oficiais da especificação Gmsh para triângulo linear e quadrilátero linear. |
| `BytesMinimosPorNo` / `BytesMinimosPorElemento` | `7` / `7` | `MshParser.cs:18–19` | Piso físico de bytes por linha (ex.: `"1 0 0 0"`) para limitar `EnsureCapacity`. |
| `MaxSegmentosPorLote` / `MaxNosPorLote` | `2_000` | `MalhaSegmentSeries.cs:12`, `MalhaNodeSeries.cs:14` | Mantém vértices muito abaixo do limite de 65.535 (16 bits) do WPF/Direct3D 9. |
| `TamanhoPontoPx` / `DiametroSelecionadoPx` | `3.0` / `9.0` px | `MalhaNodeSeries.cs:15–18` | Visibilidade equilibrada entre densidade de nós e destaque do selecionado. |
| `TamanhoMaximoConfigBytes` | `64 KB` | `ThemeService.cs:40` | Protege a leitura do `settings.json` contra arquivos corrompidos/enormes. |
| `DwmwaUseImmersiveDarkMode` / `Before20H1` | `20` / `19` | `WindowTitleBarTheme.cs:12–13` | Atributos Win32 oficiais do `dwmapi.dll` no Windows 10/11. |
| Expiração de avisos / status / undo | `4 s` / `4 s` / `8 s` | `MainWindow.xaml.cs:39, 649, 1166` | Status e banners de sucesso somem rápido; desfazer dá janela maior para reação. |
| Passo de pan / fatores de zoom | `0.12` / `1.25` e `0.8` | `MainWindow.xaml.cs:183, 232, 916` | `1.25 × 0.8 = 1.0` (aproximar e afastar retornam exatamente à mesma escala). |

---

## 9. Receitas Práticas para Novos Mantenedores

### Receita 1: Adicionar um Novo Parâmetro de Entrada (ex.: `volfrac`)
1. **Domínio (`MeshHelper.cs`):** adicione o campo em `MeshConfig` (ou crie um `record OptimizationParams` separado se for parâmetro de otimização e não de malha) e valide com `Result.Fail<...>` em português.
2. **XAML (`MainWindow.xaml`):** adicione `<Label Target="{Binding ElementName=TxtVolfrac}"/>` + `<TextBox x:Name="TxtVolfrac" TabIndex="..."/>` usando os mesmos handlers (`GotKeyboardFocus`, `PreviewMouseLeftButtonDown`, `KeyDown`).
3. **Code-Behind (`MainWindow.xaml.cs`):** assine `TxtVolfrac.TextChanged += Parametro_TextChanged` no construtor (depois de `InitializeComponent()`) e atualize `LimparErrosCamposParametros`, `DestacarEFocarPrimeiroCampoInvalido`, `RestaurarParametrosPadrao` e `AtualizarEstadoGraficoEMenus`.

### Receita 2: Adicionar um Novo Atalho de Teclado
1. Adicione o `MenuItem` em `MainWindow.xaml` com `InputGestureText` e tecla de acesso (`_`).
2. Trate a tecla em `MainWindow_PreviewKeyDown` (global) ou `PlotView_PreviewKeyDown` (somente com foco no gráfico), marcando `e.Handled = true`. Se usar `+`, lembre de tratar `ModifierKeys.Shift` para teclados sem NumPad.
3. Atualize as listas em `ShortcutsHelpWindow.xaml.cs` para manter o modal `F1` 100% sincronizado.

### Receita 3: Adicionar um Novo Token de Cor / Nova Camada no OxyPlot
1. Cadastre a mesma `x:Key` em **`Themes/Light.xaml` e `Themes/Dark.xaml`** (conferindo contraste WCAG AA).
2. No XAML, use **sempre** `{DynamicResource MinhaChave}` (em C#, use `elemento.SetResourceReference(Prop, "MinhaChave")`).
3. Se for usado no OxyPlot: adicione o campo em `PlotThemePalette` + `ExtrairPaletaPlot` (`ThemeService.cs`), crie um valor em `PlotSeriesRole`, defina `serie.Tag = PlotSeriesRole.NovoPapel` e mapeie no `switch` de `ApplyToPlotModel`.

### Receita 4: Conectar a Execução do Solver Nativo (`TopOptBridge`) na UI
```csharp
// Exemplo de padrão seguro para chamar o solver sem travar a UI:
private async Task ExecutarSolverAsync(double modulo, double carga, int iteracoes, CancellationToken ct)
{
    if (_sessao.EstaProcessando)
        return;

    var resultados = new double[iteracoes];
    _sessao.ProcessandoParametros = true; // ou nova flag ProcessandoSolver em MeshSession
    AtualizarEstadoGraficoEMenus();
    try
    {
        var volume = await Task.Run(() =>
            top_opt_bridge.solver.calcular(modulo, carga, iteracoes, resultados), ct);

        // Aqui já estamos de volta na thread de UI: seguro atualizar PlotView e textos!
        AtualizarStatusGlobal($"Otimização concluída (retorno: {volume:G4}).");
    }
    catch (OperationCanceledException)
    {
        AtualizarStatusGlobal("Otimização cancelada.");
    }
    finally
    {
        _sessao.ProcessandoParametros = false;
        AtualizarEstadoGraficoEMenus();
    }
}
```

### Receita 5: Usar `MeshSession.NoSelecionado` para Atribuir Condições de Contorno (Apoios / Cargas)
Quando implementar apoios/forças nodais:
1. Guarde dicionários de apoios/cargas **em `MeshSession`** (indexados pelo `Id` do nó de `NoSelecionado`), limpando-os em `LimparGraficoENos()` e incluindo-os em `UndoSnapshot`.
2. Crie séries customizadas leves (seguindo o padrão de `MalhaSegmentSeries`/`MalhaNodeSeries` com `GetNearestPoint => null` e `PlotSeriesRole`) para desenhar setas de força e triângulos de apoio.

---

## 10. Guia de Troubleshooting, Roteiro de QA Manual e Checklist

### 10.1 Troubleshooting Rápido (Sintoma → Causa → Solução)

| Sintoma / Erro | Causa Provável | Como Resolver |
| :--- | :--- | :--- |
| `error MSB4278: "$(VCTargetsPath)\Microsoft.Cpp.Default.props" não existe` | Executou `dotnet build` em vez de `MSBuild.exe`. | Compile pelo Rider, Visual Studio ou `MSBuild.exe` (Seção 2). |
| `warning MSB3026` / `error MSB3021: arquivo bloqueado por TopOptUI` | Uma instância do `TopOptUI.exe` do mesmo perfil está aberta. | Feche a janela do `TopOptUI` aberta e recompile. |
| `FileNotFoundException: TopOptBridge.dll` ou dependência ausente ao chamar o solver | `TopOptNative.dll` não está na mesma pasta de `TopOptUI.exe` (ex.: build antigo `Any CPU` sem mapeamento). | Apague a pasta `Build\` e recompile `TopOptMEF.slnx` em `x64`. |
| `InvalidOperationException: O thread de chamada não pode acessar este objeto...` | Algum controle WPF ou `Brush` não congelado foi tocado dentro de `Task.Run`. | Mova o acesso à UI para depois do `await` ou use `Dispatcher.BeginInvoke` / `PlotThemePalette`. |
| Uma cor não muda ao alternar Claro ↔ Escuro | O XAML usou `{StaticResource ...}` ou `#HEX` fixo, ou o C# usou `control.Background = ...` em vez de `SetResourceReference`. | Troque para `{DynamicResource ...}` (XAML) ou `SetResourceReference` (C#). |
| Tema salvo voltou para `Sistema` sozinho | `%LocalAppData%\TopOptUI\settings.json` foi editado manualmente com valor fora de `System`/`Light`/`Dark` ou JSON inválido. | Selecione novamente em *Visualizar > Tema* (sobrescreve o JSON). |
| `MshParser` falha com `"Linha N: O arquivo .msh contém um número em formato inválido."` | Arquivo `.msh` com vírgula decimal (`1,5`), arquivo binário ou colunas inesperadas na linha `N`. | Abra o `.msh` na linha `N`; no Gmsh, exporte sempre em **ASCII (v2.2 ou v4.1)** com ponto decimal. |
| Clique esquerdo não seleciona nó | Chave *Nós* (`Ctrl+N`) está desligada, há tecla modificadora pressionada (`Ctrl`/`Shift`), ou o clique foi a mais de `10 px` do nó. | Ligue *Nós* (`Ctrl+N`), aproxime o zoom (`Ctrl++` ou roda do mouse) e clique com botão esquerdo sem modificadores. |

### 10.2 Roteiro Completo de Teste Manual (QA)

Como o repositório não mantém projeto de testes automatizados versionado, execute este roteiro rápido antes de mesclar mudanças relevantes na `main`:

1. **Abertura e Foco:** abrir `TopOptUI.exe` → verificar gráfico vazio (`"Nenhuma malha exibida"`), `TxtNelx` focado e selecionado, botões de zoom/nós/limpar desabilitados.
2. **Aba 1 (Parâmetros):**
   - Digitar `nelx = 0` e pressionar `Enter` → verificar banner vermelho, `TxtNelx` com fundo/borda vermelhos e foco no campo.
   - Corrigir para `30` e pressionar `Enter` → malha `30 × 10` aparece em proporção 1:1 com engaste vermelho à esquerda; clicar nas bordas **não** deve abrir popup de tracker.
   - Ativar *Nós* (`Ctrl+N`), clicar em um nó → badge âmbar aparece no cabeçalho; clicar no mesmo nó ou pressionar `Esc` desmarca.
   - Com *Nós* ligado e um nó selecionado, clicar em **Limpar** (`Ctrl+L`) → `BannerDesfazer` aparece no rodapé da barra lateral (visível na Aba 1!). Pressionar `Ctrl+Z` → malha, chave *Nós* e nó selecionado retornam juntos.
3. **Aba 2 (Arquivo `.msh` e Parâmetros):**
   - Pressionar `Ctrl+O` → confirmar que o filtro padrão já lista `.msh`, `.json`, `.txt` e `.csv`.
   - Importar `Exemplos/triangulos_v22.msh` e `Exemplos/quadrilateros_v41.msh` → confirmar contagem correta de nós/elementos, bloqueio da Aba 1 com aviso `"Malha importada: parâmetros não se aplicam."`, e desbloqueio ao clicar **Limpar**.
   - Testar um arquivo JSON com comentário e vírgula final (ou `chave=valor` com `# comentário inline`) → confirmar que gera a malha retangular e que na Aba 1 o botão **Limpar** limpa apenas o gráfico sem apagar o arquivo selecionado na Aba 2.
   - Com malha na tela e nó selecionado, remover apenas o arquivo na Aba 2 e pressionar `Ctrl+Z` → cartão volta sem perder o nó selecionado nem o zoom.
4. **Teclado e Câmera:** testar `Ctrl+1`, `Ctrl+2`, `F5`, `Ctrl+L`, `Ctrl+N`, `Ctrl++` (com `Shift+=` sem NumPad), `Ctrl+-`, `Ctrl+0`, setas com foco no gráfico (`+` com `Shift+=`), `Esc` e `F1` (verificando abas *Atalhos* e *Formatos*).
5. **Temas (Claro / Escuro / Sistema):** alternar os 3 modos em *Visualizar > Tema* com malha e nós selecionados visíveis → confirmar atualização instantânea de painéis, menus, gráfico OxyPlot, nós e barra de título nativa; fechar e reabrir o app para confirmar persistência.

### 10.3 Checklist Final Antes de Commitar
- [ ] Compilou `TopOptMEF.slnx` em `Debug|x64` e `Release|x64` com `/p:AnalysisLevel=latest-recommended /p:TreatWarningsAsErrors=true` e **0 erros / 0 avisos**?
- [ ] Passou pelo roteiro de QA manual acima (Claro + Escuro + `.msh` + parâmetros + teclado)?
- [ ] Seguiu o fluxo Git do `README.md` (branch dedicada, sem commit direto na `main`, sem apagar branches, sem `git push --force`, merge com `--no-ff`)?
- [ ] Atualizou `TopOptUI/TopOptUI.md` caso tenha adicionado/alterado métodos, atalhos, tokens de tema ou decisões arquiteturais?
