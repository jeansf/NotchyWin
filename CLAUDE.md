# Notchy para Windows — guia para quem for mexer no código

App de bandeja (WPF, .NET 8) que lê as notificações do Windows e as mostra numa "ilha" preta no topo da tela, no estilo Dynamic Island. O guia do usuário final está em `README.md` (com prints em `docs/`); este arquivo é para quem (pessoa ou IA) vai alterar o código. Repositório: `git@github.com:jeansf/NotchyWin.git`. Licença MIT (`LICENSE`), autor Jean Fernandes (@jeansf).

O dono do projeto fala português: responda, nomeie textos da interface e escreva comentários em português do Brasil.

## Compilar e rodar

```powershell
Get-Process NotchyWin -ErrorAction SilentlyContinue | Stop-Process -Force
dotnet publish "src\NotchyWin.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o "dist"
Start-Process ".\dist\NotchyWin.exe"
```

- É o mesmo comando do `COMPILAR.bat` (que o usuário usa com dois cliques).
- **Feche o app antes de compilar**: o `dist\NotchyWin.exe` em execução fica travado e o publish falha. O app também é instância única (mutex `NotchyWin.SingleInstance`), então uma segunda cópia se fecha sozinha.
- Quando o usuário pede "recompile e inicie", faça as três linhas acima.
- O aviso `WFAC010` (DPI no `app.manifest`) é conhecido e inofensivo; ignore.
- Não há testes automatizados. Erros de XAML (estilos, templates, bindings) **só aparecem quando a janela abre**, não na compilação. Depois de mexer em XAML, avise o usuário que vale abrir a tela para conferir, ou prefira construções XAML simples e conhecidas.
- Logs de erro: `%AppData%\NotchyWin\log.txt` (use `Log.Error(ex)` / `Log.Info(...)`, definidos em `Settings.cs`).

## Instalador e CI

- `installer/`: projeto WiX Toolset 5 (`NotchyWin.Installer.wixproj` + `Package.wxs`). MSI **por usuário** (`Scope="perUser"`, `%LocalAppData%\Programs\NotchyWin`, sem administrador), atalho no menu Iniciar, valor `HKCU\...\Run\NotchyWin` (iniciar com o Windows), `util:CloseApplication` fecha o app antes de trocar o exe, abre o app no fim. No perfil do usuário o Windows Installer exige KeyPath em HKCU: por isso cada componente tem um `RegistryValue` como KeyPath (o do exe tem GUID fixo). **Nunca mude o `UpgradeCode`**; não reutilize GUIDs fixos em outro componente.
- `installer/build.ps1 -Version X.Y.Z`: publica o app **self-contained** de arquivo único em `publish/` e gera `out/NotchyWin-X.Y.Z-x64.msi`. É o mesmo script usado no CI; mantenha a lógica de build nele, não no YAML.
- `.github/workflows/build.yml`: `windows-latest`, .NET 8. **Todo push na `main` publica uma Release** `v<maior>.<menor>.<run>` (maior.menor do `<Version>` do csproj; o run number do Actions completa) com o MSI anexado; tag `vX.Y.Z` publica Release com essa versão exata; PR só compila (artefato). Para subir de versão "de verdade" (ex.: 1.2), mude o `<Version>` no csproj. Versão do MSI: cada parte ≤ 65535.
- `COMPILAR.bat`/`dist/` continuam para testar rápido na máquina (framework-dependent).
- Git nesta máquina: MinGit portátil em `C:\Users\jeanf\Tools\MinGit\cmd\git.exe` (fora do PATH); push via SSH com a chave `id_ed25519`.

## Armadilhas do projeto

- **WPF + WinForms juntos** (`UseWPF` e `UseWindowsForms` no csproj; WinForms é usado só para o ícone da bandeja). Nomes como `Border`, `Button`, `Panel`, `Application`, `MessageBox`, `Point` existem nos dois. `ImplicitUsings` está desligado: importe os namespaces explicitamente e, nos arquivos que já têm `using System.Windows.Controls.Primitives` etc., prefira nome completo (`System.Windows.Controls.Border`) a adicionar um `using` que gere ambiguidade. Em `TrayIcon.cs` o WinForms entra com alias (`WinForms.`, `Drawing.`).
- `Nullable` está ligado: mantenha as anotações `?`.
- Alvo `net8.0-windows10.0.19041.0` (precisa das APIs WinRT de notificação). `RollForward=LatestMajor`.
- Os valores das opções de texto são em português e comparados como string em vários arquivos: `estilo` = `ilha|notch`, `monitor` = `ativo|principal`, `modoCompacto` = `telaCheia|sempre|nunca`, `supressao` = `naoPerturbe|remover`. Se mudar um valor, procure (Grep) todos os usos.

