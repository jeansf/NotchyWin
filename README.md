# Notchy para Windows

As notificações do Windows aparecem numa "ilha" preta no topo da tela, no estilo Dynamic Island / notch do Mac. Elas surgem com animação de mola, ficam alguns segundos e somem sozinhas. Quando chegam várias, ficam agrupadas por app. Funcionam por cima de qualquer janela, inclusive vídeos e jogos em tela cheia (modo janela sem bordas). Tudo fica guardado no painel do relógio, agrupado por app, sem precisar abrir a central do Windows.

![Ilha de notificações e painel de notificações do Notchy](docs/preview.png)

<p align="center">
  <img src="docs/ilha.png" alt="A ilha com notificações agrupadas por app" width="380">
  &nbsp;
  <img src="docs/configuracoes.png" alt="Janela de configurações" width="380">
</p>

<p align="center">
  <img src="docs/relogio.png" alt="Relógio em repouso no topo da tela, com data, hora e sininho com o contador de não lidas" width="200">
</p>
<p align="center">
  <img src="docs/painel.png" alt="Aba Notificações do painel do relógio, com os botões de ação" width="380">
  &nbsp;
  <img src="docs/calendario.png" alt="Aba Calendário do painel do relógio" width="380">
</p>
<p align="center">
  <img src="docs/midia.png" alt="Aba Mídia com capa, progresso e controles" width="380">
  &nbsp;
  <img src="docs/copiados.png" alt="Aba Copiados com o histórico da área de transferência" width="380">
</p>

**Fundo de vidro** (opção *Fundo > Vidro*, o mesmo visual do DockWin):

<p align="center">
  <img src="docs/vidro-relogio.png" alt="Relógio com fundo de vidro, mostrando a capa e o equalizador da música tocando" width="300">
</p>
<p align="center">
  <img src="docs/vidro-ilha.png" alt="Ilha com fundo de vidro" width="380">
  &nbsp;
  <img src="docs/vidro-midia.png" alt="Aba Mídia com fundo de vidro" width="380">
</p>

## Recursos

- **Dois fundos**: *Sólido* (o preto clássico do notch) ou *Vidro* (translúcido com borda clara, igual ao DockWin). Vale para o modo ilha e para o modo notch.
- **Controle de mídia**: com algo tocando (Spotify, YouTube no navegador, player de vídeo...), o relógio mostra a capa e um equalizador animado. Clique nele para abrir a aba **Mídia**: capa grande, título, artista, progresso e os botões anterior / tocar-pausar / próxima.
- **Área de transferência** (opcional, desligada por padrão): a aba **Copiados** guarda o que você copia com Ctrl+C, texto e imagens (até 50 itens, mais recente no topo), parecido com o Win+V do Windows. Clique num item para copiar de novo e é só colar. Conteúdo que gerenciadores de senha marcam como sigiloso não é guardado; ao desligar a opção, o histórico é apagado.
- **Ações das notificações**: quando o app permite, o clique faz o mesmo que na central (ex.: abre direto a conversa do WhatsApp) e os botões da notificação aparecem no cartão, com as mesmas cores da central (verde para confirmar, vermelho para recusar). Só aparecem os botões que o Notchy consegue executar de verdade; nos outros apps o clique abre o app, como antes.

  <p align="center"><img src="docs/acoes.png" alt="Notificação com os botões Salvar e abrir, Salvar e Recusar" width="420"></p>

- **Transição suave**: quando chega notificação, a pílula estica com efeito de mola e os cartões entram um depois do outro, saindo de um leve desfoque.

- **Relógio no topo**: quando não há notificação na tela, a ilha vira uma pílula pequena com a hora (e a data, se quiser) e um sininho com o número de não lidas. Cada parte (hora, sininho, mídia, área de transferência) liga e desliga sozinha; com todas desligadas a pílula some. Com **Ocultar automaticamente**, ela sobe e some (ou só quando há janela maximizada na tela) e volta quando o mouse encosta no topo da tela, em cima dela. Atalho: **clique do meio** na ilha liga o ocultar automaticamente e a pílula já some, seguindo a regra (com "só com janela maximizada", só se houver uma); outro clique do meio (com ela à mostra) desliga. Fora da ilha o mouse atravessa a janela: ícones e barras de título logo abaixo continuam clicáveis. Clique na hora ou na data para abrir o **calendário**, ou no sininho para ver as **notificações** ali mesmo, agrupadas por app (a mais recente em destaque), com botões para marcar tudo como lido, apagar tudo e abrir as configurações. As duas abas ficam no topo do painel.
- Ilha animada no topo da tela, agrupada por app, que pausa com o mouse em cima.
- **Som próprio**: um "plim" suave de duas notas, feito para o Notchy ([ouça aqui](docs/som-notchy.wav)). Dá para trocar pelo som do Windows ou por um `.wav` seu.
- **Imagens das notificações**: a foto anexada (ex.: imagem enviada numa conversa) e a foto do contato aparecem na ilha e no painel.
- **Agrupadas por app**: no painel, as notificações do mesmo app viram uma pilha com a mais recente em destaque e o total ao lado; clique no total para ver as outras.
- Limpa da central do Windows o que já foi guardado no histórico.
- Pílula discreta em jogos e vídeos em tela cheia.
- Janela de configurações, som próprio, apps ignorados, iniciar com o Windows.

