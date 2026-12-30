using System;
using System.IO;
using System.Text;
using System.ComponentModel;
using System.Threading;
using System.Text.RegularExpressions;

namespace FloppyLab {
 internal enum Mode { Inspect, Scan, Format, Rebuild, Whole }
 internal enum State { Blank, Busy, Read, Error, Formatted, Written, Verified }
 internal interface IMedia {
    void FormatTrack(int track);
    void FormatWhole();
    void Read(int track, byte[] data);
    void Write(int track, byte[] data);
    void Sync();
 }
 internal static class Engine {
    public const int Tracks=160, TrackSize=18*512, Bytes=Tracks*TrackSize;
    public static bool Target(string letter, string path) {
        return letter!=null && Regex.IsMatch(letter,@"\A[ABDE-Z]:\z") && path!=null &&
          Regex.IsMatch(path,@"\A\\Device\\Floppy[0-9]+\z", RegexOptions.IgnoreCase);
    }
    public static bool Geometry(byte[] data,int offset) {
        return data!=null && offset>=0 && data.Length-offset>=24 &&
          BitConverter.ToInt64(data,offset)==80 && BitConverter.ToInt32(data,offset+8)==2 &&
          BitConverter.ToInt32(data,offset+12)==2 && BitConverter.ToInt32(data,offset+16)==18 &&
          BitConverter.ToInt32(data,offset+20)==512;
    }
    public static bool IsFormat(Mode m){return m==Mode.Format||m==Mode.Whole;}
    public static byte[] WholeArgs(){
        var b=new byte[20];
        int[] values={2,0,79,0,1};
        Buffer.BlockCopy(values,0,b,0,b.Length);
        return b;
    }
    public static byte[] FormatArgs(int track) {
        if(track<0||track>=Tracks) throw new ArgumentOutOfRangeException();
        var b=new byte[20];
        int[] values={2,track/2,track/2,track%2,track%2};
        Buffer.BlockCopy(values,0,b,0,b.Length);
        return b;
    }
    static void Str(byte[] b,int pos,string s) { Encoding.ASCII.GetBytes(s,0,s.Length,b,pos); }
    public static byte[] Fat12() {
        // 2880 x 512 bytes, 2 x 9 FAT sectors, 224 root entries, first data sector 33.
        byte[] b=new byte[Bytes];
        b[0]=0xeb;b[1]=0x3c;b[2]=0x90;Str(b,3,"MSDOS5.0");
        b[12]=2;b[13]=1;b[14]=1;b[16]=2;b[17]=224;b[19]=0x40;b[20]=11;
        b[21]=0xf0;b[22]=9;b[24]=18;b[26]=2;b[38]=0x29;
        Buffer.BlockCopy(Guid.NewGuid().ToByteArray(),0,b,39,4);
        Str(b,43,"NO NAME    ");Str(b,54,"FAT12   ");
        b[62]=0xcd;b[63]=0x18;b[64]=0xeb;b[65]=0xfe;b[510]=0x55;b[511]=0xaa;
        foreach(int j in new int[]{512,5120}) {b[j]=0xf0;b[j+1]=b[j+2]=0xff;}
        return b;
    }
    public static bool IsIO(int e) { return e==23||e==27||e==30||e==1117||e==1122||e==1127; }
    public static string Track(int t) {return "柱面 "+(t/2).ToString("00")+" · 磁头 "+(t%2);}
    public static string Run(IMedia d,Mode m,Action<int,State,string> update,Action<string> log,Func<bool> stop) {
        int t=-1,errors=0,run=0;string stage="";
        byte[] buf=new byte[TrackSize];
        try {
            if(m==Mode.Scan) {
                stage="只读扫描";
                for(t=0;t<Tracks;t++) {
                    if(stop())throw new OperationCanceledException();
                    update(t,State.Busy,stage);
                    try {d.Read(t,buf);}
                    catch(Win32Exception ex) {
                        if(!IsIO(ex.NativeErrorCode))throw;
                        errors++;run++;
                        log(Track(t)+"   "+ex.Message+" ("+ex.NativeErrorCode+")");
                        update(t,State.Error,stage);
                        if(run==4)return "连续 4 条磁道读取失败，已停止。未扫描的区域状态未知。";
                        continue;
                    }
                    run=0;update(t,State.Read,stage);
                }
                return errors==0?"160 条磁道均可读。未测试写入。":"读取失败 "+errors+" 条，成功 "+(Tracks-errors)+" 条。";
            }
            if(!IsFormat(m)&&m!=Mode.Rebuild)throw new InvalidOperationException();
            if(m==Mode.Whole){
                stage="整盘格式化";
                if(stop())throw new OperationCanceledException();
                update(-1,State.Busy,stage);
                log("向驱动提交一次整盘请求（柱面 00–79，磁头 0–1）。返回前无法显示单条进度。");
                d.FormatWhole();
                update(-1,State.Formatted,stage);
                log("整盘格式化请求已成功返回。尚未写入 FAT12 或回读验证。");
                if(stop())throw new OperationCanceledException();
            }
            if(m==Mode.Format) {
                stage="逐磁道格式化";
                for(t=0;t<Tracks;t++) {
                    if(stop())throw new OperationCanceledException();
                    update(t,State.Busy,stage);
                    d.FormatTrack(t);
                    update(t,State.Formatted,stage);
                }
                log("格式化请求已全部完成。准备写入空白 FAT12 文件系统。");
            }
            byte[] image=Fat12();
            stage="写入 FAT12";
            // Write the boot track last so a partially initialized disk is less likely to mount.
            for(t=Tracks-1;t>=0;t--) {
                if(stop())throw new OperationCanceledException();
                update(t,State.Busy,stage);
                Buffer.BlockCopy(image,t*TrackSize,buf,0,TrackSize);
                d.Write(t,buf);update(t,State.Written,stage);
            }
            t=-1; stage="刷新写入";d.Sync();
            log("已写入 1,474,560 字节，开始全盘回读比对。");
            stage="回读校验";
            for(t=0;t<Tracks;t++) {
                if(stop())throw new OperationCanceledException();
                update(t,State.Busy,stage);
                d.Read(t,buf);
                for(int i=0;i<TrackSize;i++) if(buf[i]!=image[t*TrackSize+i])
                    throw new IOException("第 "+(1+i/512)+" 扇区与写入内容不符。");
                update(t,State.Verified,stage);
            }
            return "全盘回读校验通过。请退出软盘后重新插入，测试小文件。";
        } catch(OperationCanceledException) {throw;}
        catch(Exception e) {
            string where=stage;
            if(t>=0&&t<Tracks) {
                where+=" · "+Track(t);
                if(e is IOException || (e is Win32Exception&&IsIO(((Win32Exception)e).NativeErrorCode))) update(t,State.Error,stage);
                else update(t,State.Blank,stage);
            }
            log(where+" 未完成。");
            throw;
        }
    }
 }
}
