using System;
using System.ComponentModel;
using System.Drawing;



using System.Threading;
using System.Windows.Forms;
using System.Security.Principal;
using System.Reflection;
[assembly: AssemblyTitle("FloppyLab 软盘检测与格式化")]
[assembly: AssemblyVersion("1.0.3.0")]

namespace FloppyLab {
 internal class MainForm:Form {
    static Color C(string s){return ColorTranslator.FromHtml("#"+s);}
    static readonly Color ink=C("15313B"),muted=C("526D78"),teal=C("006F68"),paper=C("F0F4F6"),red=C("A43730");
    static readonly Color[] colors={C("DFE8EB"),C("F8B843"),C("249889"),C("D74D42"),C("9184C9"),C("5084C6"),C("007264")};
    static readonly string face=Environment.OSVersion.Platform==PlatformID.Win32NT?"Microsoft YaHei UI":"Noto Sans CJK SC";
    static Font F(int sz,bool bold=false){return new Font(face,sz,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);}
    ComboBox drives;Button refresh,scan,whole,format,build,stop,copy;Label spec,protect,status,counts,device,runLabel;
    readonly System.Windows.Forms.Timer ticks=new System.Windows.Forms.Timer{Interval=500};
    readonly System.Diagnostics.Stopwatch elapsed=new System.Diagnostics.Stopwatch();
    Label duration;
    TextBox output;Grid grid; ProgressBar bar;Info info;volatile bool cancel;bool busy;
    Unit Selected {get{return drives.SelectedItem as Unit;}}
    static T Add<T>(Control p,T c,int x,int y,int w,int h)where T:Control {c.SetBounds(x,y,w,h);p.Controls.Add(c);return c;}
    static Label L(Control p,string text,int x,int y,int w,int h,int size,Color fg,bool bold=false) {
        return Add(p,new Label{Text=text,ForeColor=fg,Font=F(size,bold),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false},x,y,w,h);
    }
    static Button B(Control p,string text,int x,int y,int w,int h,Color bg,Color fg,Action click) {
        Button b=Add(p,new Button{Text=text,BackColor=bg,ForeColor=fg,FlatStyle=FlatStyle.Flat,Font=F(14,true),Cursor=Cursors.Hand,UseVisualStyleBackColor=false},x,y,w,h);
        b.FlatAppearance.BorderSize=0;
        b.EnabledChanged+=delegate{b.BackColor=b.Enabled?bg:C("EDF1F3");};
        b.Click+=delegate{click();};return b;
    }
    class Grid:Control {
        public State[] cells=new State[160];
        public Grid(){DoubleBuffered=true;BackColor=Color.White;}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            using(Font f=new Font("Consolas",12,GraphicsUnit.Pixel))using(var b=new SolidBrush(muted)){
               for(int r=0;r<8;r++){
                 g.DrawString((10*r).ToString("00")+"–"+(10*r+9).ToString("00"),f,b,0,r*23+1);
                 for(int c=0;c<20;c++)using(var fill=new SolidBrush(colors[(int)cells[20*r+c]]))
                  g.FillRectangle(fill,54+c*22+(c/2)*3,r*23,19,19);
               }
            }
        }
        public void ResetMap(){Array.Clear(cells,0,160);Invalidate();}
    }
    public MainForm() {
        AutoScaleMode=AutoScaleMode.None;Font=F(14);Text="FloppyLab 1.0.3   /   3.5 英寸软盘工具";
        BackColor=paper;StartPosition=FormStartPosition.CenterScreen;MaximizeBox=false;FormBorderStyle=FormBorderStyle.FixedSingle;
        AutoScroll=true;ClientSize=new Size(896,664);
        try{Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);}catch{}
        var surface=Add(this,new Panel(),0,0,896,664);
        var head=Add(surface,new Panel{BackColor=ink},0,0,896,76);
        head.Paint+=delegate(object o,PaintEventArgs e){
            Graphics g=e.Graphics;
            using(var y=new SolidBrush(C("FFD06B")))using(var bg=new SolidBrush(ink)){
                g.FillPolygon(y,new Point[]{new Point(26,17),new Point(62,17),new Point(69,24),new Point(69,59),new Point(26,59)});
                g.FillRectangle(bg,35,17,22,15);g.FillRectangle(y,48,19,5,10);
                g.FillRectangle(bg,33,40,29,19);g.FillRectangle(y,37,44,20,2);g.FillRectangle(y,37,50,14,2);
            }
        };
        L(head,"FloppyLab",84,9,165,36,25,Color.White,true);
        L(head,"软盘检测与格式化    v1.0.3",85,43,250,22,13,C("BED7DA"));
        L(head,"3.5″    /    1.44 MB    /    FAT12",647,18,245,40,15,Color.White,true);
        Panel top=Add(surface,new Panel{BackColor=Color.White},18,92,860,84);
        L(top,"目标软驱",18,7,120,22,13,muted);
        drives=Add(top,new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Font=F(16)},18,36,175,32);
        drives.SelectionChangeCommitted+=delegate{Start(Mode.Inspect);};
        refresh=B(top,"刷新检测",203,33,96,34,C("E0EFEE"),teal,Detect);
        L(top,"介质规格",329,7,140,22,13,muted);spec=L(top,"未检测",329,32,156,37,16,ink,true);
        L(top,"写保护",492,7,135,22,13,muted);protect=L(top,"待检测",492,32,127,37,16,ink,true);
        L(top,"设备名称",627,7,210,22,13,muted);device=L(top,"—",627,32,218,37,14,ink,true);
        Panel left=Add(surface,new Panel{BackColor=Color.White},18,190,560,309);
        L(left,"磁道状态",17,9,117,30,17,ink,true);
        L(left,"80 个柱面 × 2 个磁头  ·  每组左 0 / 右 1",222,10,333,28,13,muted);
        grid=Add(left,new Grid(),17,52,530,184);
        string[] names={"未测","处理中","可读","失败","已格","已写","已校验"};
        int lx=18;
        for(int j=0;j<names.Length;j++){
            Add(left,new Panel{BackColor=colors[j]},lx,252,11,11);
            L(left,names[j],lx+16,244,59,26,12,muted);lx+=j==1?84:73;
        }
        counts=L(left,"未扫描",17,270,530,31,13,ink);
        Panel right=Add(surface,new Panel{BackColor=Color.White},592,190,286,309);
        L(right,"操作",17,6,65,30,17,ink,true);
        duration=L(right,"用时 00:00",154,6,126,30,13,muted,true);
        ticks.Tick+=delegate{duration.Text="用时 "+elapsed.Elapsed.ToString(@"mm\:ss");};
        FormClosed+=delegate{ticks.Dispose();};
        scan=B(right,"只读扫描",17,39,252,36,teal,Color.White,delegate{Start(Mode.Scan);});
        L(right,"下方三项会清空整张软盘",17,77,260,27,13,red,true);
        whole=B(right,"整盘格式化 + 校验",17,106,252,34,C("FBE5E2"),red,delegate{Start(Mode.Whole);});
        format=B(right,"逐磁道格式化 + 校验",17,147,252,34,C("FBE5E2"),red,delegate{Start(Mode.Format);});
        build=B(right,"重建 FAT12 + 校验",17,188,252,34,C("FBE5E2"),red,delegate{Start(Mode.Rebuild);});
        stop=B(right,"停止操作",17,232,252,35,C("EAF0F2"),ink,delegate{cancel=true;stop.Enabled=false;Report("已请求停止，等待驱动返回。请勿拔出软驱。",true);});
        L(right,"逐磁道间隔 0.5 秒 · 超时保护已启用",17,272,261,25,12,muted);
        runLabel=L(surface,"等待检测",20,506,322,28,14,ink,true);
        bar=Add(surface,new ProgressBar{Maximum=160},350,514,417,10);
        copy=B(surface,"复制日志",781,505,97,30,C("DDE8EB"),ink,delegate{
            try{Clipboard.SetText(output.Text);status.Text="日志已复制。";}catch{status.Text="暂时无法复制，请手动选中日志。";}
        });
        status=L(surface,"请连接软驱并插入软盘。",20,536,860,25,14,teal,true);
        output=Add(surface,new TextBox{BorderStyle=BorderStyle.None,BackColor=ink,ForeColor=C("E0F2F2"),ReadOnly=true,Multiline=true,Font=F(13),ScrollBars=ScrollBars.Vertical},18,566,860,84);
        FormClosing+=delegate(object o,FormClosingEventArgs e){if(busy){e.Cancel=e.CloseReason!=CloseReason.WindowsShutDown;cancel=true;status.Text="正在等待软驱返回，停止后可关闭窗口。";}};
        UpdateButtons();
        Shown+=delegate{
            var screen=Screen.FromControl(this).WorkingArea;
            if(Height>screen.Height||Width>screen.Width){Size=new Size(Math.Min(screen.Width,Width),Math.Min(screen.Height,Height));CenterToScreen();}
#if !TEST
            Detect();
#endif
        };
    }
    void UpdateButtons(){
        drives.Enabled=!busy&&drives.Items.Count>0;refresh.Enabled=!busy;
        scan.Enabled=!busy&&info!=null&&!info.Absent&&!info.Conflict&&(info.Support||info.Current);
        format.Enabled=!busy&&info!=null&&info.CanFormat;
        whole.Enabled=format.Enabled;
        build.Enabled=!busy&&info!=null&&info.CanBuild;
        stop.Enabled=busy&&!cancel;copy.Enabled=output.TextLength>0;
    }
    void Log(string s){output.AppendText("  "+DateTime.Now.ToString("HH:mm:ss")+"    "+s+Environment.NewLine);copy.Enabled=true;}
    void Report(string s,bool warn){status.Text=s;status.ForeColor=warn?red:teal;Log(s);}
    void ShowInfo(Info a) {
        info=a;spec.Text=a==null?"—":a.Spec;protect.Text=a==null?"—":a.Protection;
        protect.ForeColor=a!=null&&a.WriteError!=0?red:teal;
        device.Text=a==null?"—":a.Model;
    }
    void Detect() {
        Unit old=Selected;drives.Items.Clear();ShowInfo(null);grid.ResetMap();counts.Text="未扫描";bar.Value=0;
        Log("FloppyLab 1.0.3   正在检查软驱映射…");
        try {foreach(Unit u in Device.List(Log))drives.Items.Add(u);}
        catch(Exception e){Report(e.Message,true);UpdateButtons();return;}
        if(drives.Items.Count==0){
            runLabel.Text="未找到 Windows 软驱";
            Report("请连接软驱再点「刷新检测」。只识别 Windows 的 Floppy 设备，普通 U 盘不会列出。",true);
            UpdateButtons();return;
        }
        drives.SelectedIndex=0;
        for(int i=0;i<drives.Items.Count;i++)if(old!=null&&((Unit)drives.Items[i]).Path==old.Path)drives.SelectedIndex=i;
        Start(Mode.Inspect);
    }
    bool Confirm(Unit u,Mode m){
        using(Form f=new Form()){
            f.Text="确认清空软盘";f.Font=F(14);f.ClientSize=new Size(452,276);f.BackColor=Color.White;
            f.StartPosition=FormStartPosition.CenterParent;f.MaximizeBox=f.MinimizeBox=false;f.FormBorderStyle=FormBorderStyle.FixedDialog;
            L(f,"清空 "+u.Letter+"  中的 1.44 MB 软盘",22,15,413,36,20,red,true);
            L(f,m==Mode.Whole?"一次请求全部磁道，再写入 FAT12 并回读。中途勿换盘。":m==Mode.Format?"逐条格式化磁道，写入 FAT12，最后回读整张盘。":"直接覆盖全部扇区并回读，不会重建物理磁道。",22,57,410,30,14,ink);
            L(f,info.Current?"确认插入的是可清空的盘片，全程请勿换盘。":"介质未识别。请核实 1.44 MB 标识及写保护，勿换盘。",22,88,415,28,14,red);
            string token="ERASE "+u.Letter;
            L(f,"输入  "+token+"  确认永久删除全部文件",22,127,412,28,14,red,true);
            var box=Add(f,new TextBox{Font=F(17)},22,160,402,33);
            Button no=B(f,"取消",192,217,94,38,paper,ink,delegate{f.DialogResult=DialogResult.Cancel;});
            var yes=B(f,"确认清空",296,217,129,38,red,Color.White,delegate{f.DialogResult=DialogResult.OK;});
            f.CancelButton=no;yes.Enabled=false;
            box.TextChanged+=delegate{yes.Enabled=box.Text==token;};
            return f.ShowDialog(this)==DialogResult.OK && box.Text==token;
        }
    }
    void Progress(int t,State s,string phase){
        if(t==-1){
            if(s==State.Busy){
                runLabel.Text="整盘格式化 · 等待驱动返回";
                counts.Text="驱动正在处理整盘请求，进度未知。";
                bar.Style=ProgressBarStyle.Marquee;
            }else{
                bar.Style=ProgressBarStyle.Blocks;
                for(int j=0;j<160;j++)grid.cells[j]=s;
                counts.Text="整盘请求已返回，尚未校验。";
                grid.Invalidate();
            }
            return;
        }
        grid.cells[t]=s;grid.Invalidate();
        if(s==State.Busy)runLabel.Text=phase+"    "+Engine.Track(t);
        int success=0,fail=0;
        State target=phase=="只读扫描"?State.Read:phase=="写入 FAT12"?State.Written:phase=="逐磁道格式化"?State.Formatted:State.Verified;
        foreach(State a in grid.cells){if(a==target)success++;if(a==State.Error)fail++;}
        bar.Value=success+fail;
        counts.Text=String.Format("{0}     {1} {2} / 160     失败 {3}",phase,phase=="逐磁道格式化"?"请求成功":"已完成",success,fail);
    }
    static string Error(Exception e) {
        var ex=e as Win32Exception;if(ex==null)return e.Message;
        int n=ex.NativeErrorCode;
        string note="";
        switch(n) {
            case 1:case 50:case 87:case 120:note="驱动未接受该请求或参数，不能据此判定磁道损坏。";break;
            case 5:case 32:case 33:note="请以管理员身份运行，并关闭占用软驱的程序。";break;
            case 19:note="写保护已开启，请取出软盘并遮住写保护孔。";break;
            case 1112:case 21:note="请插入软盘并等待驱动器就绪。";break;
            case 1110:case 1167:note="介质已变化或设备已断开，请重新检测。";break;
            case 121:note="驱动超时，已停止。请查看上一条日志中的请求类型。";break;
            case 1785:case 26:case 1005:note="驱动未识别介质。可换一台软驱交叉测试。";break;
            default:if(Engine.IsIO(n))note="读写失败，建议用另一台软驱复核。";break;
        }
        return "Windows "+n+"   "+ex.Message+"  "+note;
    }
    void UI(Action a){try{if(!IsDisposed&&IsHandleCreated)BeginInvoke(a);}catch(InvalidOperationException){if(!Disposing&&!IsDisposed)throw;}}
    void Start(Mode m){
        if(busy||Selected==null)return;
        bool write=Engine.IsFormat(m)||m==Mode.Rebuild;
        Unit u=Selected;Info expected=info;
        if(write){
            if(expected==null || (Engine.IsFormat(m)?!expected.CanFormat:!expected.CanBuild))return;
            if(!Confirm(u,m))return;
        }
        busy=true;cancel=false;duration.Text="用时 00:00";elapsed.Restart();ticks.Start();grid.ResetMap();bar.Value=0;counts.Text="等待软驱响应";
        if(m==Mode.Inspect)ShowInfo(null);
        UpdateButtons();
        runLabel.Text="正在检查 "+u.Letter;
        Report(write?"写入期间请勿换盘、拔线或断电。":m==Mode.Scan?"只读扫描中，不会修改文件。":"正在读取设备信息…",write);
        Thread worker=new Thread(delegate(){
            Info probed=null;string result="";bool warn=false;bool wholeDone=false;
            try {
                Action<string> log=delegate(string msg){UI(delegate{
                    Log(msg);
                    if(msg.Contains("尝试取消")||msg.Contains("等待驱动退出")){stop.Enabled=false;status.ForeColor=red;status.Text=msg;}
                });};
                using(IoWatch watch=new IoWatch(delegate{return cancel;},log))
                using(Device disk=new Device(u,m,watch,log)){
                    if(m==Mode.Format)log("逐条请求间隔 500 毫秒。仅计数查询遇到 Windows 121 时最多重试两次。");
                    if(write){disk.Prepare(expected);log(u.Letter+"  已锁定 "+u.Path+"   介质计数 "+expected.CounterStatus);}
                    else {
                        probed=disk.Inspect();
                        log(u.Letter+"  "+u.Path+"   "+probed.Detail());
                        if(m==Mode.Scan&& (probed.Absent||probed.Conflict||(!probed.Support&&!probed.Current)))throw new InvalidOperationException("介质状态改变，请重新检测。");
                    }
                    if(m==Mode.Inspect){
                        warn=probed.Absent||probed.Conflict||!probed.CanFormat;
                        result=probed.Absent?"请插入 1.44 MB 软盘后刷新。":probed.Conflict?"当前介质规格不匹配，写入已禁用。":
                            !probed.Support&&!probed.Current?"驱动未报告 1.44 MB 规格，已禁用操作。可换一台软驱测试。":
                            probed.WriteError==19?"写保护已开启，可进行只读扫描。":
                            !probed.Change.HasValue?"驱动未提供介质计数。已禁用写入，仍可尝试只读扫描。":
                            !probed.CanFormat?"无法确认可写状态，已禁用写入。请查看日志。":
                            !probed.Current?"软驱支持 1.44 MB，当前介质未识别。请核实盘片标识后再操作。":"建议先只读扫描。每次换盘后请点「刷新检测」。";
                    }else{
                        try {result=Engine.Run(disk,m,delegate(int t,State s,string p){UI(delegate{Progress(t,s,p);});},log,delegate{return cancel;});} finally {wholeDone=disk.WholeDone;}
                        warn=result.Contains("失败");
                    }
                }
            }catch(TimeoutException ex){result=ex.Message;warn=true;probed=null;}
             catch(OperationCanceledException){probed=null;result=write?"操作已停止，软盘可能未初始化完成。":"已停止扫描。";warn=true;}
             catch(Exception ex){result=Error(ex);warn=true;if(ex is Win32Exception&&((Win32Exception)ex).NativeErrorCode==121)probed=null;}
            UI(delegate{
                elapsed.Stop();ticks.Stop();duration.Text="用时 "+elapsed.Elapsed.ToString(@"mm\:ss");
                busy=false;cancel=false;bar.Style=ProgressBarStyle.Blocks;
                if(write) {ShowInfo(null);Log("写入流程已结束。重新插盘并刷新检测后才能开始下一次操作。");}
                else ShowInfo(probed);
                runLabel.Text=warn?"请查看日志":m==Mode.Inspect?"检测完成":"完成";
                if(warn&&counts.Text=="等待软驱响应")counts.Text="操作未完成，灰色区域未经验证。";
                if(m==Mode.Inspect)counts.Text="每个色块代表一条磁道，共 18 个扇区。";
                if(warn&&counts.Text=="驱动正在处理整盘请求，进度未知。")counts.Text="整盘请求未成功完成，未通过校验。";
                if(warn&&wholeDone)Log("整盘请求已返回。请先重新插盘、刷新、只读扫描。全盘可读时再考虑重建 FAT12。");
                Log("本次用时 "+elapsed.Elapsed.ToString(@"mm\:ss"));Report(result,warn);UpdateButtons();
            });
        });
        worker.IsBackground=true;worker.Start();
    }