## Arquitetura (pasta `src/`)

| Arquivo | Papel |
|---|---|
| `App.xaml(.cs)` | Ponto de entrada. Instância única, carrega `Settings`, cria `IslandWindow`, `TrayIcon` e `NotificationWatcher`, pede acesso às notificações. Expõe para o menu: `ShowRecent()`, `OpenSettings()`, `SaveSettings(Settings)`, `Quit()`. `App.Settings` (estático) é a configuração atual; `App.Paused` liga/desliga a exibição. |
| `NotificationWatcher.cs` | Lê o `UserNotificationListener` do Windows **por polling** (app desktop sem pacote não recebe o evento `NotificationChanged`). A cada `IntervaloLeituraMs` compara os IDs; a primeira leitura só marca as existentes. Para cada nova: aplica `ignorarApps`, extrai título/corpo, remove a nativa se `supressao == "remover"`, descarta duplicadas (4 s), pega o ícone (com cache) e dispara `NotificationArrived`. |
| `IslandWindow.xaml(.cs)` | A ilha. Janela transparente, topmost, sem foco (`Native.MakeNoActivateToolWindow`). Fases `Hidden → Shown → Disappearing`. `Push(item)` agrupa por app (`NotificationGroup`), toca som, anima com `SpringEase`. Mouse em cima pausa o tempo e expande; botão direito dispensa tudo; clique no cartão abre o app (`Native.OpenApp`). `ApplySettings()` reaplica escala/estilo. **Relógio/painel** (`AttachHistory(history)`, opção `relogio`): sem notificação na tela a ilha fica em repouso como relógio (`_resting`, `EnterRest`, some em tela cheia pelo `_clock` de 1 s); `Disappear` encolhe para o relógio em vez de esconder; o relógio tem partes com `Tag` (`calendario` = data/hora, `notificacoes` = sininho) e o clique chama `OpenInbox(tab)`; o painel tem abas (`SelectTab`): Notificações (lista virtualizada de `InboxRow` montada em `RebuildInboxRows`: um grupo por app, o mais recente em destaque com pilha e total; o total abre/fecha o grupo (`ToggleGroup`, `_expanded`); com o grupo fechado, clique e x valem para o grupo todo; ler tudo / apagar tudo com 2º clique) e Calendário (`BuildCalendar`, grade 6×7 montada em código, domingo primeiro, setas de mês e Hoje); opção `mostrarData` liga a data, `CloseInbox()` ao clicar fora (gancho de mouse `WH_MOUSE_LL` ligado só com o painel aberto; a troca de foco não basta, clicar de novo na mesma janela não gera evento), mouse longe 6 s, botão direito ou ˄; com o painel aberto, notificação nova só toca som. `_closed` impede reagir depois de fechada (o histórico ainda muda no `OnExit`). `ShowRecent(itens)` mostra os itens que o App manda (as 8 não lidas mais recentes do `App.History`, convertidas em `NotificationItem`). `_gen` invalida callbacks de animações antigas. |
| `Models.cs` | `NotificationItem` (uma notificação; `NotificationItem.Internal(...)` cria avisos do próprio Notchy, com `AppId = "notchy.sistema"`, que não tocam som nem vão para o histórico), `NotificationGroup` (pilha por app, `INotifyPropertyChanged`, propriedades de exibição usadas pelos bindings do XAML), `Palette` (cor do avatar por nome), `SpringEase` (easing de mola). |
| `Settings.cs` | Classe `Settings` serializada em JSON em `%AppData%\NotchyWin\config.json` (nomes de chave em português via `JsonPropertyName`). `Load(out firstRun)` lê, normaliza e regrava; `Save()` normaliza e grava; `Normalize()` limita faixas e valida as opções. Também contém a classe `Log`. |
| `Theme.xaml` | Tema escuro compartilhado (mesclado em `App.xaml`, vale para todas as janelas): pincéis `Accent`/`CardBg`/`Line`, conversor `BoolVis`, estilos `SectionTitle`, `RowTitle`, `RowDesc`, `Card`, `Divider`, `Row`, `Switch` (CheckBox como chave), `Segment` (RadioButtons como botões segmentados; o valor fica no `Tag`), `Slider`, `Field`, `Btn`/`PrimaryBtn`, `CloseBtn`, `SmallClose` (x que aparece ao passar o mouse num `ListBoxItem`) e uma `ScrollBar` fina implícita. Janela nova: use esses estilos em vez de criar outros. |
| `SettingsWindow.xaml(.cs)` | Janela de configurações (sem borda nativa, arrastável pelo cabeçalho). `LoadFrom(Settings)` preenche; `Build()` monta um `Settings` novo; Salvar chama `App.SaveSettings`. |
| `History.cs` | `HistoryEntry` (notificação salva; `Read` = lida; propriedades de exibição `DayText`, `TimeText`, `Icon`…), `NotificationHistory` (`App.History`: `ObservableCollection` mais novo primeiro, máx. 1000, salva em `%AppData%\NotchyWin\historico.json` com atraso de 1,5 s e no `OnExit`; evento `Changed`; evita duplicadas), `IconStore` (ícone de cada app em `%AppData%\NotchyWin\icones\*.png`). Só mexer na thread da interface. |
| `Media.cs` | `WpnDatabase`: lê só-leitura o banco de notificações do Windows (`%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db`) via `winsqlite3.dll` do sistema (P/Invoke, sem NuGet), porque a API `UserNotificationListener` só dá texto; a tabela `Notification` tem `Id` (= `UserNotification.Id`), `Payload` (XML do toast). `NotificationMedia`: acha `<image>` no XML (hero/inline = `Picture`; `appLogoOverride` ou template antigo `ToastImage*` = `Avatar`), resolve `file:///`, caminho absoluto, `ms-appdata:///`, `ms-appx:///` (pasta do pacote via `PackageManager`) e baixa `http(s)`; salva cópias reduzidas em `%AppData%\NotchyWin\imagens`. **Coleta (`Collect`) acontece antes de remover da central**, senão o app pode apagar o arquivo. `IconTools.Normalize`: padroniza ícones (corta transparência, 96 px; ícone "cheio" ocupa tudo, os outros ficam com 66%), usado no watcher e no `IconStore`. |
| `MediaWatcher.cs` | "Tocando agora": `GlobalSystemMediaTransportControlsSessionManager` (WinRT, sessão atual do Windows: Spotify, navegador, players). Assina as mudanças da sessão, monta um `MediaState` (título, artista, app, capa como `BitmapImage`, tocando?, posição/duração, botões disponíveis) e dispara `Changed` na thread da interface; `PlayPause`/`Next`/`Previous`. Na ilha: `AttachMedia`/`SetMedia` (capa + equalizador `ClockEq` na pílula, parte `Tag="midia"`; aba **Mídia** `MediaPane` com progresso atualizado no `_clock`). Opção `midia`. |
| `DemoCapture.cs` | Modo escondido `NotchyWin.exe --captura <pasta>`: pasta de dados temporária (`Settings.FolderOverride`), sem watcher, dados de exemplo inventados; salva `ilha.png`, `configuracoes.png`, `painel.png`, `preview.png` (ilha + painel), `grupo.png` (grupo aberto), `midia.png` (música de exemplo em `DemoMedia`), `calendario.png`, `relogio.png` e, com `aparencia = vidro` sobre um papel de parede desenhado (`OnWallpaper`), `vidro-painel.png`, `vidro-midia.png`, `vidro-relogio.png`, `vidro-ilha.png`; depois fecha. Use para **regerar os prints de `docs/`** depois de mudar o visual (nunca tire print da tela real: tem notificações pessoais). |
| `TrayIcon.cs` | Ícone e menu escuro da bandeja (WinForms `NotifyIcon`): Notificações (abre o painel), mostrar não lidas, pausar, iniciar com o Windows (chave `HKCU\...\Run`), Configurações…, notificações do Windows, sair. Um clique = `ShowRecent()` (espera o tempo de duplo clique); dois cliques = `OpenHistory()` (abre o painel; não há mais janela de histórico). Tooltip mostra quantas não lidas. |
| `Native.cs` | P/Invoke: posicionar/topmost, janela sem ativação, monitor alvo e DPI, detectar tela cheia (`IsForegroundFullscreen` = janela cobre o monitor; `IsExclusiveFullscreen` = `SHQueryUserNotificationState` D3D exclusivo), gancho `EVENT_SYSTEM_FOREGROUND` (`HookForegroundChanges`), tocar som, abrir app por AUMID, abrir URI. |

