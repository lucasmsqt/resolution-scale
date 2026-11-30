using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;

namespace TelaUtil
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Native.SetProcessDPIAware();
            if (args.Length == 3 && args[0] == "--guard") return ResolutionTrial.RunGuard(int.Parse(args[1]), args[2]);
            if (args.Length == 3 && args[0] == "--game-guard") return GameMode.RunGuard(int.Parse(args[1]), args[2]);
            bool first;
            using (var instance = new Mutex(true, "Local\\TelaUtil.Main", out first)) {
                if (!first) { MessageBox.Show("O Tela Útil já está aberto. Use a janela existente.", "Tela Útil"); return 0; }
                try {
                    if (File.Exists(GameMode.RecoveryPath)) { GameMode.Restore(Storage.Read<GameRecovery>(GameMode.RecoveryPath)); File.Delete(GameMode.RecoveryPath); }
                    if (File.Exists(Storage.RecoveryPath)) {
                        var saved = Storage.Read<Recovery>(Storage.RecoveryPath);
                        bool keep = ResolutionTrial.CanKeepPersistedMode(saved) && MessageBox.Show(
                            "O Windows já usa e tem salvo o modo " + saved.NvidiaWidth + " × " + saved.NvidiaHeight + " a " + saved.NvidiaHz +
                            " Hz. Deseja manter essa configuração? Escolha Não para restaurar a configuração anterior ao teste.",
                            "Manter a resolução atual?", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
                        if (keep || ResolutionTrial.RestoreOrKeepCurrent(saved, ConfirmCurrentMode))
                            File.Delete(Storage.RecoveryPath);
                    }
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    app.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e) {
                        Storage.Log(e.Exception.ToString()); MessageBox.Show(e.Exception.Message, "Tela Útil"); e.Handled = true;
                    };
                    var main = new MainWindow();
                    app.Run(main.Window);
                    return 0;
                } catch (Exception ex) { Storage.Log(ex.ToString()); MessageBox.Show(ex.Message, "Tela Útil", MessageBoxButton.OK, MessageBoxImage.Error); return 1; }
            }
        }
        internal static bool ConfirmCurrentMode(DevMode mode)
        {
            return MessageBox.Show("O Windows recusou a configuração anterior. A imagem está utilizável em " +
                mode.Width + " × " + mode.Height + " a " + mode.Frequency +
                " Hz? Clique em Sim para manter esse modo e guardar uma cópia da recuperação. Clique em Não para tentar restaurar depois.",
                "Manter o modo atual do Windows?", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }
    }
}
