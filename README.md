# Notes on Top (Windows)

Notas adesivas nativas para Windows (C# / WPF / .NET 10). Fica na bandeja do sistema; cada nota é uma janela limpa, sem menus.

## Uso

- **Nova nota de qualquer lugar:** `Ctrl+Alt+N` (atalho global; troque ou desative em *Atalho para nova nota* na bandeja).
- **Todas as notas e busca** (`Ctrl+Alt+F` ou bandeja): busca no texto de todas as notas, abertas e fechadas, sem
  diferenciar maiúsculas e acentos; abrir, fechar, fixar e excluir; aba **Lixeira** para restaurar (com imagens) ou
  excluir de vez.
- **Mostrar / ocultar todas as notas:** `Ctrl+Alt+M` de qualquer lugar.
- **Recolher nota:** duplo clique na faixa do topo (ou o botão —) deixa só a faixa com o título.
- **Bandeja:** botão direito → `+ Nova nota`, mostrar/ocultar notas, notas fechadas, padrões, atalho, iniciar com o Windows, sair.
  Clique simples traz as notas abertas para a frente; duplo clique cria uma nota.
- **Fechar nota:** `×` no topo, `Ctrl+W` ou `Alt+F4`. A nota continua salva e volta por *Notas fechadas* na bandeja
  (nota vazia é descartada). Para apagar de vez: engrenagem → *Excluir nota*.
- **Mover:** arraste pela faixa do topo da nota. **Redimensionar:** pelas bordas.
- **Faixa superior** (aparece ao passar o mouse): `+` nova nota, alfinete (sempre visível, `Ctrl+T`) e engrenagem.
- **Engrenagem:** cor da nota, fonte, tamanho do texto, sempre visível, definir como padrão e excluir nota.
- **Formatar:** selecione o texto e clique com o botão direito — barra com negrito, itálico, sublinhado, tachado e tamanho, mais cores do texto e marca-texto.
- **Links:** endereços e e-mails viram links ao digitar ou colar; **Ctrl+clique** abre; Ctrl+K cria link na seleção.
- **Imagens:** Ctrl+V de prints, arrastar arquivos ou "Inserir imagem…". São reduzidas (lado maior ≤ 1600 px) e
  compactadas (PNG para prints, JPEG para fotos). Clique seleciona, a alça no canto redimensiona.
- **Desenhar na imagem:** duplo clique abre o editor (seta, retângulo, círculo, marca-texto, caneta, texto, números,
  ocultar/pixelar, recortar, girar). Os desenhos ficam separados do original e podem ser alterados depois.
  Em *Editar imagens* (engrenagem ou bandeja) escolha **em janela própria** ou **direto na nota** (barra compacta
  sobre a imagem; Enter ou clique fora conclui, Esc cancela; recortar/girar pelo botão "abrir em janela").
- **Listas:** `[]` → checklist (clique na caixa para marcar) · `1. ` → numerada · `- ` → marcadores. Enter numa linha vazia encerra a lista.
- **Atalhos:** `Ctrl+B/I/U`, `Ctrl+Shift+X` tachado, `Ctrl+Shift+H` marca-texto, `Ctrl+Shift+>`/`<` tamanho,
  `Ctrl+Shift+V` colar sem formatação, `Ctrl+N` nova nota.

Dados em `%AppData%\NotesOnTop` (um JSON por nota; notas excluídas vão para `deleted`; início, saída e erros
ficam em `app.log`). Abrir o app de novo com ele já rodando traz as notas para a frente.

## Build

```bash
dotnet build NotesOnTop.sln
```

Executável único (não exige .NET instalado):

```bash
dotnet publish NotesOnTop/NotesOnTop.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=true -o publish
```

Ícone: `tools/make-icon.ps1` regenera `NotesOnTop/Assets/app.ico`.
