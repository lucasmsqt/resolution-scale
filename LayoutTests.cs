using System;
using System.Threading;
using System.IO;
using TelaUtil;
class LeftTest {
 static int Main(string[] args) {
  Native.SetProcessDPIAware();
  if(args.Length==3&&args[0]=="--guard")return ResolutionTrial.RunGuard(int.Parse(args[1]),args[2]);
  try{
   var display=Native.Displays()[0];var before=Native.Current(display.Device);
   var config=DisplayLayout.Left(display,2048,1440);
   Console.WriteLine("PASS: left layout validated");
   Recovery saved=null;
   try { using(var trial=new ResolutionTrial()) {
    trial.Begin(display,before,config);
    saved=Storage.Read<Recovery>(Storage.RecoveryPath);
    var actual=Native.Current(display.Device);
    Console.WriteLine("Active desktop={0}x{1} {2}Hz; left region retained={3}",actual.Width,actual.Height,actual.Frequency,DisplayLayout.IsLeft(display,2048,1440));
    if(actual.Width!=2048||actual.Height!=1440||!DisplayLayout.IsLeft(display,2048,1440))throw new Exception("Left layout changed by driver");
    trial.Keep();
    if(!DisplayLayout.IsLeft(display,2048,1440))throw new Exception("Saved layout changed by driver");
    Console.WriteLine("PASS: left desktop retained after saving to Windows database");
   }} finally {if(saved!=null)ResolutionTrial.Restore(saved);}
   using(var trial=new ResolutionTrial()) {
    trial.Begin(display,before,DisplayLayout.Left(display,2048,1440));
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