**Overlay em jogos** (`IslandWindow`): janela topmost + `WS_EX_NOACTIVATE`/`TOOLWINDOW` (não rouba foco); reafirma topmost a cada 400 ms enquanto visível e na hora em que outra janela ganha o foco (gancho). Em tela cheia **exclusiva** nada aparece por cima: `Push` guarda em `_pending` e mostra quando sai (gancho de foco + checagem a cada 2 s). **Não** fazer injeção de DLL/hook de DirectX estilo Discord (risco de ban por anti-cheat). Ficar acima de outras janelas topmost exigiria `uiAccess="true"` no manifesto, o que só funciona com exe assinado por certificado confiável e instalado em `Program Files` (MSI por máquina).
| `Updater.cs` | Atualização automática só com o GitHub: 20 s após abrir e a cada 6 h lê `releases/latest` de `jeansf/NotchyWin`, compara a tag com a versão do exe (`-p:Version` do build), baixa o `.msi` anexado para `%TEMP%\NotchyWin-update`, confere tamanho e `digest` SHA-256 do GitHub, roda `msiexec /i … /qn` e chama `App.Quit()` (o MSI reabre o app). Só atualiza a cópia instalada (`IsInstalledCopy` compara a pasta do exe com `HKCU\Software\NotchyWin\InstallPath`, gravado pelo MSI). Opção `atualizarAutomaticamente`; menu "Procurar atualizações" = `App.CheckForUpdates()`. Não renomeie o repositório nem o padrão `NotchyWin-*.msi` das Releases sem ajustar aqui: versões já instaladas dependem disso. |
| `ExtensionLink.cs` | Canal com o DockWin (sino com as não lidas na barra de status dele). Grava `estado.json` (`naoLidas`, `pausado`) quando o histórico ou a pausa mudam; escuta os eventos nomeados `NotchyWin.MostrarNaoLidas`, `NotchyWin.AbrirHistorico`, `NotchyWin.AlternarPausa`. `App.Paused` dispara `App.PausedChanged` (a bandeja acompanha). Não mude esses nomes sem ajustar o `NotchyLink` do DockWin. |
| `Sound.cs` | Som das notificações: `Sound.Play(settings)` (arquivo `.wav` do usuário > `tipoSom = windows` (arquivo lido do esquema de sons no registro) > som próprio). Volume `volumeSom` (0–100, 50 = original): `WithVolume` multiplica as amostras PCM 16 bits e `Native.PlayWavBytes` toca da memória (`PlaySound` não tem volume). O som próprio é sintetizado em código (`Generate`: Mi6 → Si6, senos com poucos harmônicos, volume baixo) e salvo em `%AppData%\NotchyWin\sons\notchy-plim-vN.wav`; ao mudar o timbre, suba o `N`. Cópia para ouvir: `docs/som-notchy.wav`. |
| `app.manifest`, `app.ico` | Manifesto (DPI) e ícone do exe. |

