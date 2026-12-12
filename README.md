# Notchy para Windows

As notificações do Windows aparecem numa "ilha" preta no topo da tela, no estilo Dynamic Island / notch do Mac. Elas surgem com animação de mola, ficam alguns segundos e somem sozinhas. Quando chegam várias, ficam agrupadas por app. Funcionam por cima de qualquer janela, inclusive vídeos e jogos em tela cheia (modo janela sem bordas). Tudo fica guardado num histórico bonito, sem precisar abrir a central do Windows.

![Ilha de notificações e janela de histórico do Notchy](docs/preview.png)

<p align="center">
  <img src="docs/ilha.png" alt="A ilha com notificações agrupadas por app" width="380">
  &nbsp;
  <img src="docs/configuracoes.png" alt="Janela de configurações" width="380">
</p>

## Recursos

- Ilha animada no topo da tela, agrupada por app, que pausa com o mouse em cima.
- **Imagens das notificações**: a foto anexada (ex.: imagem enviada numa conversa) e a foto do contato aparecem na ilha e no histórico.
- **Histórico** com busca, separação por dia, filtro de não lidas e bolinha azul nas que você ainda não viu.
- Limpa da central do Windows o que já foi guardado no histórico.
- Pílula discreta em jogos e vídeos em tela cheia.
- Janela de configurações, som próprio, apps ignorados, iniciar com o Windows.

## Instalar (uma vez só)

1. **Instale o .NET SDK** (se ainda não tiver). Abra o Terminal e rode:
   `winget install Microsoft.DotNet.SDK.10`
2. Dê dois cliques em **`COMPILAR.bat`**. Ele gera `dist\NotchyWin.exe` e já abre o programa.
3. **Permita o acesso às notificações.** Na primeira vez, o Windows abre *Privacidade e segurança > Notificações*. Ative o acesso às notificações e permita que os apps leiam as suas notificações. O Notchy percebe sozinho quando você liberar.
4. **Desligue os banners do Windows:** *Configurações > Sistema > Notificações > Não incomodar* = **Ativado**.
   Em *Definir notificações prioritárias*, tire os apps da lista para nenhum deles furar o bloqueio.
   Assim o Windows deixa de mostrar o banner feio e manda tudo direto para a central em silêncio. O Notchy lê de lá e mostra a ilha (com som próprio, se você quiser).
5. Clique com o botão direito no ícone do Notchy na bandeja e marque **Iniciar com o Windows**.

## Como usar

| Ação | O que faz |
|---|---|
| Passar o mouse na ilha | Pausa o tempo e expande para mostrar as notificações anteriores de cada app |
| Clicar num cartão | Abre o app que enviou e dispensa o cartão |
| Botão **x** no cartão | Dispensa só aquele app |
| Botão direito na ilha | Dispensa tudo |
| Clique esquerdo no ícone da bandeja | Reabre as últimas notificações na ilha |
| **Dois cliques** no ícone da bandeja | Abre o **Histórico** com tudo o que chegou |

Em jogos e vídeos em tela cheia, aparece só uma pílula fina (ícone + título + contador). Passe o mouse em cima para expandir. A ilha aparece no monitor onde está a janela em foco.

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
| `som` / `somEmTelaCheia` | true / false | toca o som de notificação do Windows |
| `arquivoSom` | vazio | caminho de um `.wav` seu |
| `abrirAppAoClicar` | true | |
| `ignorarApps` | `[]` | ex.: `["Teams", "Steam"]`: esses apps continuam com o banner do Windows |
| `maxAppsVisiveis` | 4 | 1 a 6 |
| `escala` | 1.0 | 0.8 a 1.6 |

**`supressao: "remover"`** é a alternativa se você não quiser usar o Não incomodar: o Notchy apaga a notificação nativa assim que ela chega. O banner do Windows ainda pode piscar por uma fração de segundo, e a notificação some da central.

## Limitações (do próprio Windows)

- **Jogos em tela cheia exclusiva** não deixam nenhuma janela ficar por cima. Use *Janela sem bordas* (borderless) no jogo. A maioria dos jogos atuais já usa esse modo.
- Botões e o campo de resposta rápida das notificações não aparecem. Clicar abre o app, mas não a conversa específica.
- As imagens são lidas do banco de notificações do próprio Windows. Se o app apagar o arquivo da imagem antes, ou a imagem vier de um endereço que não abre, a notificação aparece só com o texto.
- Programas antigos que não usam o sistema de notificações do Windows (balões próprios) não são capturados.
- Apps sem pacote não recebem o aviso instantâneo do Windows, então o Notchy confere a lista a cada 0,3 s (`intervaloLeituraMs`). O uso de CPU é desprezível.

Se algo der errado, veja `%AppData%\NotchyWin\log.txt`. Os dados ficam em `%AppData%\NotchyWin` (configurações, `historico.json`, ícones e imagens).

## Licença

Distribuído sob a [Licença MIT](LICENSE). Você pode usar, modificar e distribuir, **desde que mantenha o aviso de copyright e dê o crédito ao autor**: Jean Fernandes ([@jeansf](https://github.com/jeansf)), com link para este repositório.
