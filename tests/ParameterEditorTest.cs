using System;
using System.IO;
using System.Text;
using KnxGroupMonitor;
using System.Windows.Forms;
using System.Drawing;
using System.Reflection;

internal static class ParameterEditorTest
{
    static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    [STAThread]
    static int Main(string[] args)
    {
        try { return Run(args); }
        catch (Exception e)
        {
            Console.WriteLine(e.GetType().Name + " " + e.Message);
            Console.WriteLine(e.StackTrace);
            return 2;
        }
    }
    static int Run(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args[0] == "-cp")
        {
            if (args[2] != "PirCycleTrial" || args[3] != "read") return 3;
            Console.WriteLine("TS BEFORE 1.1.1|params=0A0F01F0FFF0FFFFFFFFFFFF");
            Console.WriteLine("TS CURRENT 15");
            return 0;
        }
        ApplicationSummary app = PackageSummary.Read(args[0]).Applications[0];
        ParameterDefinition p = app.Catalog.Entries.Find(e => e.Key == "P-2");
        Check(app.Catalog.Entries.Count == 1148 && app.Parameters == 1148, "PIR 1148 definitions");
        Check(app.Catalog.CanEdit(app) && p != null && app.Catalog.Width(p) == "8", "P-2 verified layout");
        Check(p.Label.Contains("运行状态"), "Chinese translation");
        Check(p.Default == "0" && app.Catalog.Online(p, null) == "—", "no default as live value");
        p.Offset = "2";
        Check(!app.Catalog.CanEdit(app), "reject changed layout");
        p.Offset = "1";
        app.Id = "M-0337_A-0081-01-5D55";
        Check(!app.Catalog.CanEdit(app), "reject other version");
        app.Id = "M-0337_A-0081-00-5D55";
        DynamicCases(app);
        CodecCases(app);
        CycleSession c = new CycleSession("", "");
        c.Accept("TS BEFORE 1.1.1|params=0A0F01F0FFF0FFFFFFFFFFFF", Console.WriteLine);
        Check(app.Catalog.Online(p, c.Sample) == "15 s", "decode 15");
        c.Accept("TS AFTER 1.1.1|params=0A1E01F0FFF0FFFFFFFFFFFF", Console.WriteLine);
        Check(app.Catalog.Online(p, c.Sample) == "30 s", "decode 30");
        Check(CycleSession.Mode(30,15) == "apply15" && CycleSession.Mode(15,30) == "restore30", "write modes");
        Check(CycleSession.Mode(15,15) == "observe" && CycleSession.Mode(0,0) == "read", "read only modes");
        try { CycleSession.Mode(0,30); return 1; } catch(InvalidOperationException) {}
        try { CycleSession.Mode(15,10); return 1; } catch(InvalidOperationException) {}
        Console.WriteLine("PASS reject missing baseline and unsupported target");
        Application.EnableVisualStyles();
        string exe = Assembly.GetExecutingAssembly().Location;
        using (var window = new ParameterEditor(exe, "fake", "1.1.1", "1.0.65", "auto", args[0]))
        {
            window.ReadOnOpen = true;
            Field<Button>(window,"toggleView").CreateControl();
            typeof(ParameterEditor).GetMethod("ShowAdvanced",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(window,new object[]{true});
            window.ShowInTaskbar = false;
            window.StartPosition = FormStartPosition.Manual;
            window.Location = new Point(-6000, -6000);
            window.Show();
            Application.DoEvents();
            var timeout = DateTime.UtcNow.AddSeconds(12);
            while (Field<bool>(window, "busy") && DateTime.UtcNow < timeout)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(15);
            }
            var grid = Field<DataGridView>(window,"grid");
            Check(grid.Rows.Count == 52 && grid.ReadOnly, "visible PIR parameters");
            Check((string)grid.Rows[1].Cells[3].Value == "15 s", "device value");
            Check(Field<FieldItem>(window,"field").Definition.Key=="P-2", "details match selected row");
            Check(Field<Button>(window,"run").Text == "仅验证上报周期", "no-op verify");
            if (args.Length > 1)
            {
                using (Bitmap image = new Bitmap(window.Width, window.Height))
                {
                    window.DrawToBitmap(image, new Rectangle(0,0,window.Width,window.Height));
                    image.Save(args[1],System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            var tree=Field<TreeView>(window,"pages");
            var tabs=Field<TabControl>(window,"panels");
            var model=Field<ComboBox>(window,"apps").SelectedItem as ApplicationSummary;
            Check(model.Model.Pages.FindAll(v=>v.Visible).Count==14 && model.Model.Unsupported==0, "14 active pages");
            tree.SelectedNode=tree.Nodes["raw"];
            Check(grid.Rows.Count==1148,"raw catalog");
            tree.SelectedNode=tree.Nodes["all"];
            foreach (DataGridViewRow row in grid.Rows)
                if ((string)row.Cells[0].Value=="P-7") { grid.CurrentCell=row.Cells[1]; break; }
            var option=Field<ComboBox>(window,"optionValue");
            Check(option.Items.Count==2 && option.SelectedIndex==0, "P-7 checkbox");
            option.SelectedIndex=1;
            Field<Button>(window,"apply").PerformClick();
            Check(model.Model.Draft.Count==1 && model.Model.Pages.Exists(page=>page.Visible && page.Label=="室内温度控制"), "RTC enabled");
            tree.SelectedNode=tree.Nodes["changed"];
            Check(grid.Rows.Count==1 && grid.Rows[0].Cells[0].Value.ToString()=="P-7", "draft items");
            Field<Button>(window,"undo").PerformClick();
            Check(!model.Model.Pages.Exists(page=>page.Visible && page.Label=="室内温度控制"), "RTC hidden after undo");
            model.Model.Unsaved=false;
            tree.SelectedNode=tree.Nodes["all"];
            tabs.SelectedIndex=1;
            Field<ComboBox>(window,"choice").SelectedIndex = 1;
            Check(Field<Label>(window,"diff").Text.Contains("0x0F  →  0x1E"), "diff");
            Field<CheckBox>(window,"liveOnly").Checked = true;
            Check(grid.Rows.Count == 4, "live fields");
            Field<TextBox>(window,"query").Text = "运行状态";
            Check(grid.Rows.Count == 1 && (string)grid.Rows[0].Cells[0].Value == "P-2", "search");
            Field<ComboBox>(window,"apps").SelectedIndex = -1;
            Check(!Field<Button>(window,"run").Enabled && !Field<Button>(window,"read").Enabled, "stale values cleared");
            window.Close();
        }
        return 0;
    }

    static void DynamicCases(ApplicationSummary app)
    {
        DynamicModel model=app.Model;
        byte[] live={10,15,16};
        model.Evaluate(live);
        Func<string,FieldItem> get=key=>model.Fields.Find(f=>f.Visible && f.Definition.Key==key);
        Action<string,string> set=(key,val)=>{model.Set(get(key),val);model.Evaluate(live);};
        Check(get("UP-5")!=null && get("UP-6")==null,"night on");
        set("P-4","0");
        Check(get("UP-5")==null && get("UP-6")!=null,"night off");
        Check(get("P-10").Type.Format("20","K")=="0","enumeration label");
        Check(DynamicModel.Test("1","<=2") && !DynamicModel.Test("1",">=2") &&
            DynamicModel.Test("2",">0") && DynamicModel.Test("3","3"),"choose conditions");
        try {set("P-1","16");throw new Exception("invalid range");} catch(InvalidDataException){}
        try {set("P-7","3");throw new Exception("bad option");} catch(InvalidDataException){}
        Check(model.Draft.Count==1,"invalid edits rejected");
        set("P-8","1"); set("P-9","1");
        Check(get("MD-1_P-2")!=null && get("MD-2_P-1")!=null,"logic and scene modules");
        set("P-347","1");
        var logic=model.Fields.FindAll(f=>f.Visible && f.Definition.Key=="MD-1_P-2");
        Check(logic.Count==2 && logic[0].Id!=logic[1].Id,"independent instances");
        string first=logic[0].Id, second=logic[1].Id;
        model.Set(logic[0],"1"); model.Evaluate(live);
        Check(model.Fields.Exists(f=>f.Id==first && f.Value=="1") &&
            model.Fields.Exists(f=>f.Id==second && f.Value=="0"),"no cross-channel edit");
        set("P-8","0");
        Check(get("MD-1_P-2")==null && model.Draft.ContainsKey(first),"hidden draft retained");
        string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"roundtrip.knxdraft");
        model.Save(path,app.Id);
        int count=model.Draft.Count;
        model.Draft.Clear(); model.Evaluate(live);
        model.Load(path,app.Id); model.Evaluate(live);
        Check(model.Draft.Count==count && model.Draft[first]=="1","draft restore");
        try {model.Load(path,app.Id+"-other");throw new Exception("wrong app accepted");}catch(InvalidDataException){}
        Check(model.Draft.Count==count,"reject other application atomically");
        set("P-8","1");
        Check(model.Fields.Exists(f=>f.Visible && f.Id==first && f.Value=="1"),"reactivate hidden edit");
    }

    static T Field<T>(object obj,string name)
    {
        return (T)obj.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(obj);
    }

    static void CodecCases(ApplicationSummary app)
    {
        var m=app.Model;
        m.Draft.Clear();
        byte[] b=new byte[4096];
        b[0]=10; b[1]=30; b[2]=1; b[16]=0xf0; b[35]=10;
        b[32]=0xff;b[33]=0xfb;
        m.Recalculate(b);
        Func<string,FieldItem> get=k=>m.Fields.Find(f=>f.Visible && f.Definition.Key==k);
        Check(m.VerifiedSource && get("P-4").Live=="0" && get("P-7").Live=="0","verified layout and MSB");
        Check(get("P-22").Live=="-5","signed field");
        Check(get("UP-6").Location.Offset==3 && get("UP-6").Location.Shift==0,"union reference");
        m.Set(get("P-1"),"11"); m.Set(get("P-2"),"15"); m.Set(get("P-24"),"11");
        m.Recalculate(b);
        var plan=m.Compile();
        Check(plan.Allowed && plan.FieldCount==3 && plan.ByteCount==3 && plan.After[0]==11 &&
            plan.After[1]==15 && plan.After[35]==11 && b[0]==10 && b[35]==10, "multi-field diff preserves input");
        m.Draft.Clear(); m.Recalculate(b);
        m.Set(get("P-7"),"1"); m.Recalculate(b);
        plan=m.Compile();
        Check(!plan.Allowed && plan.After[16]==0xf1,"object-changing plan blocked and adjacent nibble kept");
        m.Draft.Clear(); m.Recalculate(b);
        m.Set(get("P-8"),"1"); m.Recalculate(b);
        Check(m.Fields.Exists(f=>f.Definition.Key=="MD-1_P-2" && f.Location!=null && f.Location.Offset==672)
            && m.Fields.Exists(f=>f.Definition.Key=="MD-1_P-2" && f.Location!=null && f.Location.Offset==720),"module offsets");
        m.Draft.Clear();
        foreach (var test in new [] { "1,1","4,12","8,220","16,33245","24,130000","32,3147483648","16,-320","8,-53" })
        {
            var pair=test.Split(',');
            var location=new ParameterLocation {Width=int.Parse(pair[0]),Offset=1,Bit=0,Signed=pair[1][0]=='-'};
            byte[] value={0xa5,0,0,0,0,0x5a};
            location.Encode(value,pair[1]);
            Check(location.Decode(value)==pair[1] && value[0]==0xa5 && value[5]==0x5a,"roundtrip "+test);
        }
        var fp=new ParameterLocation {Width=16,Float=true};
        foreach (string val in new []{"-50","0","100","21.5"}) {
            fp.Encode(b,val);
            Check(fp.Decode(b)==val,"DPT9 "+val);
        }
    }
}
