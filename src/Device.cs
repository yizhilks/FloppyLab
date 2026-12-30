using System;
using System.IO;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Collections.Generic;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace FloppyLab {
 internal sealed class Unit {
    public string Letter, Path;
    public override string ToString(){return Letter+"    "+Path.Substring(Path.LastIndexOf('\\')+1);}
 }
 internal sealed class Info {
    public bool Current,Support,Conflict,Absent;
    public int WriteError,GeoError;
    public string Model="",Identity="";
    public int? Change;
    public string CounterStatus="";
    public bool CanFormat {
        get { return !Absent && !Conflict && (Current || Support) && Change.HasValue && WriteError==0; }
    }
    public bool CanBuild {get{return CanFormat && Current && WriteError==0;}}
    public string Protection {get{return Absent?"无介质":WriteError==0?"未开启":WriteError==19?"已开启":"未能确认";}}
    public string Spec {get{return Absent?"请插盘":Conflict?"规格不符":Current?"1.44 MB":Support?"支持 1.44 MB":"规格未知";}}
    public string Detail() {
        return Model+"   介质计数 "+CounterStatus+"   规格 "+Spec+"   写保护 "+Protection+
          (GeoError==0?"":"   几何查询 "+GeoError)+(WriteError==0?"":"   写保护查询 "+WriteError);
    }
 }
 internal sealed class Device : IMedia,IDisposable {
    const uint GEOM=0x70000, MEDIA=0x70c00, STORAGE_MEDIA=0x2d0c00, PROP=0x2d1400,
        WRITABLE=0x70024, FORMAT=0x7c018, LOCK=0x90018, UNLOCK=0x9001c, DISMOUNT=0x90020,
        CHECK=0x2d4800;
    const uint READ=0x80000000, WRITE=0x40000000, NOCACHE=0x20000000, THROUGH=0x80000000;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern SafeFileHandle CreateFile(string f,uint a,uint s,IntPtr sa,uint c,uint flags,IntPtr template);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]static extern uint QueryDosDeviceW(string letter,[Out] char[] buf,int len);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool DeviceIoControl(SafeFileHandle h,uint code,byte[] input,int len,[Out] byte[] output,int cap,out int size,IntPtr ov);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool ReadFile(SafeFileHandle h,IntPtr ptr,int n,out int done,IntPtr ov);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool WriteFile(SafeFileHandle h,IntPtr ptr,int n,out int done,IntPtr ov);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetFilePointerEx(SafeFileHandle h,long off,out long pos,int origin);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool FlushFileBuffers(SafeFileHandle h);
    [DllImport("kernel32.dll")]internal static extern uint SetErrorMode(uint mode);
    // QueryDosDeviceW can return several strings. Only the first mapping is current.
    internal static string FirstMapping(char[] buf,uint used) {
        if(buf==null||used==0||used>buf.Length)return "";
        int n=0;
        while(n<used && buf[n]!='\0')n++;
        if(n==used || n==0)return "";
        return new string(buf,0,n);
    }
    static string PathOf(string letter) {
        char[] buf=new char[4096];
        uint used=QueryDosDeviceW(letter,buf,buf.Length);
        return FirstMapping(buf,used);
    }
    public static Unit[] List(Action<string> diagnostic){
        return Enumerate(PathOf,diagnostic);
    }
    internal static Unit[] Enumerate(Func<string,string> pathOf,Action<string> diagnostic){
        List<Unit> devices=new List<Unit>();
        for(char c='A';c<='Z';c++) {
            string letter=c+":",path=pathOf(letter);
            if(Engine.Target(letter,path))devices.Add(new Unit{Letter=letter,Path=path});
            else if(c=='A'||c=='B')diagnostic(letter+"  "+(String.IsNullOrEmpty(path)?"没有设备映射":"设备不符合软驱条件，已跳过。"));
        }
        return devices.ToArray();
    }
    readonly IoWatch watch;
    readonly Action<string> log;
    bool retried;
    string location="设备检测";
    readonly Unit unit;SafeFileHandle handle;
    IntPtr raw,aligned;bool locked,authorized,changed;
    Mode operation;int? change;
    public bool WholeDone { get; private set; }
    string counterStatus="";
    void CheckPath() {
        if(!Engine.Target(unit.Letter,unit.Path)||!String.Equals(unit.Path,PathOf(unit.Letter),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("软驱映射已改变，已停止。请刷新设备。");
    }
    public Device(Unit target,Mode mode,IoWatch watchdog,Action<string> logger) {
        watch=watchdog;log=logger;
        unit=target;operation=mode;CheckPath();
        bool write=Engine.IsFormat(mode)||mode==Mode.Rebuild;
        try {
            using(watch.Begin("打开软驱")){
            handle=CreateFile(@"\\.\"+unit.Letter,READ|(write?WRITE:0u),3,IntPtr.Zero,3,NOCACHE|(write?THROUGH:0u),IntPtr.Zero);
            int e=Marshal.GetLastWin32Error();
            if(handle.IsInvalid)throw new Win32Exception(e);}
            CheckPath();
            raw=Marshal.AllocHGlobal(Engine.TrackSize+4095);
            aligned=new IntPtr((raw.ToInt64()+4095)&~4095L);
        } catch {Dispose();throw;}
    }
    int Call(uint code,byte[] input,byte[] output,out int size) {
        string name;
        switch(code){
            case CHECK:name="介质计数";break;
            case FORMAT:name=operation==Mode.Whole?"整盘格式化":"磁道格式化";break;
            case LOCK:name="锁定软驱";break;
            case WRITABLE:name="写保护检查";break;
            case PROP:name="设备信息";break;
            case GEOM:name="介质规格";break;
            case DISMOUNT:name="卸载卷";break;
            case UNLOCK:name="解除锁定";break;
            default:name="支持的介质";break;
        }
        using(watch.Begin(name,code==FORMAT?(operation==Mode.Whole?300000:60000):30000)){
        bool ok=DeviceIoControl(handle,code,input,input==null?0:input.Length,output,output==null?0:output.Length,out size,IntPtr.Zero);
        int result=ok?0:Marshal.GetLastWin32Error();
        if(result!=0)log(location+" · "+name+"   Windows "+result+"   "+new Win32Exception(result).Message);
        return result;
        }
    }
    int Simple(uint code){int n;return Call(code,null,null,out n);}
    static string Field(byte[] b,int n,int pos) {
        int i=BitConverter.ToInt32(b,pos);if(i<36||i>=n)return "";
        int end=i;while(end<n&&end-i<45&&b[end]!=0)end++;
        return Encoding.ASCII.GetString(b,i,end-i).Trim();
    }
    static bool NoDisk(int e){return e==21||e==1112||e==1167;}
    int? Count(){
        int n=0;byte[] b=new byte[4];int calls=0;
        int e=MediaPolicy.Query(delegate{calls++;return Call(CHECK,null,b,out n);},watch.Pause,log,CheckPath);
        retried=calls>1;
        if(e==0&&n==4){
            counterStatus=BitConverter.ToUInt32(b,0).ToString();
            return BitConverter.ToInt32(b,0);
        }
        counterStatus=e==0?"未返回计数（"+n+" 字节）":"查询失败（Windows "+e+"）";
        if(e==1110||e==1167||e==1112||e==121)throw new Win32Exception(e);
        return null;
    }
    public Info Inspect() {
        Info a=new Info{Identity=unit.Letter+unit.Path};int n;
        byte[] b=new byte[4096];
        if(Call(PROP,new byte[12],b,out n)==0&&n>=36) {
            a.Model=(Field(b,n,12)+" "+Field(b,n,16)).Trim();
            if(BitConverter.ToInt32(b,28)==7)a.Model="USB  "+a.Model;
        }
        if(String.IsNullOrWhiteSpace(a.Model))a.Model=unit.ToString();
        a.GeoError=Call(GEOM,null,b,out n);
        if(a.GeoError==0&&n>=24) {
            a.Current=Engine.Geometry(b,0);
            a.Conflict=!a.Current&&BitConverter.ToInt32(b,8)!=0;
        }
        foreach(uint c in new uint[]{MEDIA,STORAGE_MEDIA}) {
            if(Call(c,null,b,out n)==0)for(int j=0;j+24<=n;j+=24)if(Engine.Geometry(b,j))a.Support=true;
            if(a.Support)break;
        }
        a.WriteError=Simple(WRITABLE);
        a.Absent=NoDisk(a.GeoError)||NoDisk(a.WriteError);
        if(!a.Absent){a.Change=Count();a.CounterStatus=counterStatus;}else a.CounterStatus="无盘";
        return a;
    }
    public void Prepare(Info expected) {
        if(!Engine.IsFormat(operation)&&operation!=Mode.Rebuild)throw new InvalidOperationException();
        int e=Simple(LOCK);
        if(e!=0)throw new InvalidOperationException("无法独占软驱 ("+e+")。请关闭该盘窗口和占用软盘的程序后重试。");
        locked=true;CheckPath();location="锁定后复核";
        Info now=Inspect();
        if(expected!=null)MediaPolicy.Match(expected.Change,now.Change,now.CounterStatus);
        if(expected==null||expected.Identity!=now.Identity||expected.Model!=now.Model||expected.Current!=now.Current ||
          expected.Change!=now.Change||expected.WriteError!=now.WriteError||
          (Engine.IsFormat(operation)? !now.CanFormat || !expected.CanFormat: !now.CanBuild || !expected.CanBuild))
            throw new InvalidOperationException("设备或介质状态已变化，写入未开始。请重新检测。");
        change=now.Change;authorized=true;
    }
    void Guard() {
        if(!authorized||!locked)throw new InvalidOperationException("未获得独占写入权限。");
        CheckPath();
        int? observed=Count();
        MediaPolicy.Match(change,observed,counterStatus);
        if(retried){
            CheckPath();
            int err=Simple(WRITABLE);
            if(err!=0)throw new Win32Exception(err);
            log(location+" · 映射、写保护与介质计数均已复核，计数 "+counterStatus+"。");
        }
        watch.Check();
    }
    public void FormatTrack(int t) {
        if(operation!=Mode.Format)throw new InvalidOperationException();
        location="格式化 · "+Engine.Track(t);
        RequestFormat(Engine.FormatArgs(t));
        if(t<4||(t+1)%10==0)log(location+" · 请求成功 "+(t+1)+"/160，待回读。");
        watch.Pause(MediaPolicy.GapMs);
    }
    public void FormatWhole(){
        if(operation!=Mode.Whole||WholeDone)throw new InvalidOperationException();
        location="整盘格式化";
        RequestFormat(Engine.WholeArgs());
        WholeDone=true;
    }
    void RequestFormat(byte[] args) {
        Guard();
        int n;byte[] bad=new byte[320];changed=true;
        int e=Call(FORMAT,args,bad,out n);
        if(e!=0)throw new Win32Exception(e);
        if(n!=0)throw new IOException("驱动报告坏磁道，编号 "+BitConverter.ToUInt16(bad,0)+"。");
    }
    void Seek(int t,byte[] b) {
        if(t<0||t>=Engine.Tracks||b.Length!=Engine.TrackSize)throw new ArgumentOutOfRangeException();
        long offset=(long)t*Engine.TrackSize,p;
        using(watch.Begin("磁道定位"))
        if(!SetFilePointerEx(handle,offset,out p,0))throw new Win32Exception(Marshal.GetLastWin32Error());
        if(p!=offset)throw new IOException("定位失败。");
    }
    public void Read(int t,byte[] b) {
        location=(locked?"回读":"只读")+" · "+Engine.Track(t);
        if(locked)Guard();
        Seek(t,b);int n;
        using(watch.Begin(location))
        if(!ReadFile(handle,aligned,b.Length,out n,IntPtr.Zero))throw new Win32Exception(Marshal.GetLastWin32Error());
        if(n!=b.Length)throw new IOException("未能读完整条磁道。");
        Marshal.Copy(aligned,b,0,n);
    }
    public void Write(int t,byte[] b) {
        if(operation==Mode.Whole&&!WholeDone)throw new InvalidOperationException();
        location="写入 · "+Engine.Track(t);
        Guard();Seek(t,b);int n;
        Marshal.Copy(b,0,aligned,b.Length);changed=true;
        using(watch.Begin(location))
        if(!WriteFile(handle,aligned,b.Length,out n,IntPtr.Zero))throw new Win32Exception(Marshal.GetLastWin32Error());
        if(n!=b.Length)throw new IOException("写入长度不足。");
    }
    public void Sync(){
        location="刷新写入";Guard();using(watch.Begin(location))if(!FlushFileBuffers(handle))throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    public void Dispose(){
        authorized=false;
        try {
            if(locked){
                location="释放软驱";
                if(changed)Simple(DISMOUNT);
                Simple(UNLOCK);
            }
        } finally {
            locked=false;
            if(handle!=null)handle.Dispose();
            if(raw!=IntPtr.Zero){Marshal.FreeHGlobal(raw);raw=IntPtr.Zero;}
        }
    }
 }
}
