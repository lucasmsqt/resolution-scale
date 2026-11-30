using System;
using System.Threading;
using System.IO;
using TelaUtil;
class LeftTest {
 static void Put(byte[] bytes, int offset, int value) { BitConverter.GetBytes(value).CopyTo(bytes,offset); }
 static void Inspect(Display display) {
   var registered=DevMode.Empty();
   if(!Native.EnumDisplaySettingsEx(display.Device,-2,ref registered,0) || !ResolutionTrial.RegistryMatches(display.Device,registered))
       throw new Exception("Existing persisted desktop mode was not recognized");
   registered.Frequency=registered.Frequency==60 ? 165u : 60u;
   if(ResolutionTrial.RegistryMatches(display.Device,registered))throw new Exception("Different persisted refresh accepted");
   Console.WriteLine("PASS: recovery recognizes the persisted mode and distinguishes refresh rates");
   if(ResolutionTrial.RegistryMatches(display.Device,display.Mode)) {
       string folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"))).FullName;
       try {
           string path=Path.Combine(folder,"recovery.json");
           var sample=new Recovery {Device=display.Device,MonitorId=display.MonitorId,Token=Guid.NewGuid().ToString("N")};
           string json=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(sample);
           File.WriteAllText(path,json);
           if(ResolutionTrial.TryKeepCurrent(sample,mode=>false,path) || !File.Exists(path))
               throw new Exception("Declining fallback must preserve pending recovery");
           if(!ResolutionTrial.TryKeepCurrent(sample,mode=>mode.Width==display.Mode.Width,path) || File.Exists(path))
               throw new Exception("Confirmed current mode did not release pending recovery");
           var backups=Directory.GetFiles(folder,"*.bak");
           if(backups.Length!=1 || File.ReadAllText(backups[0])!=json)throw new Exception("Recovery backup lost");
           Console.WriteLine("PASS: decline keeps recovery pending; confirmation archives the exact record");
       } finally {Directory.Delete(folder,true);}
   }
   var panel=DisplayLayout.ReferenceSize(display);
   Console.WriteLine("Current desktop {0}x{1}, panel {2}x{3}",display.Mode.Width,display.Mode.Height,panel[0],panel[1]);
   var s=new LayoutSnapshot {PathCount=1, ModeCount=3, Paths=new byte[72], Modes=new byte[192]};
   Put(s.Paths,32,(1<<16)|2);
   Put(s.Modes,0,1); Put(s.Modes,64,2); Put(s.Modes,128,3);
   Put(s.Modes,16,2168); Put(s.Modes,20,1440);
   Put(s.Modes,104,2168); Put(s.Modes,108,1440);
   Put(s.Modes,144,2168); Put(s.Modes,148,1440);
   Put(s.Modes,160,2168); Put(s.Modes,164,1440);
   Put(s.Modes,176,2168); Put(s.Modes,180,1440);
   if(DisplayLayout.MatchesLeft(s,0,2168,1440,2560,1440))throw new Exception("Reduced signal mistaken for left placement");
   Put(s.Modes,104,2560); Put(s.Modes,144,2560);
   if(!DisplayLayout.MatchesLeft(s,0,2168,1440,2560,1440))throw new Exception("Valid left region rejected");
   Put(s.Modes,152,196); Put(s.Modes,160,2364);
   if(DisplayLayout.MatchesLeft(s,0,2168,1440,2560,1440))throw new Exception("Centered image mistaken for left placement");
   Console.WriteLine("PASS: native left region distinguished from reduced signal and centered image");
   if(!DisplayLayout.SameSignalRate(60,59.951) || DisplayLayout.SameSignalRate(60,59) || DisplayLayout.SameSignalRate(60,120))
       throw new Exception("Physical refresh comparison did not distinguish nominal rounding from a changed mode");
   var rect=new NvScanRect { Width=2168, Height=1440 };
   var scan=new NvScanout {Desktop=rect,Source=rect,Output=rect,PanelWidth=2560,PanelHeight=1440};
   if(!scan.Outputs(2168,1440,2560,1440))throw new Exception("Direct GPU left viewport rejected");
   scan.Output.X=196;
   if(scan.Outputs(2168,1440,2560,1440))throw new Exception("Centered GPU viewport accepted");
   scan.Output.X=0; scan.Output.Width=2560;
   if(scan.Outputs(2168,1440,2560,1440))throw new Exception("Stretched GPU viewport accepted");
   if(display.Vendor=="NVIDIA") using(var nv=new Nvidia()){
       var output=nv.ReadScanout(nv.DisplayId(display.Device));
       if(output.HasValue)Console.WriteLine("NVIDIA output {0}, signal {1} Hz",output.Value.Output,DisplayLayout.SignalHz(DisplayLayout.Capture(),display));
   }
   Console.WriteLine("PASS: physical refresh and GPU output verification");
   var live=new LayoutSnapshot { PathCount=1, ModeCount=3, Paths=(byte[])s.Paths.Clone(), Modes=(byte[])s.Modes.Clone() };
   Put(live.Paths,0,42); Put(live.Paths,20,42);
   var rebound=DisplayLayout.RebindAdapter(s,live);
   if(ReferenceEquals(rebound,s) || BitConverter.ToInt64(rebound.Paths,20)!=42 || BitConverter.ToInt64(rebound.Paths,0)!=42)
       throw new Exception("Stale CCD path adapter was not replaced");
   for(int i=0;i<3;i++) if(BitConverter.ToInt64(rebound.Modes,i*64+8)!=42 || BitConverter.ToInt64(s.Modes,i*64+8)!=0)
       throw new Exception("Recovery mode adapters or original snapshot invalid");
   Put(live.Paths,28,7);
   if(!ReferenceEquals(s,DisplayLayout.RebindAdapter(s,live)))throw new Exception("Different output rebound");
   Console.WriteLine("PASS: stale adapter rebound without changing original geometry or selecting a different output");
 }
 static int Main(string[] args) {
  Native.SetProcessDPIAware();
  if(args.Length==3&&args[0]=="--guard")return ResolutionTrial.RunGuard(int.Parse(args[1]),args[2]);
  try{
   var display=Native.Displays()[0];var before=Native.Current(display.Device);
   Inspect(display);
   if(args.Length==1 && args[0]=="--inspect")return 0;
   Recovery saved=null;
   try { using(var trial=new ResolutionTrial()) {
    trial.BeginLeft(display,2048,1440);
    saved=Storage.Read<Recovery>(Storage.RecoveryPath);
    var actual=Native.Current(display.Device);
    Console.WriteLine("Active desktop={0}x{1} {2}Hz; left region retained={3}",actual.Width,actual.Height,actual.Frequency,DisplayLayout.IsLeft(display,2048,1440));
    if(actual.Width!=2048||actual.Height!=1440||!DisplayLayout.IsLeft(display,2048,1440))throw new Exception("Left layout changed by driver");
    trial.Keep();
    if(!DisplayLayout.IsLeft(display,2048,1440))throw new Exception("Saved layout changed by driver");
    Console.WriteLine("PASS: left desktop retained after saving to Windows database");
   }} finally {if(saved!=null)ResolutionTrial.Restore(saved);}
   using(var trial=new ResolutionTrial()) {
    trial.BeginLeft(display,2048,1440);
    var expired=Storage.Read<Recovery>(Storage.RecoveryPath);expired.DeadlineUtcTicks=DateTime.UtcNow.AddSeconds(-1).Ticks;Storage.Write(Storage.RecoveryPath,expired);
    for(int i=0;i<60&&File.Exists(Storage.RecoveryPath);i++)Thread.Sleep(100);
    if(File.Exists(Storage.RecoveryPath))throw new Exception("Layout watchdog failed");
    trial.Revert();Console.WriteLine("PASS: independent watchdog restored original full-monitor layout");
   }
   var restored=Native.Current(display.Device);
   if(restored.Width!=before.Width||restored.Height!=before.Height||restored.Frequency!=before.Frequency)throw new Exception("Original mode was not restored");
   Console.WriteLine("PASS: original desktop restored");return 0;
  }catch(Exception e){Console.WriteLine(e);return 1;}
 }
}
