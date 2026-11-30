using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace TelaUtil
{
    public sealed class ModeChoice
    {
        public DevMode Mode;
        public override string ToString() { return Mode.Width + " × " + Mode.Height + " · " + Mode.Frequency + " Hz"; }
    }
    public sealed class MainWindow
    {
        readonly Window window;
        readonly ResolutionPreview preview = new ResolutionPreview();
        readonly ResolutionTrial trial = new ResolutionTrial();
        readonly GameMode gameMode = new GameMode();
        readonly DispatcherTimer gameTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        readonly List<Display> initial;
        readonly LayoutSnapshot initialLayout;
        readonly List<Profile> profiles;
        Amd amd;
        AmdTarget target;
        Nvidia nvidia;
        NvidiaTarget nvTarget;
        Display display;
        HwndSource source;
        DateTime trialUntil;
        ComboBox monitors, modes, created;
        TextBox width, height, hz;
        uint maxRefreshHz;
        public Window Window { get { return window; } }
        T Get<T>(string name) where T : FrameworkElement { return (T)window.FindName(name); }
        void On(string name, Action action) { Get<Button>(name).Click += delegate { Run(action); }; }
        public MainWindow()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("TelaUtil.MainWindow.xaml")) window = (Window)XamlReader.Load(stream);
            initial = Native.Displays();
            initialLayout = DisplayLayout.Capture();
            if (initial.Count == 0) throw new InvalidOperationException("Nenhum monitor ativo foi encontrado.");
            profiles = Storage.Profiles();
            monitors = Get<ComboBox>("MonitorChoice"); modes = Get<ComboBox>("AvailableModes"); created = Get<ComboBox>("CreatedModes");
            width = Get<TextBox>("WidthInput"); height = Get<TextBox>("HeightInput"); hz = Get<TextBox>("HzInput");
            Get<Border>("PreviewHost").Child = preview;
            preview.Edited += delegate(int w, int h) { width.Text = w.ToString(); height.Text = h.ToString(); UpdateEditor(); };
            foreach (var input in new[] { width, height, hz }) {
                input.LostKeyboardFocus += delegate { UpdateEditor(); };
                input.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { UpdateEditor(); e.Handled = true; } };
            }
            monitors.ItemsSource = initial;
            monitors.SelectionChanged += delegate { Run(SelectMonitor); };
            monitors.SelectedIndex = 0;
            On("Preset90", () => Preset(0.9)); On("Preset80", () => Preset(0.8)); On("Preset75", () => Preset(0.75)); On("PresetFull", () => Preset(1));
            On("CreateMode", Create);
            On("TestMode", Test);
            On("TestLeft", TestLeft);
            On("RefreshGames", RefreshGames);
            On("FitGame", delegate { StartGame(Get<ComboBox>("GameChoice").SelectedItem as GameCandidate); });
            On("RestoreGame", RestoreGame);
            On("KeepMode", Keep);
            On("RevertMode", Revert);
            On("RestoreOriginal", RestoreInitial);
            On("DeleteMode", Delete);
            On("UseSelected", LoadSelected);
            On("OpenSettings", () => Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true }));
            On("HelpButton", Help);
            On("CenterScaling", delegate {
                if (trial.Pending) throw new InvalidOperationException("Finalize o teste de resolução antes de ajustar a escala.");
                var fresh = Native.Displays().First(d => d.MonitorId == display.MonitorId && d.Device == display.Device);
                ScalingService.Center(fresh);
                Status("Escala pela GPU ativada e modo Centro confirmado pelo driver. Teste a resolução cadastrada novamente. A imagem fica centralizada, sem esticar; o alinhamento à esquerda não é oferecido por este monitor/driver.");
            });
            On("RestoreScaling", delegate {
                if (trial.Pending) throw new InvalidOperationException("Finalize o teste de resolução antes de ajustar a escala.");
                var fresh = Native.Displays().First(d => d.MonitorId == display.MonitorId && d.Device == display.Device);
                ScalingService.Restore(fresh);
                Status("Configuração anterior de escala restaurada e confirmada pelo driver.");
            });
            window.SourceInitialized += delegate {
                source = (HwndSource)PresentationSource.FromVisual(window);
                source.AddHook(Hook);
                if (!Native.RegisterHotKey(source.Handle, 1, 0x4000 | 1 | 2, 0x52))
                    Get<TextBlock>("HotkeyText").Text = "Ctrl + Alt + R já está em uso por outro programa. Use o botão Restaurar resolução inicial.";
                if (!Native.RegisterHotKey(source.Handle, 2, 0x4000 | 1 | 2, 0x47))
                    Get<TextBlock>("GameHotkeyText").Text = "Ctrl + Alt + G já está em uso. Use os botões para encaixar e restaurar o jogo.";
            };
            window.Loaded += delegate { PositionLeft(); };
            timer.Tick += delegate {
                if (gameMode.Pending) {
                    int seconds = Math.Max(0, (int)Math.Ceiling((trialUntil - DateTime.UtcNow).TotalSeconds));
                    Get<TextBlock>("CountdownText").Text = (gameMode.WorkAreaOnly ? "As janelas maximizadas ficaram à esquerda?" : "O jogo ficou à esquerda?") + " Revertendo em " + seconds + " segundos.";
                    if (seconds == 0 || !File.Exists(GameMode.RecoveryPath)) Run(RestoreGame);
                    return;
                }
                if (!trial.Pending) return;
                int remaining = Math.Max(0, (int)Math.Ceiling((trialUntil - DateTime.UtcNow).TotalSeconds));
                Get<TextBlock>("CountdownText").Text = "A imagem ficou boa? Revertendo em " + remaining + " segundos.";
                if (remaining == 0 || !File.Exists(Storage.RecoveryPath)) Run(Revert);
            };
            gameTimer.Tick += delegate {
                if (!gameMode.Active) return;
                try { if (!gameMode.Maintain()) { timer.Stop(); SetTrialUI(false); Status("O modo para jogos terminou e a configuração anterior foi restaurada."); } }
                catch (Exception ex) { try { RestoreGame(); } catch (Exception restore) { Storage.Log(restore.ToString()); } Error(ex); }
            };
            gameTimer.Start(); RefreshGames();
            window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                timer.Stop();
                try { gameMode.Dispose(); trial.Revert(Program.ConfirmCurrentMode); }
                catch (Exception ex) { e.Cancel = true; Error(ex); return; }
                timer.Stop(); gameTimer.Stop();
                if (source != null) { Native.UnregisterHotKey(source.Handle, 1); Native.UnregisterHotKey(source.Handle, 2); source.RemoveHook(Hook); }
                if (amd != null) amd.Dispose();
                if (nvidia != null) nvidia.Dispose();
            };
        }
        void Run(Action action) { try { action(); } catch (Exception ex) { Error(ex); } }
        void Error(Exception ex)
        {
            Storage.Log(ex.ToString());
            Status(ex.Message, true);
            if (!trial.Pending) SetTrialUI(gameMode.Pending);
        }
        void Status(string message, bool error = false)
        {
            Get<TextBlock>("StatusText").Text = message;
            Get<TextBlock>("StatusText").Foreground = new SolidColorBrush(error ? Color.FromRgb(255, 180, 151) : Color.FromRgb(179, 199, 226));
        }
        void SelectMonitor()
        {
            display = monitors.SelectedItem as Display;
            if (display == null) return;
            target = null;
            nvTarget = null;
            bool isNvidia = display.Vendor == "NVIDIA";
            Get<Expander>("ScaleOptions").Visibility = display.Vendor == "AMD" ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("RegistrationHint").Visibility = isNvidia ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("CreateMode").Content = isNvidia ? "1. Cadastrar e testar · 15 s" : "1. Cadastrar no Windows";
            preview.FullWidth = (int)display.Mode.Width; preview.FullHeight = (int)display.Mode.Height;
            try { var reference = DisplayLayout.ReferenceSize(display); preview.FullWidth = reference[0]; preview.FullHeight = reference[1]; }
            catch (Exception ex) { Storage.Log("Dimensões físicas indisponíveis: " + ex.Message); }
            width.Text = ((int)(preview.FullWidth * .8) / 8 * 8).ToString();
            height.Text = preview.FullHeight.ToString();
            hz.Text = Math.Min(60, display.Mode.Frequency).ToString();
            var recent = profiles.LastOrDefault(p => SameMonitor(p) && p.Width <= preview.FullWidth && p.Height <= preview.FullHeight);
            if (recent != null) {
                width.Text = recent.Width.ToString(); height.Text = recent.Height.ToString();
                hz.Text = (display.Mode.Width == recent.Width && display.Mode.Height == recent.Height ? (int)display.Mode.Frequency : recent.Hz).ToString();
            }
            UpdateEditor();
            try {
                if (isNvidia) {
                    if (nvidia == null) nvidia = new Nvidia();
                    nvTarget = nvidia.Target(display);
                    Get<TextBlock>("HardwareText").Text = nvTarget.GPU + " · Resoluções personalizadas disponíveis";
                    Status("Defina o tamanho e clique em Cadastrar e testar. Confirme a imagem em até 15 segundos para salvar o modo no Windows.");
                } else if (display.Vendor == "AMD") {
                    if (amd == null) amd = new Amd();
                    target = amd.Target(display);
                    Get<TextBlock>("HardwareText").Text = target.Monitor + " · " + target.GPU + " · " + (target.Supported ? "Resoluções personalizadas disponíveis" : "Driver sem suporte a novos modos");
                    Status("Defina o tamanho e clique em Cadastrar no Windows. A imagem só muda quando você testar a resolução.");
                } else {
                    Get<TextBlock>("HardwareText").Text = (display.AdapterName ?? display.Vendor) + " · Recursos do Windows";
                    Status("O driver deste monitor não oferece cadastro de novos modos pelo programa. Você pode testar resoluções existentes e tentar o posicionamento à esquerda pelo Windows.");
                }
            } catch (Exception ex) {
                Get<TextBlock>("HardwareText").Text = "Monitor selecionado · " + display.Device;
                Status(ex.Message, true);
            }
            Get<Button>("CreateMode").IsEnabled = CanCreate && display.Mode.Orientation == 0;
            if (display.Mode.Orientation != 0) Status("Para cadastrar neste monitor, coloque a orientação do Windows em Paisagem primeiro. Modos existentes continuam disponíveis.", true);
            RefreshLists();
        }
        void Preset(double fraction)
        {
            width.Text = (Math.Max(640, (int)(preview.FullWidth * fraction) / 8 * 8)).ToString();
            height.Text = preview.FullHeight.ToString();
            UpdateEditor();
        }
        void UpdateEditor()
        {
            int w, h;
            if (!int.TryParse(width.Text, out w) || !int.TryParse(height.Text, out h) || w < 1 || h < 1) return;
            preview.SelectedWidth = w; preview.SelectedHeight = h;
            preview.InvalidateVisual();
            Get<TextBlock>("CutText").Text = Math.Max(0, preview.FullWidth - w) + " px a menos à direita";
        }
        int[] ReadSize()
        {
            int w, h, rate;
            if (!int.TryParse(width.Text, out w) || !int.TryParse(height.Text, out h) || !int.TryParse(hz.Text, out rate)) throw new InvalidOperationException("Preencha largura, altura e frequência com números inteiros.");
            if (w < 640 || h < 480 || w > preview.FullWidth || h > preview.FullHeight) throw new InvalidOperationException("Use largura de 640 a " + preview.FullWidth + " e altura de 480 a " + preview.FullHeight + " pixels.");
            if (w % 8 != 0) throw new InvalidOperationException("Use uma largura múltipla de 8 (por exemplo, " + (w / 8 * 8) + "). O editor ajusta isso ao arrastar.");
            if (rate < 24 || rate > maxRefreshHz) throw new InvalidOperationException("Use uma frequência de 24 a " + maxRefreshHz + " Hz para este monitor.");
            return new[] { w, h, rate };
        }
        bool CanCreate { get { return (target != null && target.Supported) || (nvTarget != null && nvTarget.Supported); } }
        bool SameMonitor(Profile p) { return p.Device == display.Device && p.MonitorId == display.MonitorId && (p.Vendor ?? "AMD") == display.Vendor; }
        void RefreshLists()
        {
            var current = Native.Current(display.Device);
            var choices = Native.Modes(display.Device).Where(m => m.BitsPerPel == 32 && (m.DisplayFlags & 2) == 0)
                .GroupBy(m => m.Width + "/" + m.Height + "/" + m.Frequency).Select(g => new ModeChoice { Mode = g.First() })
                .OrderByDescending(m => m.Mode.Width).ThenByDescending(m => m.Mode.Height).ThenByDescending(m => m.Mode.Frequency).ToList();
            maxRefreshHz = Math.Max(60u, choices.Select(m => m.Mode.Frequency).DefaultIfEmpty(current.Frequency).Max());
            maxRefreshHz = Math.Max(maxRefreshHz, current.Frequency);
            modes.ItemsSource = choices;
            modes.SelectedItem = choices.FirstOrDefault(m => m.Mode.Width == current.Width && m.Mode.Height == current.Height && m.Mode.Frequency == current.Frequency);
            var owned = profiles.Where(SameMonitor).ToList();
            created.ItemsSource = owned;
            created.SelectedIndex = owned.Count - 1;
            created.Visibility = owned.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            Get<Button>("DeleteMode").Visibility = created.Visibility;
        }
        void Create()
        {
            if (trial.Pending) throw new InvalidOperationException("Finalize o teste antes de cadastrar outra resolução.");
            var s = ReadSize();
            if (Native.Find(display.Device, s[0], s[1], s[2]).HasValue) {
                Status("Essa resolução já aparece no Windows. Clique em Testar resolução para aplicá-la."); RefreshLists(); return;
            }
            if (!CanCreate) throw new InvalidOperationException("O driver não permite cadastrar novos modos neste monitor.");
            ModeInfo info = new ModeInfo();
            NvCustomDisplay? nvMode = null;
            if (nvTarget != null) {
                if (nvidia.FindCustom(nvTarget.DisplayId, s[0], s[1], s[2]).HasValue) throw new InvalidOperationException("Este modo já está cadastrado no driver. Reabra as configurações do Windows para atualizar a lista.");
                nvMode = nvidia.Calculate(nvTarget.DisplayId, s[0], s[1], s[2]);
            } else info = amd.Calculate(target, s[0], s[1], s[2]);
            var profile = profiles.FirstOrDefault(p => SameMonitor(p) && p.Width == s[0] && p.Height == s[1] && p.Hz == s[2]);
            if (profile == null) {
                profile = new Profile { Device = display.Device, MonitorId = display.MonitorId, Vendor = display.Vendor, Width = s[0], Height = s[1], Hz = s[2], CreatedUtc = DateTime.UtcNow.ToString("o") };
                profiles.Add(profile);
                Storage.Write(Storage.ProfilesPath, profiles);
            }
            // Track ownership before mutation, including a driver call that partially succeeds.
            if (nvMode.HasValue) {
                try { trial.Begin(display, Native.Current(display.Device), null, nvTarget.DisplayId, nvMode.Value); }
                catch (InvalidOperationException ex) {
                    if (!trial.Pending && DisplayLayout.PreferredRefresh(FreshDisplay(), s[0], s[1], s[2]) != null)
                        throw new InvalidOperationException(ex.Message + " Clique em Testar resolução para usar a frequência nativa do painel com o tamanho atual.", ex);
                    throw;
                }
                trialUntil = DateTime.UtcNow.AddSeconds(15);
                SetTrialUI(true); timer.Start(); PositionLeft();
                Status("Resolução em teste. Clique em Salvar e manter para cadastrar esta resolução no Windows. Sem confirmação, a imagem será restaurada e o modo não será salvo.");
                return;
            }
            try { amd.Register(target, info); }
            catch (Exception ex) {
                Storage.Log("Cadastro AMD solicitado: " + s[0] + "x" + s[1] + "@" + s[2] + "Hz; adapter=" + target.Adapter + "; display=" + target.Id.Logical + "; " + ex.Message);
                throw;
            }
            bool visible = false;
            for (int i = 0; i < 8; i++) { visible = Native.Find(display.Device, s[0], s[1], s[2]).HasValue; if (visible) break; Thread.Sleep(150); }
            RefreshLists();
            if (!visible) throw new InvalidOperationException("O driver aceitou o cadastro, mas a resolução ainda não apareceu na lista do Windows. Feche e abra as configurações de exibição; não foi feita uma troca de resolução.");
            string message = profile + " cadastrada e confirmada na lista do Windows. Você já pode selecioná-la nas configurações de exibição ou clicar em Testar resolução.";
            if (amd.LastFlushStatus < 0) message += " O driver não confirmou a gravação para após reiniciar; o perfil fica salvo aqui para recriar se necessário.";
            Status(message);
        }
        Display FreshDisplay()
        {
            return Native.Displays().First(d => d.Device == display.Device && d.MonitorId == display.MonitorId);
        }
        void Test()
        {
            var s = ReadSize();
            var mode = Native.Find(display.Device, s[0], s[1], s[2]);
            if (mode.HasValue) trial.Begin(display, mode.Value);
            else {
                var fresh = FreshDisplay();
                var layout = DisplayLayout.PreferredRefresh(fresh, s[0], s[1], s[2]);
                if (layout == null) throw new InvalidOperationException("Cadastre esta resolução no Windows primeiro.");
                if (DisplayLayout.SameSignalRate(s[2], DisplayLayout.SignalHz(DisplayLayout.Capture(), fresh))) {
                    Status("O desktop já está em " + s[0] + " × " + s[1] + " com o sinal a " + s[2] + " Hz."); return;
                }
                trial.BeginRefresh(fresh, s[2], layout);
            }
            trialUntil = DateTime.UtcNow.AddSeconds(15);
            SetTrialUI(true); timer.Start(); PositionLeft();
            Status("Resolução aplicada para teste. Confirme se toda a imagem ficou na parte utilizável.");
        }
        void TestLeft()
        {
            var size = ReadSize();
            var fresh = Native.Displays().First(d => d.Device == display.Device && d.MonitorId == display.MonitorId);
            try { trial.BeginLeft(fresh, size[0], size[1]); }
            catch (LayoutRejectedException ex) {
                if (fresh.Vendor != "NVIDIA" || trial.Pending || File.Exists(Storage.RecoveryPath)) throw;
                Storage.Log(ex.ToString());
                if (MessageBox.Show(window, ex.Message + "\n\nQuer testar a área útil à esquerda para janelas maximizadas? O painel usará a resolução nativa. A barra de tarefas e os jogos em tela cheia continuam usando a tela inteira.",
                    "Posicionar janelas à esquerda", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) {
                    Status("Teste de posicionamento cancelado."); return;
                }
                gameMode.BeginWorkArea(fresh, size[0], size[1]);
            }
            trialUntil = DateTime.UtcNow.AddSeconds(15);
            SetTrialUI(true); timer.Start(); PositionLeft();
            Status(gameMode.WorkAreaOnly ? "Maximize uma janela e confira a borda direita. Para manter essa área útil, deixe o Tela Útil aberto." :
                "O Windows confirmou o desktop no canto superior esquerdo. Confira a posição no painel antes de manter.");
            window.Dispatcher.BeginInvoke(new Action(() => Get<Border>("TrialBar").BringIntoView()));
        }
        void SetTrialUI(bool active)
        {
            bool locked = active || gameMode.Active;
            Get<Border>("TrialBar").Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("KeepMode").Content = gameMode.WorkAreaOnly ? "Manter área útil" : gameMode.Pending ? "Manter jogo fixado" : active && trial.NvidiaRegistration ? "Salvar e manter" : "Manter resolução";
            monitors.IsEnabled = !locked;
            Get<Button>("TestMode").IsEnabled = !locked;
            Get<Button>("TestLeft").IsEnabled = !locked;
            Get<Button>("CreateMode").IsEnabled = !locked && CanCreate && display.Mode.Orientation == 0;
            Get<Button>("DeleteMode").IsEnabled = !locked;
            Get<Button>("UseSelected").IsEnabled = !locked;
            Get<Button>("CenterScaling").IsEnabled = !locked && display.Vendor == "AMD";
            Get<Button>("RestoreScaling").IsEnabled = !locked && display.Vendor == "AMD";
            Get<Button>("FitGame").IsEnabled = !locked;
            Get<Button>("RestoreGame").IsEnabled = gameMode.Active && !gameMode.WorkAreaOnly;
            Get<ComboBox>("GameChoice").IsEnabled = !locked;
            Get<Button>("RefreshGames").IsEnabled = !locked;
            preview.IsEnabled = !locked;
            width.IsEnabled = height.IsEnabled = hz.IsEnabled = !locked;
            foreach (string name in new[] { "Preset90", "Preset80", "Preset75", "PresetFull" }) Get<Button>(name).IsEnabled = !locked;
        }
        void RefreshGames()
        {
            var choice = Get<ComboBox>("GameChoice"); var previous = choice.SelectedItem as GameCandidate;
            var windows = GameWindows.List(); choice.ItemsSource = windows;
            choice.SelectedItem = previous == null ? windows.FirstOrDefault(g => g.Title.IndexOf("Gears of War", StringComparison.OrdinalIgnoreCase) >= 0) : windows.FirstOrDefault(g => g.Handle == previous.Handle);
            if (choice.SelectedItem == null && windows.Count > 0) choice.SelectedIndex = 0;
        }
        void StartGame(GameCandidate game)
        {
            if (trial.Pending || gameMode.Active) throw new InvalidOperationException("Finalize o ajuste atual antes de encaixar o jogo.");
            if (game == null) throw new InvalidOperationException("Abra o jogo em modo Janela, clique em Atualizar e selecione a janela dele.");
            var size = ReadSize(); var fresh = Native.Displays().First(d => d.Device == display.Device && d.MonitorId == display.MonitorId);
            gameMode.Begin(fresh, size[0], size[1], game);
            trialUntil = DateTime.UtcNow.AddSeconds(15); SetTrialUI(true); timer.Start(); PositionLeft();
            Get<TextBlock>("GameStatus").Text = "Em teste: " + game.Title + " · " + size[0] + " × " + size[1];
            Status("Modo para jogos em teste. O desktop usa o sinal completo e a janela ocupa a área esquerda. Confira a imagem e escolha Manter jogo fixado. Deixe o Tela Útil aberto enquanto jogar.");
            window.Dispatcher.BeginInvoke(new Action(() => Get<Border>("TrialBar").BringIntoView()));
        }
        void RestoreGame()
        {
            bool workOnly = gameMode.WorkAreaOnly;
            gameMode.Stop(); timer.Stop(); SetTrialUI(false); PositionLeft(); RefreshLists();
            if (workOnly) { Status("Área útil e resolução anteriores restauradas."); return; }
            Get<TextBlock>("GameStatus").Text = "Modo para jogos desativado. Janela e desktop anteriores restaurados.";
            Status("Janela do jogo e configuração anterior do desktop restauradas.");
        }
        void Keep()
        {
            if (gameMode.Pending) {
                gameMode.Keep(); timer.Stop(); SetTrialUI(false);
                if (gameMode.WorkAreaOnly) {
                    Status("Área útil mantida para janelas maximizadas. Ctrl + Alt + R, Restaurar resolução inicial ou fechar o Tela Útil desfaz o ajuste.");
                    return;
                }
                Get<TextBlock>("GameStatus").Text = "Jogo fixado à esquerda. Ctrl + Alt + G restaura. Deixe o Tela Útil aberto.";
                Status("Jogo fixado à esquerda. Para desfazer, use Restaurar jogo ou Ctrl + Alt + G. Fechar o Tela Útil também restaura o estado anterior."); return;
            }
            trial.Keep(); timer.Stop(); SetTrialUI(false); RefreshLists();
            Status("Resolução mantida e salva nas configurações do Windows. Você pode fechar o programa. Nos jogos, selecione a mesma resolução se eles usarem uma configuração própria.");
        }
        void Revert()
        {
            if (gameMode.Active) { RestoreGame(); return; }
            bool nvidiaTrial = trial.NvidiaRegistration;
            timer.Stop();
            bool restored = trial.Revert(Program.ConfirmCurrentMode);
            SetTrialUI(false); RefreshLists(); PositionLeft();
            if (!restored) { Status("Modo atual do Windows mantido. A cópia da recuperação foi guardada."); return; }
            Status(nvidiaTrial ? "Teste cancelado. A resolução anterior foi restaurada; o modo de teste não foi cadastrado." : "Resolução anterior restaurada. O modo cadastrado continua disponível no Windows.");
        }
        void RestoreInitial()
        {
            if (gameMode.Active) { RestoreGame(); return; }
            if (trial.Pending) { Revert(); return; }
            var now = Native.Current(display.Device);
            if (now.Width == display.Mode.Width && now.Height == display.Mode.Height && now.Frequency == display.Mode.Frequency) { Status("A resolução inicial desta abertura já está ativa."); return; }
            var original = Native.Find(display.Device, (int)display.Mode.Width, (int)display.Mode.Height, (int)display.Mode.Frequency);
            if (!original.HasValue) throw new InvalidOperationException("A resolução inicial não está mais disponível no driver.");
            trial.Begin(display, original.Value, initialLayout);
            trialUntil = DateTime.UtcNow.AddSeconds(15);
            SetTrialUI(true); timer.Start(); PositionLeft();
            Status("Testando a resolução inicial desta abertura. Clique em Manter resolução para salvar.");
        }
        void Delete()
        {
            var profile = created.SelectedItem as Profile;
            if (profile == null) return;
            if (trial.Pending) throw new InvalidOperationException("Finalize o teste antes de excluir um modo.");
            var current = Native.Current(display.Device);
            if (current.Width == profile.Width && current.Height == profile.Height && current.Frequency == profile.Hz) throw new InvalidOperationException("Troque para outra resolução antes de excluir a que está ativa.");
            if (!CanCreate) throw new InvalidOperationException("O driver de cadastro está indisponível neste monitor.");
            if (MessageBox.Show(window, "Remover " + profile + " da lista do Windows?", "Excluir resolução criada", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (nvTarget != null) {
                var custom = nvidia.FindCustom(nvTarget.DisplayId, profile.Width, profile.Height, profile.Hz);
                if (custom.HasValue) nvidia.Delete(nvTarget.DisplayId, custom.Value);
                if (nvidia.FindCustom(nvTarget.DisplayId, profile.Width, profile.Height, profile.Hz).HasValue || Native.Find(display.Device, profile.Width, profile.Height, profile.Hz).HasValue)
                    throw new InvalidOperationException("O driver ainda lista essa resolução. O perfil foi mantido para outra tentativa.");
            }
            else if (Native.Find(display.Device, profile.Width, profile.Height, profile.Hz).HasValue) {
                amd.Delete(target, profile.Width, profile.Height, profile.Hz);
                if (Native.Find(display.Device, profile.Width, profile.Height, profile.Hz).HasValue) throw new InvalidOperationException("O Windows ainda lista esse modo. O perfil foi mantido para permitir outra tentativa.");
            }
            profiles.Remove(profile); Storage.Write(Storage.ProfilesPath, profiles); RefreshLists();
            Status("Resolução criada removida. Os outros modos foram preservados.");
        }
        void LoadSelected()
        {
            var choice = modes.SelectedItem as ModeChoice;
            if (choice == null) return;
            width.Text = choice.Mode.Width.ToString(); height.Text = choice.Mode.Height.ToString(); hz.Text = choice.Mode.Frequency.ToString(); UpdateEditor();
            Status("Modo carregado no editor. Clique em Testar resolução para aplicá-lo.");
        }
        void PositionLeft()
        {
            if (display == null) return;
            var current = Native.Current(display.Device);
            var dpi = PresentationSource.FromVisual(window);
            double scaleX = dpi == null ? 1 : dpi.CompositionTarget.TransformToDevice.M11;
            double scaleY = dpi == null ? 1 : dpi.CompositionTarget.TransformToDevice.M22;
            window.Left = (current.X + 28) / scaleX; window.Top = (current.Y + 36) / scaleY;
            window.Height = Math.Min(1120, Math.Max(560, (current.Height - 110) / scaleY));
        }
        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x312 && w.ToInt32() == 2) {
                Run(delegate { if (gameMode.Active) RestoreGame(); else StartGame(GameWindows.Candidate(Native.GetForegroundWindow())); });
                handled = true; return IntPtr.Zero;
            }
            if (msg == 0x312 && w.ToInt32() == 1) {
                Run(delegate {
                    if (gameMode.Active) RestoreGame();
                    else if (trial.Pending) Revert();
                    else {
                        DisplayLayout.Apply(initialLayout, true);
                        Native.Apply(display.Device, display.Mode, true);
                        RefreshLists(); PositionLeft(); Status("Resolução inicial restaurada pelo atalho de emergência.");
                    }
                });
                window.Show(); window.Activate(); handled = true;
            }
            return IntPtr.Zero;
        }
        void Help()
        {
            MessageBox.Show(window,
                "A resolução cadastrada é real: ela entra na lista do Windows e pode aparecer nos jogos.\n\n" +
                "A troca convencional de resolução pode esticar ou centralizar a imagem. O modo de escala centralizado evita esticar, mas não alinha automaticamente à esquerda.\n\n" +
                "O botão Testar à esquerda usa o posicionamento virtual do desktop do Windows, mantendo o sinal físico completo e pedindo a imagem no canto superior esquerdo. O driver precisa aceitar essa configuração. Confira a posição no painel antes de manter. Nesse modo, a frequência atual do sinal físico é preservada; o campo Hz é usado na troca convencional.\n\n" +
                "Em jogos com tela cheia exclusiva, selecione a mesma resolução nas opções do jogo. Alguns jogos filtram proporções diferentes.\n\n" +
                "O teste reverte em 15 segundos sem confirmação, inclusive se você fechar o aplicativo. Ctrl + Alt + R restaura durante o teste; fora dele, restaura diretamente a resolução inicial desta abertura.",
                "Resolução e posicionamento da imagem", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