## Instalar

1. **Baixe o instalador** `NotchyWin-<versão>-x64.msi` em [Releases](https://github.com/jeansf/NotchyWin/releases) e dê dois cliques. Ele instala só para o seu usuário (não pede administrador), já traz tudo o que precisa (não precisa instalar o .NET), cria o atalho no menu Iniciar, deixa o Notchy iniciando com o Windows e abre o programa. Depois disso o Notchy **se atualiza sozinho** (veja abaixo); para remover, use *Configurações > Aplicativos*.
   - Como o instalador não tem assinatura digital paga, o Windows SmartScreen pode avisar "O Windows protegeu o computador". Clique em *Mais informações > Executar assim mesmo*.
   - Prefere compilar? Veja [Compilar](#compilar) abaixo.
2. **Permita o acesso às notificações.** Na primeira vez, o Windows abre *Privacidade e segurança > Notificações*. Ative o acesso às notificações e permita que os apps leiam as suas notificações. O Notchy percebe sozinho quando você liberar.
3. **Desligue os banners do Windows:** *Configurações > Sistema > Notificações > Não incomodar* = **Ativado**.
   Em *Definir notificações prioritárias*, tire os apps da lista para nenhum deles furar o bloqueio.
   Assim o Windows deixa de mostrar o banner feio e manda tudo direto para a central em silêncio. O Notchy lê de lá e mostra a ilha (com som próprio, se você quiser).
4. Pronto. O Notchy abre logo ao entrar no Windows, sem esperar os outros apps da inicialização. Para não iniciar com o Windows, desmarque **Iniciar com o Windows** no menu do ícone da bandeja (desligar em Configurações › Aplicativos › Inicialização ou no Gerenciador de Tarefas também vale).

### Atualização automática

Uns 20 segundos depois de abrir, e depois a cada 6 horas, o Notchy consulta a última [Release](https://github.com/jeansf/NotchyWin/releases) no GitHub. Se houver versão nova, ele avisa na ilha, baixa o MSI, confere o tamanho e o SHA-256 informados pelo GitHub e instala em silêncio. O Notchy fecha e reabre já atualizado, sem pedir nada.

- Para checar na hora: menu da bandeja > **Procurar atualizações**. A versão instalada aparece no topo do menu.
- Para desligar: *Configurações… > Atualizações > Atualizar automaticamente*.
- Só a cópia instalada pelo MSI se atualiza. Quem roda o Notchy compilado na própria máquina (`dist\`) só recebe o aviso de que há versão nova.

## Como usar

| Ação | O que faz |
|---|---|
| Passar o mouse na ilha | Pausa o tempo e expande para mostrar as notificações anteriores de cada app |
| Clicar num cartão | Abre o app que enviou e dispensa o cartão |
| Botão **✓** no cartão | Marca aquele app como lido e tira o cartão da ilha (apagar fica no painel) |
| Botão direito na ilha | Dispensa tudo |
| Clicar na **capa** da música no relógio (aparece com algo tocando) | Abre o painel na aba **Mídia**: tocar/pausar, anterior, próxima e o progresso |
| Clicar na **hora** (ou na **data**) do relógio | Abre o painel na aba **Calendário**: mês atual com hoje em destaque, setas para os outros meses e **Hoje** para voltar; clique num dia para ver a data por extenso |
| Clicar no **sininho** do relógio | Abre o painel na aba **Notificações** (bolinha azul = não lida). No painel: ✓ marca todas como lidas, 🗑 apaga todas (clique duas vezes para confirmar), ⚙ abre as configurações, ˄ fecha. As do mesmo app ficam empilhadas: o número ao lado (ex.: **3 ˅**) abre o grupo e mostra as outras. Clicar numa notificação abre o app e marca como lida (na pilha fechada, todas do app); o **x** apaga (na pilha fechada, o grupo todo). O painel fecha sozinho quando você clica fora dele ou deixa o mouse longe por alguns segundos |
| Passar o mouse numa notificação do painel | Aparecem o **✓** (marca como lida sem abrir o app; com o grupo fechado, marca o grupo todo) e o **x** (apaga); a bolinha azul de não lida some enquanto o mouse está em cima. Clicar na notificação também marca como lida: no grupo fechado, todas daquele app |
| Clicar no cartão de um app na ilha | Abre o app (ou a conversa certa) e marca como lidas todas daquele app até a mais recente |
| Botão 🌙 na aba **Notificações** (ao lado de ✓ e 🗑) | **Pausa as notificações** (o mesmo *Pausar notificações* do menu da bandeja): elas continuam sendo guardadas, mas não aparecem nem tocam som. Pausado, o botão fica laranja e o sininho do relógio vira uma lua laranja; clique de novo para retomar |
| Clique esquerdo no ícone da bandeja | Mostra na ilha as notificações ainda não lidas (as 8 mais recentes) |
| **Dois cliques** no ícone da bandeja | Abre o painel de **Notificações** |

### Em jogos

A ilha funciona como um overlay por cima do jogo: não rouba o foco nem o mouse do jogo, aparece no monitor onde o jogo está e volta para cima na hora em que o jogo ganha o foco. Em jogos e vídeos em tela cheia aparece só uma pílula fina (ícone + título + contador); passe o mouse em cima para expandir.

- **Janela sem bordas (borderless / "tela cheia em janela")**: a ilha aparece normalmente. É o modo recomendado.
- **Tela cheia exclusiva**: o Windows não deixa nenhuma janela aparecer por cima. O Notchy percebe isso, toca o som (se *Som em tela cheia* estiver ligado), guarda as notificações e mostra todas assim que você sair do jogo ou der Alt+Tab. Elas também ficam no histórico.

Diferente do overlay do Discord, o Notchy **não injeta nada dentro do jogo**, então não tem risco com anti-cheat.

### Histórico

O Notchy guarda as últimas 1000 notificações e mostra todas no painel do relógio (sininho, dois cliques no ícone da bandeja, *bandeja > Notificações* ou `NotchyWin.exe --historico`). Elas ficam **agrupadas por app**: a mais recente aparece em destaque, com uma pilha por baixo e o total ao lado; clique no total para abrir o grupo. As que você ainda não viu têm uma bolinha azul. Passar o mouse no ícone da bandeja mostra quantas estão sem ler.

<p align="center">
  <img src="docs/grupo.png" alt="Painel com o grupo de mensagens de um app aberto" width="380">
  &nbsp;
  <img src="docs/pausado.png" alt="Painel com as notificações pausadas (botão da lua aceso)" width="380">
</p>

Com **Limpar a central do Windows** ligado (padrão), cada notificação é apagada da central do Windows alguns segundos depois de ser guardada no histórico, e ao abrir o Notchy traz para o histórico o que já estava na central.

## Configurações

Use *bandeja > Configurações…* para abrir a janela de configurações. Ao salvar, as mudanças valem na hora (o arquivo fica em `%AppData%\NotchyWin\config.json`).

| Chave | Padrão | Opções |
|---|---|---|
| `duracaoSegundos` | 5 | 2 a 30 |
| `estilo` | `ilha` | `ilha` (flutuante) ou `notch` (colado na borda de cima) |
| `aparencia` | `vidro` | `vidro` (translúcido, igual ao DockWin) ou `solido` (preto) |
| `monitor` | `ativo` | `ativo` (onde está a janela em foco) ou `principal` |
| `modoCompacto` | `telaCheia` | `telaCheia`, `sempre` ou `nunca` |
| `supressao` | `naoPerturbe` | `naoPerturbe` ou `remover` (veja abaixo) |
| `limparCentral` | true | apaga da central do Windows o que já foi para o histórico |
| `atualizarAutomaticamente` | true | procura versão nova no GitHub ao abrir e a cada 6 h e instala sozinho |
| `relogio` | true | hora na pílula do topo quando não há notificação (some em tela cheia); clique para o calendário. Desligada, as outras partes da pílula continuam |
| `sininho` | true | sininho com as não lidas na pílula; clique para as notificações. Com hora, sininho, mídia e área de transferência desligados, a pílula some e o Notchy só aparece quando chega notificação |
| `ocultarAutomaticamente` | false | a pílula some e volta quando o mouse encosta no topo da tela, em cima dela (notificações aparecem normalmente) |
| `ocultarSoMaximizada` | true | com `ocultarAutomaticamente`: só some quando há uma janela maximizada (ou encaixada no topo) na tela dela |
| `mostrarData` | false | mostra a data ao lado da hora (ex.: `ter 15 dez`) |
| `midia` | true | com algo tocando, mostra a capa no relógio e a aba **Mídia** com os controles |
| `areaTransferencia` | false | aba **Copiados** no painel com o histórico do que foi copiado (texto e imagens, até 50); desligar apaga o histórico |
| `som` / `somEmTelaCheia` | true / false | toca um som quando chega notificação |
| `tipoSom` | `notchy` | `notchy` (plim suave próprio) ou `windows` (som padrão do sistema) |
| `volumeSom` | 50 | 0 a 100 (50 = volume original do som, 100 = o dobro, 0 = mudo) |
| `arquivoSom` | vazio | caminho de um `.wav` seu (tem prioridade sobre `tipoSom`) |
| `abrirAppAoClicar` | true | |
| `ignorarApps` | `[]` | ex.: `["Teams", "Steam"]`: esses apps continuam com o banner do Windows |
| `maxAppsVisiveis` | 4 | 1 a 6 |
| `escala` | 1.0 | 0.8 a 1.6 |

**`supressao: "remover"`** é a alternativa se você não quiser usar o Não incomodar: o Notchy apaga a notificação nativa assim que ela chega. O banner do Windows ainda pode piscar por uma fração de segundo, e a notificação some da central.

## Limitações (do próprio Windows)

- **Jogos em tela cheia exclusiva** não deixam nenhuma janela ficar por cima (as notificações aparecem quando você sai do jogo). Use *Janela sem bordas* (borderless) no jogo. A maioria dos jogos atuais já usa esse modo.
- **Clique e botões** só fazem o mesmo que na central quando o app oferece isso de um jeito que outro programa pode executar: endereços (`protocol`) ou um ativador de notificações registrado (como o WhatsApp, o Outlook e o Edge). Apps que só aceitam o clique vindo do próprio Windows continuam apenas abrindo o app, e nesses os botões não aparecem. O campo de **resposta rápida** (digitar a resposta na notificação) não é suportado.
- As imagens são lidas do banco de notificações do próprio Windows. Se o app apagar o arquivo da imagem antes, ou a imagem vier de um endereço que não abre, a notificação aparece só com o texto.
- Programas antigos que não usam o sistema de notificações do Windows (balões próprios) não são capturados.
- Apps sem pacote não recebem o aviso instantâneo do Windows, então o Notchy confere a lista a cada 0,3 s (`intervaloLeituraMs`). O uso de CPU é desprezível.

Se algo der errado, veja `%AppData%\NotchyWin\log.txt`. Os dados ficam em `%AppData%\NotchyWin` (configurações, `historico.json`, ícones e imagens).

## Compilar

O build oficial roda no **GitHub Actions** ([.github/workflows/build.yml](.github/workflows/build.yml)): todo push na `main` compila, gera o MSI e **publica uma Release** com a versão `<maior>.<menor>.<número da execução>` (o `maior.menor` vem do `<Version>` em `src/NotchyWin.csproj`). Para publicar uma versão com número escolhido, crie uma tag:

```powershell
git tag v1.2.0
git push origin v1.2.0
```

Pull requests só compilam (o MSI fica em *Actions > execução > Artifacts*), sem Release.

Na sua máquina (precisa do [.NET SDK 8+](https://dotnet.microsoft.com/download)):

- **Só testar o app**: dois cliques em `COMPILAR.bat` (gera `dist\NotchyWin.exe` e abre).
- **Gerar o instalador**: `powershell -ExecutionPolicy Bypass -File installer\build.ps1 -Version 1.2.0` (gera `out\NotchyWin-1.2.0-x64.msi`; é o mesmo script do GitHub Actions).

## Licença

Distribuído sob a [Licença MIT](LICENSE). Você pode usar, modificar e distribuir, **desde que mantenha o aviso de copyright e dê o crédito ao autor**: Jean Fernandes ([@jeansf](https://github.com/jeansf)), com link para este repositório.
