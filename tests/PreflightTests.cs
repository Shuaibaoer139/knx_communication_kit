using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using KnxGroupMonitor;

internal class PreflightTests
{
    const string Root = "<KNX xmlns='http://knx.org/xml/project/20'>";
    const string App = "<ApplicationProgram Id='M-0337_A-0081-00-0000' MaskVersion='MV-07B0'><Parameter/><ComObject/><LoadProcedure/></ApplicationProgram>";
    static int checks;
    static void Assert(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        checks++;
    }

    static void Entry(ZipArchive z, string path, string xml)
    {
        using (StreamWriter w = new StreamWriter(z.CreateEntry(path).Open()))
            w.Write(Root + xml + "</KNX>");
    }

    static void Offline(string dir)
    {
        string path = Path.Combine(dir, "sample.knxproj");
        using (FileStream s = File.Create(path))
        using (ZipArchive z = new ZipArchive(s, ZipArchiveMode.Create))
        {
            Entry(z, "M-0337/M-0337_A-1.xml", App.Replace("<LoadProcedure/>",
                "<LoadProcedure MergeId='4'><LdCtrlWriteRelMem Size='1064'/></LoadProcedure>"));
            Entry(z, "M-0337/M-0337_A-2.xml", App.Replace("0081","0082"));
            Entry(z, "P-0001/0.xml", "<DeviceInstance/><DeviceInstance Address='2'/><GroupAddress/><ComObjectInstanceRef Links='G1'/>");
        }
        PackageSummary p = PackageSummary.Read(path);
        Assert(p.Applications.Count == 2 && p.Applications[1].Objects == 1, "multiple definitions");
        Assert(p.Applications[0].Parameters == 1 && p.Applications[0].Procedures == 1, "summary");
        Assert(p.Report(null,null).Contains("4  LdCtrlWriteRelMem  Size=1064") && p.Applications[1].Steps.Count == 0, "load steps");
        Assert(p.HasTopology && p.Devices == 2 && p.Unassigned == 1 && p.LinkedObjects == 1 && p.Addresses == 1, "instances");
        Assert(p.Report("07B0", "0337").Contains("掩码 相符    厂商 相符"), "match");
        Assert(p.Report("0010", "?").Contains("不符") && p.Report("0010", "?").Contains("厂商 未知"), "unknown");
        path = Path.Combine(dir, "sample.knxprod");
        using (FileStream s = File.Create(path))
        using (ZipArchive z = new ZipArchive(s, ZipArchiveMode.Create))
            Entry(z, "M-0337/Hardware.xml", "<Hardware2Program/>");
        p = PackageSummary.Read(path);
        Assert(p.HardwareLinks == 1 && p.Report(null,null).Contains("缺少应用"), "metadata only");
        path = Path.Combine(dir, "sample.mtxml");
        File.WriteAllText(path, Root + App + "</KNX>");
        Assert(PackageSummary.Read(path).Applications.Count == 1, "MTXML");
        File.WriteAllText(path, "<!DOCTYPE KNX>" + Root + "</KNX>");
        try { PackageSummary.Read(path); throw new Exception("DTD allowed"); }
        catch (XmlException) { checks++; }
        foreach (string bad in new string[] {"1.0.65","16.0.1","1.16.1","1.1.256","1/1/1","01.1.1","1.1.1|WRITE"})
            Assert(!MainForm.IsRemoteAddress(bad,"1.0.65"), bad);
        Assert(MainForm.IsRemoteAddress("15.15.255","1.0.65"), "address range");
        DeviceDetails info = new DeviceDetails(("INFO|id|1.1.1|07B0|0337|0|deviceVersion=0337000102"
            + "|application2=01,0337008100,01,1000|order=30303030303030303430|apdu=0037|address3=03,?").Split('|'));
        Assert(info.Match("M-0337_A-0081-00-5D55") == "相符", "app match");
        Assert(info.Match("M-0337_A-0081-01-5D55").Contains("不符"), "app differs");
        Assert(info.Report().Contains("0000000040") && info.Report().Contains("55 字节"), "order/APDU");
        Assert(info.Report().Contains("加载错误") && info.Report().Contains("运行中"), "state");
        DeviceDetails none = new DeviceDetails("INFO|id|1.1.1|07B0|0337|0|deviceVersion=0337008100|partial=1".Split('|'));
        Assert(none.Match("M-0337_A-0081-00-5D55") == "未知" && none.Report().Contains("时限"), "no app");
        DeviceDetails many = new DeviceDetails("INFO|id|1.1.1|07B0|0337|0|application1=01,0337008100,01,?|application2=00,?,00,?".Split('|'));
        Assert(many.Match("M-0337_A-0081-00-5D55") == "未知", "ambiguous app");
        string pir = "INFO|id|1.1.1|07B0|0337|0|serial=FFFFFFFFFFFF|application4=01,0337008100,01,?|appDataPtr4=";
        DeviceDetails current = new DeviceDetails((pir + "12345678").Split('|'));
        Assert(current.Report().Contains("应用数据指针 (PID 7)    0x12345678"), "application data pointer");
        Assert(current.Report().Contains("全 FF") && !current.Report().Contains("设备对象 PID 13"), "device labels");
        Assert(current.Match("M-0337_A-0081-00-5D55") == "相符", "PIR version");
        Assert(new DeviceDetails((pir + "?").Split('|')).Report().Contains("(PID 7)    未读到"), "short pointer");
        string sample = pir + "00002298|sample=PIR|ga=0002,00010609|links=0002,000200F700010003|objects=0114,4F00|params=050A11F2FFF0FFFFFFFFFFFF";
        string preview = new DeviceDetails(sample.Split('|')).SampleReport();
        Assert(preview.Contains("0/6/9    →    CO 247") && preview.Contains("0/0/1    →    CO 3"), "association");
        Assert(preview.Contains("05 0A 11 F2") && preview.Contains("4F 00"), "raw bytes");
        string real = new DeviceDetails((pir + "00002298|sample=PIR|ga=0000|links=0000|objects=0114,000000004B0800004B080000|params=050001F0FFF0FFFFFFFFFFFF").Split('|')).SampleReport();
        Assert(real.Contains("有效条目数均为 0") && !real.Contains("→"), "empty PIR tables");
        Assert(real.Contains("5 秒") && real.Contains("报文周期       停用"), "PIR cycle");
        Assert(real.Contains("请求读取状态    启用") && real.Contains("夜间模式功能              关闭"), "PIR MSB nibbles");
        // Same PIR after ETS changed P-1/P-2 and linked its operation object.
        string configured = new DeviceDetails((pir + "00002298|sample=PIR|ga=0001,0001|links=0001,00010001"
            + "|objects=0114,4F0000004B0800004B080000|params=0A1E01F0FFF0FFFFFFFFFFFF").Split('|')).SampleReport();
        Assert(configured.Contains("10 秒") && configured.Contains("30 秒"), "PIR configured timers");
        Assert(configured.Contains("0/0/1    →    CO 1") && !configured.Contains("有效条目数均为 0"), "PIR operation binding");
        Assert(configured.Contains("CO 1    4F 00") && configured.Contains("276 条"), "PIR configured CO 1");
        Assert(new DeviceDetails(sample.Replace("00010609","?").Split('|')).SampleReport().Contains("地址未采样"), "partial");
        Assert(new DeviceDetails(sample.Replace("000200F7","000300F7").Split('|')).SampleReport().Contains("索引异常"), "bad link");
        Assert(new DeviceDetails(sample.Replace("0002,00010609","FFFF,RANGE").Split('|')).SampleReport().Contains("表头数量异常"), "count");
    }

    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    static void Simulate(string scenario)
    {
        string exe = Assembly.GetExecutingAssembly().Location;
        using (MainForm main = new MainForm(exe, scenario, "fake", "1.0.65", "",
            new Dictionary<string,string> { { "1.1.1", "Test" } }))
        using (PreflightForm view = new PreflightForm("1.1.1", delegate {}))
        {
            IntPtr handle = main.Handle;
            typeof(MainForm).GetField("preflight", Private).SetValue(main, view);
            if (scenario == "sample")
                ((CheckBox)typeof(PreflightForm).GetField("sampling", Private).GetValue(view)).Checked = true;
            if (scenario == "detail")
                ((CheckBox)typeof(PreflightForm).GetField("detailed", Private).GetValue(view)).Checked = true;
            typeof(MainForm).GetMethod("BeginInspection", Private).Invoke(main, null);
            Button read = (Button)typeof(PreflightForm).GetField("read", Private).GetValue(view);
            Assert(!read.Enabled, "reading");
            Stopwatch watch = Stopwatch.StartNew();
            while (!read.Enabled && watch.ElapsedMilliseconds < 7000) { Application.DoEvents(); Thread.Sleep(10); }
            string result = ((Label)typeof(PreflightForm).GetField("device", Private).GetValue(view)).Text;
            Assert(read.Enabled && result.Contains(scenario == "error" ? "mock-timeout" : "DD0 07B0"), result);
            if (scenario == "sample")
            {
                TabControl tabs = (TabControl)typeof(PreflightForm).GetField("tabs", Private).GetValue(view);
                Assert(tabs.SelectedIndex == 2 && tabs.TabPages[2].Controls[0].Text.Contains("0/6/9"), "sample tab");
            }
            if (scenario == "detail")
            {
                string online = ((TextBox)typeof(PreflightForm).GetField("online", Private).GetValue(view)).Text;
                Assert(online.Contains("M-0337_A-0081-00") && online.Contains("运行中"), online);
            }
            Assert(typeof(MainForm).GetField("monitorProcess", Private).GetValue(main) == null, "auto stop");
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length > 0 && args[0] == "-cp")
        {
            Console.WriteLine("READY|fake|1.0.65");
            string[] fields = Console.ReadLine().Split('|');
            bool detailed = args[1] == "detail" || args[1] == "sample";
            if (fields.Length != (detailed ? 4 : 3) || fields[0] != "INFO" || fields[2] != "1.1.1") return 2;
            if (detailed && fields[3] != args[1].ToUpperInvariant()) return 3;
            Console.WriteLine("INFO|stale|1.1.1|0000|0000|0");
            Console.WriteLine(args[1] == "sample" ? "INFO|" + fields[1] + "|1.1.1|07B0|0337|1|sample=PIR|ga=0001,0609" :
                detailed ? "INFO|" + fields[1] + "|1.1.1|07B0|0337|1|application4=01,0337008100,01,?" :
                args[1] == "ok" ? "INFO|" + fields[1] + "|1.1.1|07B0|0337|1" :
                "INFO-ERROR|" + fields[1] + "|mock-timeout");
            Console.ReadLine();
            return 0;
        }
        if (args.Length == 1 && args[0] == "--sample")
        {
            Console.WriteLine(new DeviceDetails(Console.ReadLine().Split('|')).SampleReport());
            return 0;
        }
        if (args.Length > 0)
        {
            foreach (string path in args)
                Console.WriteLine(Path.GetFileName(path) + "\r\n" + PackageSummary.Read(path).Report(null,null));
            return 0;
        }
        Offline(AppDomain.CurrentDomain.BaseDirectory);
        Simulate("ok");
        Simulate("detail");
        Simulate("sample");
        Simulate("error");
        Console.WriteLine("PREFLIGHT=PASS (" + checks + " checks, offline)");
        return 0;
    }
}
