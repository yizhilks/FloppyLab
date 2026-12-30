using System;
using System.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;
namespace FloppyLab {
 // Every Windows I/O call belongs to one dedicated worker. A cancellation is
 // terminal for that job, even if the driver subsequently reports success.
 internal sealed class IoWatch:IDisposable {
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll",SetLastError=true)] static extern SafeWaitHandle OpenThread(uint access,bool inherit,uint id);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool CancelSynchronousIo(SafeWaitHandle thread);
    readonly object gate=new object();
    readonly Func<bool> stop;
    readonly Action<string> log;
    readonly Func<int> interrupt;
    readonly SafeWaitHandle worker;
    readonly Timer timer;
    readonly Stopwatch job=Stopwatch.StartNew(),clock=new Stopwatch();
    readonly int total;
    bool terminal,closed,sent;
    int limit,tries,nextReport;
    string active,timeout;
    public IoWatch(Func<bool> stopped,Action<string> reporter) : this(stopped,reporter,null,900000) {}
    internal IoWatch(Func<bool> stopped,Action<string> reporter,Func<int> fake,int totalMs) {
        stop=stopped;log=reporter;total=totalMs;
        if(fake==null){
            worker=OpenThread(1,false,GetCurrentThreadId());
            int err=Marshal.GetLastWin32Error();
            if(worker.IsInvalid){worker.Dispose();throw new Win32Exception(err,"无法开启操作超时保护，未开始。");}
            interrupt=delegate{return CancelSynchronousIo(worker)?0:Marshal.GetLastWin32Error();};
        } else interrupt=fake;
        timer=new Timer(Tick,null,100,100);
    }
    void SetTerminal(){
        if(terminal)return;
        if(stop())terminal=true;
        else if(job.ElapsedMilliseconds>=total){terminal=true;timeout="总时限已到";}
        else if(active!=null&&clock.ElapsedMilliseconds>=limit){terminal=true;timeout=active+" 超过 "+limit/1000+" 秒";}
    }
    void Tick(object ignored) {
        lock(gate){
            if(closed || active==null)return;
            SetTerminal();
            if(terminal&&!sent){
                if(tries==0)log((timeout??"收到停止操作请求")+"，尝试取消「"+active+"」，请勿拔线。");
                int err=interrupt();tries++;
                sent=err!=1168||tries>=3;
                if(sent)log(err==0?"已向 Windows 请求取消，等待驱动返回。":"取消请求返回 Windows "+err+"，仍需等待驱动返回。");
            }
            if(clock.ElapsedMilliseconds>=nextReport){
                log(active+"  已等待 "+clock.ElapsedMilliseconds/1000+" 秒"+(terminal?"，等待驱动退出。":"，本次时限 "+limit/1000+" 秒。"));
                nextReport+=15000;
            }
        }
    }
    public void Check(){
        lock(gate){
            SetTerminal();
            if(timeout!=null)throw new TimeoutException(timeout+"，本次操作已停止。请查看日志。");
            if(terminal||closed)throw new OperationCanceledException();
        }
    }
    public void Pause(int milliseconds){
        var sw=Stopwatch.StartNew();
        while(sw.ElapsedMilliseconds<milliseconds){
            Check();Thread.Sleep(Math.Max(1,Math.Min(40,milliseconds-(int)sw.ElapsedMilliseconds)));
        }
        Check();
    }
    sealed class Pending:IDisposable {
        readonly IoWatch owner;
        public Pending(IoWatch w){owner=w;}
        public void Dispose(){owner.End();}
    }
    public IDisposable Begin(string name,int maxMs=30000) {
        lock(gate){
            Check();
            if(active!=null)throw new InvalidOperationException("重叠的驱动请求");
            limit=maxMs;nextReport=15000;sent=false;tries=0;
            clock.Restart();active=name;
            return new Pending(this);
        }
    }
    void End(){
        lock(gate){
            SetTerminal();
            clock.Stop();active=null;
            Check();
        }
    }
    public void Dispose(){
        lock(gate){
            closed=true;
            timer.Dispose();
            if(worker!=null)worker.Dispose();
        }
    }
 }
 internal static class MediaPolicy {
    public const int GapMs=500;
    public static int Query(Func<int> read,Action<int> pause,Action<string> log,Action checkPath) {
        for(int attempt=0;;attempt++){
            int error=read();
            if(error!=121||attempt==2){
                if(error==0&&attempt>0)log("介质查询已响应，将校验返回值和盘片状态。");
                return error;
            }
            int delay=attempt==0?1000:2000;
            log("介质计数查询超时 (Windows 121)，"+delay/1000+" 秒后只重试查询 "+(attempt+1)+"/2。");
            pause(delay);checkPath();
        }
    }
    public static void Match(int? expected,int? actual,string detail) {
        if(!expected.HasValue||!actual.HasValue)throw new InvalidOperationException("无法核实介质计数，已阻止写入。"+detail);
        if(actual!=expected)throw new InvalidOperationException("介质计数变化 "+unchecked((uint)expected.Value)+" → "+unchecked((uint)actual.Value)+"。已停止。");
    }
 }
}