#if TEST
    public void CheckUI() {
        if(whole.Enabled||format.Enabled||build.Enabled||scan.Enabled)throw new Exception("initial state");
        Preview(1);
        if(!whole.Enabled||!format.Enabled||!build.Enabled||!scan.Enabled)throw new Exception("eligible disk");
        ShowInfo(new Info{Change=0,WriteError=19,Current=true});UpdateButtons();
        if(whole.Enabled||format.Enabled||build.Enabled||!scan.Enabled)throw new Exception("protection");
        ShowInfo(new Info{Change=0,Current=true});UpdateButtons();
        for(int step=0;step<2;step++){
            int k=step;
            BeginInvoke((Action)delegate{
                Form dlg=Application.OpenForms[Application.OpenForms.Count-1];
                TextBox text=null;Button ok=null;
                foreach(Control c in dlg.Controls){if(c is TextBox)text=(TextBox)c;if(c.Text=="确认清空")ok=(Button)c;}
                if(ok.Enabled)throw new Exception("initial");
                text.Text="ERASE B:";if(ok.Enabled)throw new Exception("wrong letter");
                if(k==0){dlg.Close();return;}
                text.Text="ERASE A:";if(!ok.Enabled)throw new Exception("right letter");
                ok.PerformClick();
            });
            if(Confirm(Selected,Mode.Whole)!=(k==1))throw new Exception("dialog result");
        }
        Console.WriteLine("UI gates and typed confirmation PASS");
    }
    public void Preview(int state) {
        if(state==0){Report("请连接软驱再点「刷新检测」。只识别 Windows 的 Floppy 设备，普通 U 盘不会列出。",true);return;}
        drives.Items.Add(new Unit{Letter="A:",Path=@"\Device\Floppy0"});drives.SelectedIndex=0;
        ShowInfo(new Info{Change=0,Model="USB  Floppy Drive",Current=true,Support=true});
        output.Clear();Log("A:   模拟软驱   规格 1.44 MB   写保护 未开启");UpdateButtons();
        for(int i=0;i<160;i++)Progress(i,i==0||i==37?State.Error:State.Read,"只读扫描");
        runLabel.Text="请查看日志";Report("读取失败 2 条，成功 158 条。",true);
    }
#endif
    [STAThread] static void Main(){
        Device.SetErrorMode(1|0x8000);
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)){
            MessageBox.Show("需要管理员权限来访问软驱。请右键选择「以管理员身份运行」。","FloppyLab");return;
        }
        Application.Run(new MainForm());
    }
 }
}
