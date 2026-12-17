using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NotchyWin
{
    /// <summary>
    /// Modo escondido para gerar os prints da documentação:
    ///   NotchyWin.exe --captura "C:\pasta\de\saida"
    /// Usa uma pasta de dados temporária, não lê as notificações reais, preenche a ilha e o histórico com
    /// exemplos inventados, salva ilha.png, configuracoes.png, painel.png (painel do relógio, agrupado
    /// por app), preview.png (ilha + painel), grupo.png (um grupo aberto), calendario.png e relogio.png e fecha.
    /// </summary>
    internal static class DemoCapture
    {
        const double Scale = 2.0; // prints em 2x para ficarem nítidos

        public static void Run(App app, IslandWindow island, NotificationHistory history, string outFolder)
        {
            Directory.CreateDirectory(outFolder);
            var now = DateTimeOffset.Now;
            // prints principais no fundo sólido (fundo do print é transparente); os vidro-*.png vêm depois, sobre um papel de parede
            App.Settings.Aparencia = "solido";
            island.ApplySettings();

            var msg = Icon("#FF30D158", "#FF1E9E44", "\uE8BD");
            var mail = Icon("#FF0A84FF", "#FF0060DF", "\uE715");
            var cal = Icon("#FFFF453A", "#FFD12A20", "\uE787");
            var music = Icon("#FFFF375F", "#FFBF2346", "\uE8D6");
            var shop = Icon("#FFFF9F0A", "#FFE07800", "\uE719");
            var game = Icon("#FF5E5CE6", "#FF3F3DB8", "\uE7FC");
            var avatar = Avatar("AS", "#FFBF5AF2", "#FF0A84FF");
            var photo = Landscape();

            string photoFile = SaveTemp(photo, ".png");
            string avatarFile = SaveTemp(avatar, ".png");

            NotificationItem Item(string id, string app, BitmapSource icon, string title, string body, double minutesAgo) => new NotificationItem
            {
                AppId = "demo." + id, AppName = app, Icon = icon, Title = title, Body = body, Time = now.AddMinutes(-minutesAgo)
            };

            var older = new[]
            {
                Item("jogos", "Jogos", game, "Conquista desbloqueada", "Você completou 100 partidas. Parabéns!", 60 * 26),
                Item("loja", "Loja", shop, "Seu pedido saiu para entrega", "Chega hoje até as 18h.", 60 * 24 + 15),
                Item("musica", "Música", music, "Nova playlist pronta", "Seus favoritos da semana estão esperando.", 60 * 3),
                Item("email", "Email", mail, "Fatura disponível", "Sua fatura de dezembro já pode ser paga.", 60 * 2),
            };
            foreach (var it in older) history.Add(it);
            foreach (var e in history.Items) history.MarkRead(e);
            // mais mensagens da mesma pessoa: viram um grupo no painel
            history.Add(Item("mensagens", "Mensagens", msg, "Ana Souza", "Já estamos no aeroporto ✈️", 50));
            history.Add(Item("mensagens", "Mensagens", msg, "Ana Souza", "Chegamos! Depois te mando as fotos", 20));

            var recent = new[]
            {
                Item("calendario", "Calendário", cal, "Dentista em 30 minutos", "Rua das Flores, 120 · Sala 4", 9),
                Item("email", "Email", mail, "Reunião de amanhã", "A pauta foi atualizada, dá uma olhada antes das 10h.", 4),
                new NotificationItem
                {
                    AppId = "demo.mensagens", AppName = "Mensagens", Icon = msg, Title = "Ana Souza",
                    Body = "Olha a foto da viagem! Que lugar lindo 😍", Time = now.AddMinutes(-1),
                    Picture = photo, PictureFile = photoFile, Avatar = avatar, AvatarFile = avatarFile
                },
            };
            foreach (var it in recent)
            {
                history.Add(it);
                island.Push(it);
            }

            var settingsWindow = new SettingsWindow(app) { Left = 40, Top = 40, WindowStartupLocation = WindowStartupLocation.Manual };
            settingsWindow.Show();

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.8) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                BitmapSource? islandImg = null;
                try
                {
                    islandImg = Render(island, island.Shell, pad: 10);
                    var settingsImg = Render(settingsWindow, (FrameworkElement)settingsWindow.Content, pad: 12);
                    SavePng(islandImg, Path.Combine(outFolder, "ilha.png"));
                    SavePng(settingsImg, Path.Combine(outFolder, "configuracoes.png"));
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }

                // painel do relógio (notificações agrupadas, grupo aberto, calendário) e o relógio em repouso com a data
                App.Settings.MostrarData = true;
                island.AttachHistory(history);
                island.SetMedia(DemoMedia());
                island.OpenInbox("notificacoes");
                Later(1.3, () =>
                {
                    try
                    {
                        var panelImg = Render(island, island.Shell, pad: 10);
                        SavePng(panelImg, Path.Combine(outFolder, "painel.png"));
                        if (islandImg != null) SavePng(Compose(islandImg, panelImg), Path.Combine(outFolder, "preview.png"));
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex);
                    }
                    island.ToggleGroup("demo.mensagens");
                    Later(1.3, () =>
                    {
                    TrySave(() => Render(island, island.Shell, pad: 10), Path.Combine(outFolder, "grupo.png"));
                    island.OpenInbox("midia");
                    Later(1.3, () =>
                    {
                    TrySave(() => Render(island, island.Shell, pad: 10), Path.Combine(outFolder, "midia.png"));
                    island.OpenInbox("calendario");
                    Later(1.3, () =>
                    {
                        TrySave(() => Render(island, island.Shell, pad: 10), Path.Combine(outFolder, "calendario.png"));
                        island.CloseInbox();
                        Later(1.3, () =>
                        {
                            TrySave(() => Render(island, island.Shell, pad: 10), Path.Combine(outFolder, "relogio.png"));
                            // painel com as notificações pausadas (botão de pausa aceso)
                            App.Paused = true;
                            island.OpenInbox("notificacoes");
                            Later(1.3, () =>
                            {
                                TrySave(() => Render(island, island.Shell, pad: 10), Path.Combine(outFolder, "pausado.png"));
                                island.CloseInbox();
                                Later(1.3, () =>
                                {
                                    TrySave(() => Render(island, island.Shell, pad: 10), Path.Combine(outFolder, "pausado-relogio.png"));
                                    App.Paused = false;
                                    // aba Copiados (área de transferência) com textos e uma imagem de exemplo
                                    App.Settings.AreaTransferencia = true;
                                    app.Clipboard.AddText("Rua das Flores, 120 · Sala 4 — São Paulo, SP");
                                    app.Clipboard.AddText("git clone git@github.com:exemplo/projeto.git");
                                    app.Clipboard.AddImage(photo);
                                    app.Clipboard.AddText("Oi Ana! As fotos ficaram lindas 😍\nMe manda as outras quando puder? Quero imprimir algumas para o álbum.");
                                    app.Clipboard.AddText("https://exemplo.com.br/pedido/48213");
                                    island.AttachClipboard(app.Clipboard);
                                    island.OpenInbox("areatransferencia");
                                    Later(1.3, () =>
                                    {
                                        TrySave(() => Render(island, island.Shell, pad: 10), Path.Combine(outFolder, "copiados.png"));
                                        island.CloseInbox();
                                        // notificação com botões (como o compartilhamento por proximidade do Windows)
                                        Later(0.8, () =>
                                        {
                                            island.Push(new NotificationItem
                                            {
                                                AppId = "demo.compartilhar", AppName = "Compartilhamento por proximidade",
                                                Icon = Icon("#FF64D2FF", "#FF0A84FF", ""),
                                                Title = "Ana Souza quer compartilhar um arquivo",
                                                Body = "viagem-praia.jpg · 2,4 MB", Time = DateTimeOffset.Now,
                                                Activation = new ToastActivation
                                                {
                                                    Buttons =
                                                    {
                                                        new ToastButton { Content = "Salvar e abrir", Type = "protocol", Style = "Success" },
                                                        new ToastButton { Content = "Salvar", Type = "protocol" },
                                                        new ToastButton { Content = "Recusar", Type = "protocol", Style = "Critical" }
                                                    }
                                                }
                                            });
                                            Later(1.6, () =>
                                            {
                                                TrySave(() => Render(island, island.Shell, pad: 10), Path.Combine(outFolder, "acoes.png"));
                                                CaptureGlass(app, island, recent, outFolder);
                                            });
                                        });
                                    });
                                });
                            });
                        });
                    });
                    });
                    });
                });
            };
            timer.Start();
        }

        /// <summary>Aparência "vidro": painel, relógio e ilha por cima de um papel de parede colorido (vidro-*.png).</summary>
        static void CaptureGlass(App app, IslandWindow island, NotificationItem[] recent, string outFolder)
        {
            App.Settings.Aparencia = "vidro";
            island.ApplySettings();
            island.OpenInbox("notificacoes");
            Later(1.3, () =>
            {
                TrySave(() => OnWallpaper(Render(island, island.Shell, pad: 10)), Path.Combine(outFolder, "vidro-painel.png"));
                island.OpenInbox("midia");
                Later(1.3, () =>
                {
                TrySave(() => OnWallpaper(Render(island, island.Shell, pad: 10)), Path.Combine(outFolder, "vidro-midia.png"));
                island.CloseInbox();
                Later(1.3, () =>
                {
                    TrySave(() => OnWallpaper(Render(island, island.Shell, pad: 10)), Path.Combine(outFolder, "vidro-relogio.png"));
                    // uma rodada que some sozinha antes: a seguinte não pode ficar embaçada (saída deixava o desfoque)
                    App.Settings.DuracaoSegundos = 2;
                    island.Push(recent[0]);
                    Later(4.5, () =>
                    {
                    foreach (var it in recent) island.Push(it);
                    Later(2.8, () =>
                    {
                        TrySave(() => OnWallpaper(Render(island, island.Shell, pad: 10)), Path.Combine(outFolder, "vidro-ilha.png"));
                        app.Quit();
                    });
                    });
                });
                });
            });
        }

        /// <summary>Música de exemplo tocando (capa desenhada aqui, sem nada real).</summary>
        static MediaState DemoMedia() => new MediaState
        {
            Title = "Luz do Fim de Tarde",
            Artist = "Banda Exemplo",
            AppName = "Spotify",
            IsPlaying = true,
            CanPrevious = true,
            CanNext = true,
            CanPlayPause = true,
            Position = TimeSpan.FromSeconds(83),
            PositionAt = DateTimeOffset.Now,
            Duration = TimeSpan.FromSeconds(214),
            Cover = Draw(240, 240, dc =>
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(255, 94, 98), Color.FromRgb(255, 195, 113), 60), null, new Rect(0, 0, 240, 240));
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), null, new Point(150, 105), 46, 46);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(120, 60, 20, 90)), null, new Rect(0, 170, 240, 70));
            })
        };

        /// <summary>Põe o print sobre um "papel de parede" colorido, para o vidro translúcido aparecer.</summary>
        static BitmapSource OnWallpaper(BitmapSource img)
        {
            double w = img.PixelWidth / Scale, h = img.PixelHeight / Scale;
            const double m = 36;
            double W = w + m * 2, H = h + m * 2;
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, W, H), 24, 24));
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(20, 60, 140), Color.FromRgb(150, 50, 120), 30), null, new Rect(0, 0, W, H));
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(200, 255, 159, 10)), null, new Point(W * 0.78, H * 0.28), W * 0.22, W * 0.22);
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(170, 48, 209, 88)), null, new Point(W * 0.15, H * 0.8), W * 0.2, W * 0.2);
                dc.DrawImage(img, new Rect(m, m, w, h));
                dc.Pop();
            }
            var rtb = new RenderTargetBitmap((int)Math.Ceiling(W * Scale), (int)Math.Ceiling(H * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            rtb.Render(v);
            rtb.Freeze();
            return rtb;
        }

        static void Later(double seconds, Action action)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                action();
            };
            t.Start();
        }

        static void TrySave(Func<BitmapSource> render, string path)
        {
            try { SavePng(render(), path); }
            catch (Exception ex) { Log.Error(ex); }
        }

        // ------------------------------------------------------------------ imagens de exemplo

        static BitmapSource Draw(int w, int h, Action<DrawingContext> paint)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) paint(dc);
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(v);
            rtb.Freeze();
            return rtb;
        }

        static Brush Gradient(string a, string b) =>
            new LinearGradientBrush((Color)ColorConverter.ConvertFromString(a), (Color)ColorConverter.ConvertFromString(b), 45);

        static BitmapSource Icon(string a, string b, string glyph) => Draw(96, 96, dc =>
        {
            dc.DrawRoundedRectangle(Gradient(a, b), null, new Rect(0, 0, 96, 96), 22, 22);
            var text = new FormattedText(glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                46, Brushes.White, 1.0);
            dc.DrawText(text, new Point((96 - text.Width) / 2, (96 - text.Height) / 2));
        });

        static BitmapSource Avatar(string initials, string a, string b) => Draw(160, 160, dc =>
        {
            dc.DrawRectangle(Gradient(a, b), null, new Rect(0, 0, 160, 160));
            var text = new FormattedText(initials, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                64, Brushes.White, 1.0);
            dc.DrawText(text, new Point((160 - text.Width) / 2, (160 - text.Height) / 2));
        });

        static BitmapSource Landscape() => Draw(800, 450, dc =>
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(255, 159, 10), Color.FromRgb(255, 55, 95), 90), null, new Rect(0, 0, 800, 450));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(230, 255, 230, 140)), null, new Point(560, 210), 70, 70);
            var far = new StreamGeometry();
            using (var g = far.Open())
            {
                g.BeginFigure(new Point(0, 330), true, true);
                g.PolyLineTo(new[] { new Point(140, 220), new Point(260, 300), new Point(420, 170), new Point(600, 290), new Point(720, 230), new Point(800, 270), new Point(800, 450), new Point(0, 450) }, true, true);
            }
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(94, 92, 230)), null, far);
            var near = new StreamGeometry();
            using (var g = near.Open())
            {
                g.BeginFigure(new Point(0, 380), true, true);
                g.PolyLineTo(new[] { new Point(200, 300), new Point(380, 390), new Point(560, 320), new Point(800, 400), new Point(800, 450), new Point(0, 450) }, true, true);
            }
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(40, 30, 90)), null, near);
        });

        static string SaveTemp(BitmapSource image, string ext)
        {
            Directory.CreateDirectory(NotificationMedia.Folder);
            string file = Guid.NewGuid().ToString("N") + ext;
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(image));
            using var fs = File.Create(Path.Combine(NotificationMedia.Folder, file));
            enc.Save(fs);
            return file;
        }

        // ------------------------------------------------------------------ renderização

        /// <summary>
        /// Desenha a janela inteira (fundo transparente, sem o que estiver atrás dela na tela) e recorta
        /// a área do elemento, com uma folga para a sombra.
        /// </summary>
        static BitmapSource Render(Window window, FrameworkElement element, double pad = 0)
        {
            var root = (FrameworkElement)window.Content;
            double ww = window.ActualWidth, wh = window.ActualHeight;
            var full = new RenderTargetBitmap((int)Math.Ceiling(ww * Scale), (int)Math.Ceiling(wh * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            full.Render(window);

            Rect r = element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
            r.Inflate(pad, pad);
            r.Intersect(new Rect(0, 0, ww, wh));
            var px = new Int32Rect((int)Math.Floor(r.X * Scale), (int)Math.Floor(r.Y * Scale),
                                   (int)Math.Floor(r.Width * Scale), (int)Math.Floor(r.Height * Scale));
            px.Width = Math.Min(px.Width, full.PixelWidth - px.X);
            px.Height = Math.Min(px.Height, full.PixelHeight - px.Y);
            var crop = new CroppedBitmap(full, px);
            crop.Freeze();
            return crop;
        }

        /// <summary>Ilha em cima de um "papel de parede", histórico ao lado.</summary>
        static BitmapSource Compose(BitmapSource islandImg, BitmapSource historyImg)
        {
            // tamanhos em DIP (as imagens estão em 2x)
            double iw = islandImg.PixelWidth / Scale, ih = islandImg.PixelHeight / Scale;
            double hw = historyImg.PixelWidth / Scale, hh = historyImg.PixelHeight / Scale;
            const double m = 56;
            double width = iw + hw + m * 3, height = Math.Max(ih, hh) + m * 2;

            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(28, 32, 64), Color.FromRgb(88, 40, 110), 35), null, new Rect(0, 0, width, height), 28, 28);
                dc.DrawImage(islandImg, new Rect(m, m, iw, ih));
                dc.DrawImage(historyImg, new Rect(m * 2 + iw, (height - hh) / 2, hw, hh));
            }
            var rtb = new RenderTargetBitmap((int)Math.Ceiling(width * Scale), (int)Math.Ceiling(height * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            rtb.Render(v);
            rtb.Freeze();
            return rtb;
        }

        static void SavePng(BitmapSource image, string path)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(image));
            using var fs = File.Create(path);
            enc.Save(fs);
        }
    }
}