Fluxo: `NotificationWatcher` → evento `NotificationArrived` → `App.History.Add` (sempre, mesmo pausado) → se não for `Imported` e não estiver pausado, `IslandWindow.Push` → agrupa, anima, some após `duracaoSegundos`.

Central do Windows (`limparCentral`, padrão ligado): cada notificação nova é removida da central 8 s depois de detectada (`RemoveFromCenterLater`); na primeira leitura após `Start()`, o que já estava na central é importado para o histórico (`Imported = true`, não aparece na ilha) e removido na hora. Com `supressao = "remover"` a remoção é imediata. Apps em `ignorarApps` nunca são tocados.

## Receitas para mudanças comuns

**Adicionar uma configuração nova**
1. `Settings.cs`: propriedade com `[JsonPropertyName("nomeEmPortugues")]` e valor padrão; validar em `Normalize()`; uma linha em `HelpText`.
2. `SettingsWindow.xaml`: nova linha dentro do cartão da seção certa, copiando o padrão das existentes (`Grid Style="{StaticResource Row}"` + `Border Style="{StaticResource Divider}"` entre linhas). Use `Switch`, `Segment` (com `Tag` = valor salvo), `Slider` ou `Field`.
3. `SettingsWindow.xaml.cs`: ler em `LoadFrom` e escrever em `Build()` (o `Build` cria um `Settings` do zero: campo esquecido ali volta ao padrão ao salvar).
4. Usar o valor via `App.Settings.X` onde for preciso. Se afetar o visual da ilha, trate em `IslandWindow.ApplySettings()`; se afetar a leitura, em `NotificationWatcher.Start()` (ambos são chamados ao salvar).
5. Atualizar a tabela de configurações do `README.md`.

