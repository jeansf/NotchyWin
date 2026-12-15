# Notchy para Windows

As notificações do Windows aparecem numa "ilha" preta no topo da tela, no estilo Dynamic Island / notch do Mac. Elas surgem com animação de mola, ficam alguns segundos e somem sozinhas. Quando chegam várias, ficam agrupadas por app. Funcionam por cima de qualquer janela, inclusive vídeos e jogos em tela cheia (modo janela sem bordas). Tudo fica guardado num histórico bonito, sem precisar abrir a central do Windows.

![Ilha de notificações e janela de histórico do Notchy](docs/preview.png)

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

## Recursos

- **Relógio no topo**: quando não há notificação na tela, a ilha vira um relógio pequeno (com a data, se quiser) e um sininho com o número de não lidas. Clique na hora ou na data para abrir o **calendário**, ou no sininho para ver as **notificações** ali mesmo, com botões para marcar tudo como lido, apagar tudo, abrir o histórico e as configurações. As duas abas ficam no topo do painel.
- Ilha animada no topo da tela, agrupada por app, que pausa com o mouse em cima.
- **Som próprio**: um "plim" suave de duas notas, feito para o Notchy ([ouça aqui](docs/som-notchy.wav)). Dá para trocar pelo som do Windows ou por um `.wav` seu.
- **Imagens das notificações**: a foto anexada (ex.: imagem enviada numa conversa) e a foto do contato aparecem na ilha e no histórico.
- **Histórico** com busca, separação por dia, filtro de não lidas e bolinha azul nas que você ainda não viu.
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
4. Pronto. Para não iniciar com o Windows, desmarque **Iniciar com o Windows** no menu do ícone da bandeja.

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
| Botão **x** no cartão | Dispensa só aquele app |
| Botão direito na ilha | Dispensa tudo |
| Clicar na **hora** (ou na **data**) do relógio | Abre o painel na aba **Calendário**: mês atual com hoje em destaque, setas para os outros meses e **Hoje** para voltar; clique num dia para ver a data por extenso |
| Clicar no **sininho** do relógio | Abre o painel na aba **Notificações** (bolinha azul = não lida). No painel: ✓ marca todas como lidas, 🗑 apaga todas (clique duas vezes para confirmar), ícone de relógio abre o histórico completo, ⚙ abre as configurações, ˄ fecha. Clicar numa notificação abre o app; o **x** apaga só ela. O painel fecha sozinho quando você clica fora dele ou deixa o mouse longe por alguns segundos |
| Clique esquerdo no ícone da bandeja | Mostra na ilha as notificações ainda não lidas (as 8 mais recentes) |
| **Dois cliques** no ícone da bandeja | Abre o **Histórico** com tudo o que chegou |

### Em jogos

A ilha funciona como um overlay por cima do jogo: não rouba o foco nem o mouse do jogo, aparece no monitor onde o jogo está e volta para cima na hora em que o jogo ganha o foco. Em jogos e vídeos em tela cheia aparece só uma pílula fina (ícone + título + contador); passe o mouse em cima para expandir.

- **Janela sem bordas (borderless / "tela cheia em janela")**: a ilha aparece normalmente. É o modo recomendado.
- **Tela cheia exclusiva**: o Windows não deixa nenhuma janela aparecer por cima. O Notchy percebe isso, toca o som (se *Som em tela cheia* estiver ligado), guarda as notificações e mostra todas assim que você sair do jogo ou der Alt+Tab. Elas também ficam no histórico.

Diferente do overlay do Discord, o Notchy **não injeta nada dentro do jogo**, então não tem risco com anti-cheat.

### Histórico

A janela de histórico (dois cliques no ícone da bandeja, *bandeja > Histórico…* ou `NotchyWin.exe --historico`) guarda as últimas 1000 notificações, agrupadas por dia, com busca e filtro **Todas / Não lidas**. As que você ainda não viu têm uma bolinha azul; ao fechar a janela, todas viram lidas. Clicar numa notificação abre o app que a enviou; passando o mouse aparece o **x** para remover. No topo ficam os botões para marcar todas como lidas, limpar o histórico (pede confirmação) e abrir as configurações. Passar o mouse no ícone da bandeja mostra quantas estão sem ler.

Com **Limpar a central do Windows** ligado (padrão), cada notificação é apagada da central do Windows alguns segundos depois de ser guardada no histórico, e ao abrir o Notchy traz para o histórico o que já estava na central.

## Configurações

Use *bandeja > Configurações…* para abrir a janela de configurações. Ao salvar, as mudanças valem na hora (o arquivo fica em `%AppData%\NotchyWin\config.json`).

| Chave | Padrão | Opções |
|---|---|---|
| `duracaoSegundos` | 5 | 2 a 30 |
| `estilo` | `ilha` | `ilha` (flutuante) ou `notch` (colado na borda de cima) |
| `monitor` | `ativo` | `ativo` (onde está a janela em foco) ou `principal` |
| `modoCompacto` | `telaCheia` | `telaCheia`, `sempre` ou `nunca` |
| `supressao` | `naoPerturbe` | `naoPerturbe` ou `remover` (veja abaixo) |
| `limparCentral` | true | apaga da central do Windows o que já foi para o histórico |
| `atualizarAutomaticamente` | true | procura versão nova no GitHub ao abrir e a cada 6 h e instala sozinho |
| `relogio` | true | relógio pequeno no topo quando não há notificação (some em tela cheia); clique para abrir o painel |
| `mostrarData` | false | mostra a data ao lado da hora (ex.: `ter 15 dez`) |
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
- Botões e o campo de resposta rápida das notificações não aparecem. Clicar abre o app, mas não a conversa específica.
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
