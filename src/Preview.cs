#if TEST
using System;
using System.Drawing;
using System.Windows.Forms;
namespace FloppyLab {
 class PreviewTest{
    [STAThread]static void Main(){
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using(MainForm f=new MainForm()){
          f.Show();Application.DoEvents();
          for(int i=0;i<2;i++){
            f.Preview(i);Application.DoEvents();f.Refresh();Application.DoEvents();
            using(Bitmap b=new Bitmap(f.ClientSize.Width,f.ClientSize.Height)){
               using(Graphics g=Graphics.FromImage(b))g.CopyFromScreen(f.PointToScreen(Point.Empty),Point.Empty,b.Size);
               b.Save("/tmp/ui"+i+".png");
            }
          }
          f.Close();
          using(MainForm test=new MainForm()){test.Show();Application.DoEvents();test.CheckUI();test.Close();}
        }
    }
 }
}
#endif