**Adicionar item no menu da bandeja**: `TrayIcon.cs`, no construtor, `menu.Items.Add("Texto", null, (_, _) => _app.Metodo());` e crie o método público em `App`.

**Mudar o visual da ilha**: `IslandWindow.xaml` (templates dos cartões, `GroupTemplate`) e constantes de tamanho no topo de `IslandWindow.xaml.cs` (`SeedW/H`, `BannerW/H`, `ExpandedW`, `WindowW/H`, `SpringMs`). Paleta da casa: fundo `#1C1C1E`/`#242427`, linhas `#333338`, texto secundário `#8E8E93`, destaque `#0A84FF`, fonte `Segoe UI Variable Text`.

**Mostrar um aviso do próprio app**: `_island.Push(NotificationItem.Internal("Título", "Texto"))`.

## Limitações conhecidas (não são bugs a corrigir)

- Botões e resposta rápida das notificações não são suportados; clicar abre o app, não a conversa. Imagens vêm do `wpndatabase.db` (formato interno do Windows, pode mudar em atualizações; falhas são só logadas e a notificação aparece sem imagem).
- Jogos em tela cheia **exclusiva** não deixam janela nenhuma por cima (só borderless funciona).
- Banners nativos só somem com o Não incomodar do Windows ou com `supressao = "remover"` (que ainda pode piscar).

## Histórico de mudanças relevantes

- 2026-12-11: corrigido erro de compilação (`Border` ambíguo/ausente em `IslandWindow.xaml.cs`, resolvido com nome completo).
- 2026-12-11: removidas as opções "Testar 1 notificação" / "Testar várias" e as notificações de exemplo (`ShowTest`, `Samples`).
- 2026-12-11: criada a `SettingsWindow`; o menu "Editar configurações…" (abria o JSON no Bloco de Notas) e "Recarregar configurações" foram substituídos por "Configurações…".

