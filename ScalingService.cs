using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TelaUtil
{
    public sealed class ScalingBackup
    {
        public string MonitorId { get; set; }
        public ScalingState Original { get; set; }
    }
    public static class ScalingService
    {
        static string PathName { get { return Path.Combine(Storage.DirectoryPath, "scaling-backups.json"); } }
        static List<ScalingBackup> Load() { return File.Exists(PathName) ? Storage.Read<List<ScalingBackup>>(PathName) : new List<ScalingBackup>(); }
        public static void Center(Display display)
        {
            using (var amd = new Amd()) {
                var target = amd.Target(display);
                var original = amd.GetScaling(target);
                if (original.GPUEnabled == 1 && original.Expansion == 0) return;
                var backups = Load();
                if (!backups.Any(b => b.MonitorId == display.MonitorId)) {
                    backups.Add(new ScalingBackup { MonitorId = display.MonitorId, Original = original });
                    Storage.Write(PathName, backups);
                }
                try { amd.SetScaling(target, new ScalingState { GPUEnabled = 1, Expansion = 0 }); }
                catch {
                    try { amd.SetScaling(target, original); }
                    catch (Exception ex) { Storage.Log("Falha ao reverter escala: " + ex); }
                    throw;
                }
            }
        }
        public static void Restore(Display display)
        {
            var backups = Load();
            var backup = backups.FirstOrDefault(b => b.MonitorId == display.MonitorId);
            if (backup == null) throw new InvalidOperationException("Não há uma configuração anterior de escala salva para este monitor.");
            using (var amd = new Amd()) amd.SetScaling(amd.Target(display), backup.Original);
            backups.Remove(backup);
            Storage.Write(PathName, backups);
        }
    }
}
