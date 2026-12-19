using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using KnxGroupMonitor;

internal static class RegressionTest
{
    static T Get<T>(RegressionWindow w,string name){
        return (T)typeof(RegressionWindow).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(w);
    }
    static void Check(bool ok,string issue){if(!ok)throw new InvalidDataException(issue);}
    static void Complete(RegressionWindow w){
        DateTime end=DateTime.UtcNow.AddSeconds(35);
        while(Get<bool>(w,"busy") && DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(20);}
        Application.DoEvents();
        Check(!Get<bool>(w,"busy"),"queue did not finish");
        Check(Get<string>(w,"latest")!=null,Get<TextBox>(w,"details").Text);
    }
    [STAThread]
    public static int Main(string[] args){
        try{
            Application.EnableVisualStyles();
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            Control.CheckForIllegalCrossThreadCalls=true;
            using(var w=new RegressionWindow(args[0])){
                w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Location=new Point(-5000,-5000);
                w.Show();Application.DoEvents();Complete(w);
                var grid=Get<DataGridView>(w,"grid");var details=Get<TextBox>(w,"details");
                Check(grid.Rows.Count==5 && (string)grid[5,0].Value=="失败" && (string)grid[4,0].Value=="通过","actual comparison");
                Check(details.Text.Contains("28/82") && details.Text.Contains("30083") && details.Text.Contains("30026"),"current and prior");
                Check(Get<Button>(w,"retry").Enabled && Get<Button>(w,"report").Enabled,"enabled actions");
                string original=Get<string>(w,"latest");
                if(args.Length>1)using(var b=new Bitmap(w.Width,w.Height)){
                    w.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));b.Save(args[1],System.Drawing.Imaging.ImageFormat.Png);
                }
                grid.CurrentCell=grid.Rows[2].Cells[0];Application.DoEvents();
                Check(details.Text.Contains("相同记录") && details.Text.Contains("1000"),"show archived switch");
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                Get<Button>(w,"retry").PerformClick();Complete(w);
                Check(grid.Rows.Count==1 && (string)grid[1,0].Value=="PIR-30s" &&
                    Get<Label>(w,"status").Text.Contains("未执行 4"),"retry filter");
                Check(original!=Get<string>(w,"latest") && File.Exists(Path.Combine(original,"report.html")),"previous results preserved");
                Get<Button>(w,"clear").PerformClick();
                Check(grid.Rows.Count==0 && !Get<Button>(w,"retry").Enabled,"old results cleared");
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                Get<Button>(w,"run").PerformClick();Complete(w);
                Check(grid.Rows.Count==5 && (string)grid[4,0].Value=="未对比","unpaired replay");
                Console.WriteLine("PASS comparison, timeline, failed-only, skipped, previous report, unpaired replay");
                w.Close();
            }
            return 0;
        }catch(Exception ex){Console.WriteLine(ex);return 1;}
    }
}