- 2026-12-11: estilos movidos para `Theme.xaml`; criado o histórico persistente (`History.cs`, `HistoryWindow`), duplo clique na bandeja abre o histórico, opção `limparCentral` remove da central do Windows o que já foi guardado.
- 2026-12-11: imagens das notificações (foto anexada e avatar) na ilha e no histórico; ícones padronizados (`IconTools`); topo do histórico com botões de ícone, filtro Todas/Não lidas e barra de confirmação; `--historico` e `--captura`; `LEIA-ME.md` virou `README.md` com prints; licença MIT.
- 2026-12-11: overlay em jogos reforçado (gancho de foco, topmost 400 ms, fila durante tela cheia exclusiva); instalador MSI (WiX 5, por usuário, self-contained) e build no GitHub Actions com Release por tag.
- 2026-12-11: Actions passa a publicar Release em todo push na `main` (versão 1.1.<run>).
- 2026-12-14: x, clique no cartão e botão direito na ilha marcam aquelas notificações como lidas no histórico (`IslandWindow.ItemsRead` → `NotificationHistory.MarkRead(items)`); sumir pelo tempo não marca.
- 2026-12-14: atualização automática pelas Releases do GitHub (`Updater.cs`, opção `atualizarAutomaticamente`, menu "Procurar atualizações", versão no topo do menu).
- 2026-12-14: clique no ícone da bandeja mostra só as não lidas do histórico (até 8); sem nenhuma, aviso "Tudo lido".
- 2026-12-15: integração com o DockWin (`ExtensionLink.cs`): estado das não lidas/pausa em `estado.json` e comandos por eventos nomeados.
- 2026-12-15: relógio no topo com painel de notificações (ler tudo, apagar tudo, histórico, configurações), opção `relogio`; som próprio sintetizado (`Sound.cs`, opção `tipoSom`); `--captura` também gera `relogio.png` e `painel.png`; janela maximizada deixou de contar como tela cheia (`Native.IsForegroundFullscreen` ignora `IsZoomed`).
- 2026-12-15: som mais suave (`notchy-plim-v2`), opção `volumeSom`; painel do relógio fecha em qualquer clique fora (gancho de mouse).
- 2026-12-15: tela cheia passa a ser detectada no monitor onde a ilha fica (`Native.IsFullscreenOnMonitor`: primeira janela real na ordem Z daquele monitor, ignorando a barra de tarefas, overlays e janelas ocultas/cloaked; maximizada com barra de título não conta), checada a cada 1 s e na troca de foco; o relógio some e o painel fecha.
- 2026-12-15: relógio com data opcional (`mostrarData`) e sininho; painel com abas Notificações/Calendário, abrindo na aba da parte clicada; `--captura` gera também `calendario.png`.
- 2026-12-15: abas do painel na mesma ordem do relógio (Calendário à esquerda, Notificações à direita, com contador de não lidas); topo igual nas duas abas (só ⚙ e ˄); ações da aba (ler tudo, apagar tudo, histórico) descem para a linha do resumo, alinhadas com a linha do "Hoje" do calendário.
- 2026-12-15: removida a janela de histórico (`HistoryWindow`): o painel do relógio faz esse papel (`App.OpenHistory` abre o painel; bandeja, duplo clique, `--historico` e o evento do DockWin vão para lá). No painel, notificações agrupadas por app (`InboxRow` em `History.cs`, `MarkReadEntries`/`RemoveEntries`); `--captura` gera `grupo.png` e não gera mais `historico.png`.
- 2026-12-15: opção `aparencia` (`solido|vidro`): o vidro copia o fundo do DockWin (degradê translúcido + borda clara, sem desfoque real); as cores de cartões/linhas da ilha são `DynamicResource` (`CardFill`, `RowFill`...) trocadas em `IslandWindow.ApplyAppearance`. Transição de entrada: `Reveal`/`Conceal` (desliza + sai do desfoque, cartões e linhas do painel em cascata; o `BlurEffect` é removido no fim). Controle de mídia (`MediaWatcher.cs`, opção `midia`): capa + equalizador na pílula e aba Mídia (ordem das abas = ordem da pílula: Mídia · Calendário · Notificações).
- 2026-12-16: botão 🌙 (`InboxPause`, glifo E708) no topo do painel alterna `App.Paused` (mesma pausa da bandeja/DockWin; a ilha assina `App.PausedChanged` → `UpdatePauseUi`): pausado, o botão fica laranja, o resumo diz "Pausado · …" e o sininho da pílula vira lua laranja. Não usar o glifo de pausa (E769): ele é o da música na aba Mídia. Com 3 abas, as não selecionadas mostram só o ícone (`UpdateTabLabels`) para caber. `--captura` gera `pausado.png` e `pausado-relogio.png`.
- 2026-12-16: o 🌙 desceu para a linha de ações da aba Notificações (ao lado de ✓ e 🗑). Dicas (ToolTip) ficavam atrás da ilha porque o topmost de 400 ms passava por cima da janela da dica: `Native.OpenToolTip` (preenchido por um class handler de `ToolTip.Opened/Closed` no construtor estático da `IslandWindow`) é reerguido logo depois em `MakeTopmost`/`PlaceTopmost`.

Ao fazer uma mudança relevante, acrescente uma linha neste histórico.
