#if TEST
using System;
using System.IO;
using System.ComponentModel;
using System.Collections.Generic;
namespace FloppyLab {
 class Mock:IMedia {
   public byte[] data=new byte[Engine.Bytes];
   public int batches;
   public void FormatWhole(){batches++;if(failFmt==0)throw new Win32Exception(50);}
   public int formats,writes,reads,flushes;
   public int failFmt=-1,failWrite=-1,damage=-1;
   public HashSet<int> bad=new HashSet<int>();
   public void FormatTrack(int t){if(t==failFmt)throw new Win32Exception(50);if(t!=formats++)throw new Exception("sequence");}
   public void Write(int t,byte[] b){
     if(t==failWrite)throw new Win32Exception(19);
     if(t!=159-writes++)throw new Exception("unexpected write");
     Buffer.BlockCopy(b,0,data,t*Engine.TrackSize,b.Length);
   }
   public void Read(int t,byte[] b){
     reads++;if(bad.Contains(t))throw new Win32Exception(23);
     Buffer.BlockCopy(data,t*Engine.TrackSize,b,0,b.Length);
     if(t==damage)b[9123]^=1;
   }
   public void Sync(){flushes++;}
 }
 class Tests {
    static int passed=0;
    static void Check(bool condition,string caption){if(!condition)throw new Exception("FAIL "+caption);passed++;Console.WriteLine("PASS "+caption);}
    static string Test(Mock d,Mode op,Func<bool> stop=null){
      if(stop==null)stop=delegate{return false;};
      return Engine.Run(d,op,delegate(int t,State s,string phase){if(t==-1&&op==Mode.Whole&&phase=="整盘格式化")return;if(t<0||t>=160)throw new Exception();},delegate{},stop);
    }
    static void Expect(Mock d,Mode op,int code){
      try{Test(d,op);throw new Exception("failure not caught");}
      catch(Win32Exception e){Check(code==e.NativeErrorCode,"Windows "+code+" surfaced");}
    }
    static string Mapping(string multi){
      return Device.FirstMapping(multi.ToCharArray(),(uint)multi.Length);
    }
    static void Main(){
      string floppy=@"\Device\Floppy0", fixedDrive=@"\Device\HarddiskVolume5";
      Check(Mapping(floppy+"\0\0")==floppy,"floppy mapping from MULTI_SZ");
      Check(Mapping(floppy+"\0"+fixedDrive+"\0\0")==floppy,"current mapping comes first");
      Check(Mapping(fixedDrive+"\0"+floppy+"\0\0")==fixedDrive,"obsolete floppy mapping ignored");
      Check(Mapping("\0"+floppy+"\0")=="","reject empty current mapping");
      Check(Mapping(floppy)=="" && Device.FirstMapping(new char[4],5)=="","reject truncated buffer");
      Check(Device.FirstMapping(floppy.ToCharArray(),0)=="","no drive mapping");
      Unit[] units=Device.Enumerate(delegate(string letter){
         if(letter=="A:")return Mapping(floppy+"\0\0");
         if(letter=="B:")return Mapping(fixedDrive+"\0"+floppy+"\0\0");
         if(letter=="C:")return fixedDrive;
         return "";
      },delegate{});
      Check(units.Length==1&&units[0].Letter=="A:"&&units[0].Path==floppy,"drive enumeration selects only current floppy");
      Check(Device.Enumerate(delegate{return "";},delegate{}).Length==0,"no floppy present");
      Check(Engine.Target("A:",@"\Device\Floppy0")&&Engine.Target("B:",@"\Device\Floppy12"),"floppy path");
      foreach(string s in new string[]{@"\Device\HarddiskVolume1",@"\Device\CdRom0",@"\Device\Floppy0\path",@"\??\C:\sub",@"\Device\Floppy0x","",null})
        Check(!Engine.Target("A:",s),"reject "+s);
      Check(!Engine.Target("C:",@"\Device\Floppy0"),"reject C");
      byte[] geometry=new byte[24];geometry[0]=80;geometry[8]=2;geometry[12]=2;geometry[16]=18;geometry[21]=2;
      Check(Engine.Geometry(geometry,0),"1.44 MB media");
      geometry[16]=9;Check(!Engine.Geometry(geometry,0),"reject 720 KB layout");
      Info a=new Info{Current=true,Support=true};
      Check(!a.CanFormat&&!a.CanBuild,"unknown counter cannot write");a.Change=0;
      Check(a.CanFormat&&a.CanBuild,"writable recognized");
      a.WriteError=19;Check(!a.CanFormat&&!a.CanBuild,"write protect");
      a.WriteError=0;a.Absent=true;Check(!a.CanFormat&&!a.CanBuild,"no disk");
      a.Absent=false;a.Conflict=true;Check(!a.CanFormat&&!a.CanBuild,"conflicting geometry");
      a.Conflict=false;a.Current=false;Check(a.CanFormat&&!a.CanBuild,"unknown media limited to track mode");
      a.Support=false;Check(!a.CanFormat&&!a.CanBuild,"no supported format");
      for(int t=0;t<160;t++){
        byte[] b=Engine.FormatArgs(t);
        int[] x=new int[5];Buffer.BlockCopy(b,0,x,0,20);
        if(x[0]!=2||x[1]!=t/2||x[2]!=t/2||x[3]!=t%2||x[4]!=t%2)throw new Exception("wrong CHS");
      }
      Check(true,"160 Windows format parameter sets");
      Mock d=new Mock();
      Test(d,Mode.Scan);Check(d.reads==160&&d.formats==0&&d.writes==0,"read-only scan");
      d=new Mock();d.bad.Add(0);d.bad.Add(50);Check(Test(d,Mode.Scan).Contains("失败 2 条")&&d.reads==160,"isolated errors");
      d=new Mock();for(int i=0;i<6;i++)d.bad.Add(i);
      Check(Test(d,Mode.Scan).Contains("已停止")&&d.reads==4,"consecutive errors stop");
      d=new Mock();d.failFmt=0;Expect(d,Mode.Format,50);Check(d.writes==0,"no automatic fallback");
      d=new Mock();d.failWrite=100;Expect(d,Mode.Rebuild,19);Check(d.reads==0&&d.data[510]==0,"boot sector not written prematurely");
      d=new Mock();d.damage=20;
      try{Test(d,Mode.Format);throw new Exception("mismatch missed");}catch(IOException){Check(d.reads==21,"readback mismatch");}
      d=new Mock();
      try{Test(d,Mode.Format,delegate{return d.formats>=4;});throw new Exception("no cancel");}catch(OperationCanceledException){Check(d.formats==4&&d.writes==0,"cancel between tracks");}
      d=new Mock();Test(d,Mode.Rebuild);
      Check(d.formats==0&&d.writes==160&&d.reads==160&&d.flushes==1,"rebuild only");
      d=new Mock();Test(d,Mode.Format);
      Check(d.formats==160&&d.writes==160&&d.reads==160&&d.flushes==1,"full format and compare");
      int[] range=new int[5];Buffer.BlockCopy(Engine.WholeArgs(),0,range,0,20);
      Check(range[0]==2&&range[1]==0&&range[2]==79&&range[3]==0&&range[4]==1,"whole CHS parameters");
      d=new Mock();Test(d,Mode.Whole);
      Check(d.batches==1&&d.formats==0&&d.writes==160&&d.reads==160&&d.flushes==1,"one request then write and verify");
      d=new Mock();d.failFmt=0;Expect(d,Mode.Whole,50);Check(d.batches==1&&d.writes==0,"unsupported request stops");
      d=new Mock();try{Test(d,Mode.Whole,delegate{return d.batches==1;});throw new Exception("no cancel");}catch(OperationCanceledException){Check(d.writes==0,"cancel while waiting blocks next write");}
      d=new Mock();Test(d,Mode.Whole);
      int attempts=0,checks=0;
      var waits=new List<int>();
      int e1=MediaPolicy.Query(delegate{return ++attempts<=2?121:0;},waits.Add,delegate{},delegate{checks++;});
      Check(e1==0&&attempts==3&&checks==2&&waits.Count==2&&waits[0]==1000&&waits[1]==2000,"two delayed query retries with mapping check");
      attempts=0;int e2=MediaPolicy.Query(delegate{attempts++;return 121;},delegate{},delegate{},delegate{});
      Check(e2==121&&attempts==3,"persistent 121 limited to three attempts");
      attempts=0;int e3=MediaPolicy.Query(delegate{attempts++;return 1110;},delegate{},delegate{},delegate{});
      Check(e3==1110&&attempts==1,"media change not retried");
      try{MediaPolicy.Match(0,1,"");throw new Exception("no guard");}catch(InvalidOperationException){Check(true,"changed count blocked");}
      try{MediaPolicy.Match(0,null,"");throw new Exception("no guard");}catch(InvalidOperationException){Check(true,"missing count blocked");}
      MediaPolicy.Match(0,0,"");Check(true,"counter zero valid");
      int cancels=0;
      using(IoWatch w=new IoWatch(delegate{return false;},delegate{},delegate{System.Threading.Interlocked.Increment(ref cancels);return 0;},4000)){
         try{using(w.Begin("test",100)){System.Threading.Thread.Sleep(480);}throw new Exception("timeout missing");}
         catch(TimeoutException){Check(cancels==1,"single stalled request cancellation");}
         try{w.Check();throw new Exception("timeout not terminal");}catch(TimeoutException){Check(true,"timeout blocks further calls");}
      }
      bool stop=false;cancels=0;
      using(IoWatch w=new IoWatch(delegate{return stop;},delegate{},delegate{cancels++;return 0;},4000)){
         try{using(w.Begin("test")){stop=true;System.Threading.Thread.Sleep(350);}throw new Exception("cancel missing");}
         catch(OperationCanceledException){Check(cancels==1,"cancel active operation");}
      }
      using(IoWatch w=new IoWatch(delegate{return false;},delegate{},delegate{return 0;},35)){
         try{w.Pause(140);throw new Exception("total timeout missing");}catch(TimeoutException){Check(true,"overall timeout during wait");}
      }
      Check(MediaPolicy.GapMs==500,"pacing active");
      File.WriteAllBytes("test.img",d.data);Console.WriteLine(passed+" checks passed.");
    }
 }
}
#endif
