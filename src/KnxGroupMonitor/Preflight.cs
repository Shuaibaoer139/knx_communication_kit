using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Xml;

namespace KnxGroupMonitor
{
    internal sealed class ApplicationSummary
    {
        public string Id, Name, Mask, Style;
        public readonly ParameterCatalog Catalog = new ParameterCatalog();
        public readonly DynamicModel Model = new DynamicModel();
        public string SourceFile;
        internal DemoProduct Demo;
        internal readonly LoadRecipe Recipe = new LoadRecipe();
        public override string ToString() { return Name + "   ·   " + Id; }
        public int Parameters, Objects, Procedures;
        public readonly List<string> Steps = new List<string>();
    }

    // Inventory only. Definitions are not necessarily active in any given instance.
    internal sealed partial class PackageSummary
    {
        public readonly List<ApplicationSummary> Applications = new List<ApplicationSummary>();
        public int HardwareLinks, Devices, Unassigned, Addresses, LinkedObjects;
        public bool Project, HasTopology, NestedProject;
        private const long Limit = 32L * 1024 * 1024;

        public static PackageSummary Read(string file)
        {
            PackageSummary result = new PackageSummary { FilePath=Path.GetFullPath(file) };
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if(ext==".knxwork")return result.LoadWorkspace(file);
            using (FileStream input = File.OpenRead(file))
            {
                if (ext == ".mtxml")
                {
                    if (input.Length > Limit) throw new InvalidDataException("MTXML 超过 32 MiB。");
                    result.ParseAndIdentify(input, false);
                    result.MatchDevices();
                    return result;
                }
                if (ext != ".knxprod" && ext != ".knxproj")
                    throw new InvalidDataException("请选择 KNX 产品包、工程或 MTXML。");
                result.Project = ext == ".knxproj";
                using (ZipArchive zip = new ZipArchive(input, ZipArchiveMode.Read))
                {
                    long remaining = 4 * Limit;
                    if (zip.Entries.Count > 4096) throw new InvalidDataException("归档条目过多。");
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        string path = entry.FullName.Replace('\\', '/').ToUpperInvariant();
                        if (path == "KNX_MASTER.XML")
                        {
                            if (entry.Length>Limit || entry.Length>remaining) throw new InvalidDataException("主数据超出解析限制。");
                            remaining-=entry.Length;
                            using(Stream master=entry.Open()) result.ParseMaster(master);
                            continue;
                        }
                        if (Regex.IsMatch(path, @"^P-[^/]+\.ZIP$")) result.NestedProject = true;
                        bool topology = Regex.IsMatch(path, @"^P-[^/]+/[0-9]+\.XML$");
                        if (!topology && !Regex.IsMatch(path, @"^M-[^/]+/(HARDWARE|CATALOG|M-[^/]+_A-[^/]+)\.XML$"))
                            continue;
                        // Two verified RS485/232 applications are ~63 MiB after extraction.
                        long maximum=Limit;
                        if(!topology && entry.Length>Limit && entry.Length<=2*Limit &&
                            DemoProduct.MatchProject(file)!=null)maximum=2*Limit;
                        if (entry.Length > maximum || entry.Length > remaining)
                            throw new InvalidDataException("待分析 XML 超过限制（单文件 32 MiB，累计 128 MiB）。");
                        remaining -= entry.Length;
                        using (Stream stream = entry.Open()) result.ParseAndIdentify(stream, topology,maximum);
                    }
                }
            }
            result.MatchDevices();
            return result;
        }

        private void ParseAndIdentify(Stream stream, bool topology,long maximum=Limit)
        {
            if (topology) { Parse(stream,true); return; }
            int first=Applications.Count;
            using (var sha=System.Security.Cryptography.SHA256.Create())
            using (var digest=new System.Security.Cryptography.CryptoStream(stream,sha,System.Security.Cryptography.CryptoStreamMode.Read))
            {
                Parse(digest,false,maximum);
                string hash=BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
                for(int i=first;i<Applications.Count;i++) Applications[i].Model.SourceHash=hash;
            }
        }

        private void Parse(Stream stream, bool topology,long maximum=Limit)
        {
            XmlReaderSettings settings = new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                MaxCharactersInDocument = maximum, IgnoreWhitespace = true
            };
            using (XmlReader xml = XmlReader.Create(stream, settings))
            {
                xml.MoveToContent();
                if (xml.LocalName != "KNX" || !xml.NamespaceURI.StartsWith("http://knx.org/xml/project/", StringComparison.Ordinal))
                    throw new InvalidDataException("无法识别 KNX XML 命名空间。");
                string ns = xml.NamespaceURI;
                ProjectPart part=new ProjectPart();
                if (topology) HasTopology = true;
                ApplicationSummary active = null;
                int appDepth = -1;
                int procedureDepth = -1;
                int languageDepth = -1;
                var chinese = new Dictionary<string,string>();
                string translateId = null;
                Dictionary<string, ParameterDefinition> translationTargets = new Dictionary<string, ParameterDefinition>();
                string merge = "";
                while (xml.Read())
                {
                    if (xml.NamespaceURI != ns) continue;
                    if (xml.NodeType == XmlNodeType.EndElement && xml.Depth == languageDepth)
                    {
                        languageDepth = -1;
                        translateId = null;
                    }
                    if (xml.NodeType == XmlNodeType.EndElement && xml.Depth == appDepth) active = null;
                    if (xml.NodeType == XmlNodeType.EndElement && xml.Depth == procedureDepth) procedureDepth = -1;
                    if (xml.NodeType != XmlNodeType.Element) continue;
                    string tag = xml.LocalName;
                    if (tag == "Language" && xml.GetAttribute("Identifier") == "zh-CN" && !xml.IsEmptyElement)
                        languageDepth = xml.Depth;
                    if (languageDepth >= 0)
                    {
                        if (tag == "TranslationElement") translateId = xml.GetAttribute("RefId");
                        if (tag == "Translation" && translateId != null && xml.GetAttribute("AttributeName") == "FunctionText")
                            chinese[translateId+"@function"]=(xml.GetAttribute("Text")??"").Trim();
                        ParameterDefinition translated;
                        if (tag == "Translation" && translateId != null && xml.GetAttribute("AttributeName") == "Text")
                            chinese[translateId] = (xml.GetAttribute("Text") ?? "").Trim();
                        if (tag == "Translation" && translateId != null && xml.GetAttribute("AttributeName") == "Text"
                            && translationTargets.TryGetValue(translateId, out translated))
                            translated.Chinese = (xml.GetAttribute("Text") ?? "").Trim();
                        continue;
                    }
                    if(!topology && (tag=="Product" || tag=="CatalogItem"))CatalogElement(xml);
                    part.Element(xml,topology,this);
                    if (topology)
                    {
                        if (tag == "DeviceInstance")
                        {
                            Devices++;
                            if (String.IsNullOrWhiteSpace(xml.GetAttribute("Address"))) Unassigned++;
                        }
                        if (tag == "GroupAddress") Addresses++;
                        if (tag == "ComObjectInstanceRef" && !String.IsNullOrWhiteSpace(xml.GetAttribute("Links"))) LinkedObjects++;
                        continue;
                    }
                    if (tag == "Hardware2Program") HardwareLinks++;
                    if (tag == "ApplicationProgram")
                    {
                        if (Applications.Count >= 1024) throw new InvalidDataException("应用数量超过预检限制。");
                        active = new ApplicationSummary {
                            Id = xml.GetAttribute("Id") ?? "", Name = xml.GetAttribute("Name") ?? "",
                            Mask = xml.GetAttribute("MaskVersion") ?? "", Style = xml.GetAttribute("LoadProcedureStyle") ?? ""
                        };
                        Applications.Add(active);
                        active.Model.Chinese = chinese;
                        appDepth = xml.Depth;
                        if (xml.IsEmptyElement) active = null;
                    }
                    if (active == null) continue;
                    active.Model.Parse(xml, appDepth);
                    active.Catalog.Element(xml, active.Id, translationTargets);
                    if (tag == "Parameter")
                    {
                        active.Parameters++;
                        active.Model.Define(active.Catalog.Entries[active.Catalog.Entries.Count - 1], xml.GetAttribute("Access"));
                    }
                    if (tag == "ComObject") active.Objects++;
                    if (tag == "LoadProcedure")
                    {
                        active.Procedures++;
                        merge = xml.GetAttribute("MergeId") ?? "—";
                        procedureDepth = xml.IsEmptyElement ? -1 : xml.Depth;
                    }
                    else if (procedureDepth >= 0 && xml.Depth == procedureDepth + 1)
                    {
                        active.Recipe.Add(merge,xml);
                        if(active.Steps.Count>=33)continue;
                        StringBuilder step = new StringBuilder("  " + merge + "  " + tag);
                        foreach (string key in new string[] { "AppliesTo", "LsmIdx", "ObjIdx", "PropId", "Offset", "Size", "Mode", "Fill", "Verify" })
                        {
                            string value = xml.GetAttribute(key);
                            if (value != null) step.AppendFormat("  {0}={1}", key, value);
                        }
                        active.Steps.Add(step.ToString());
                    }
                }
            }
        }

        public string Report(string dd0, string manufacturer)
        {
            StringBuilder text = new StringBuilder();
            text.AppendFormat("应用 {0}    硬件与程序关联 {1}\r\n", Applications.Count, HardwareLinks);
            if (Project)
            {
                if (NestedProject) text.AppendLine("检测到嵌套工程包，尚不支持解析该部分。");
                if (!HasTopology) text.AppendLine("未读取到工程拓扑，无法判断设备配置。");
                else
                {
                    text.AppendFormat("设备 {0}    未分配地址 {1}    组地址 {2}    含 Links 的对象 {3}\r\n", Devices, Unassigned, Addresses, LinkedObjects);
                    if (Unassigned > 0) text.AppendLine("存在未分配个体地址的实例，需先确认实际目标。");
                    if (Addresses == 0) text.AppendLine("未找到工程组地址，不能从该文件恢复组地址配置。");
                }
            }
            if (Applications.Count == 0)
                text.AppendLine("缺少应用定义。请补充对应版本的 ApplicationProgram MTXML 或含应用的工程。");
            if (Applications.Count > 1) text.AppendLine("存在多个应用。此处仅列出候选，未自动选择。");
            foreach (ApplicationSummary a in Applications)
            {
                text.AppendLine().AppendLine(a.Name).AppendLine(a.Id);
                text.AppendFormat("掩码 {0}    加载方式 {1}\r\n", a.Mask, a.Style);
                text.AppendFormat("参数定义 {0}    通信对象定义 {1}    加载过程 {2}\r\n", a.Parameters, a.Objects, a.Procedures);
                if (a.Procedures == 0) text.AppendLine("未找到加载过程，需核对产品定义。");
                if (a.Steps.Count > 0)
                {
                    text.AppendLine("加载定义节选（MergeId / 操作 / 属性，未合并系统流程）");
                    for (int i = 0; i < Math.Min(a.Steps.Count, 32); i++) text.AppendLine(a.Steps[i]);
                    if (a.Steps.Count > 32) text.AppendLine("仅显示前 32 条。");
                }
                if (dd0 != null)
                {
                    text.AppendLine("掩码 " + Compare(a.Mask, "MV-", dd0)
                        + "    厂商 " + Compare(a.Id.Split('_')[0], "M-", manufacturer));
                }
            }
            return text.ToString();
        }

        private static string Compare(string value, string prefix, string actual)
        {
            if (!Regex.IsMatch(value, "^" + prefix + "[0-9a-fA-F]{4}$")
                || !Regex.IsMatch(actual ?? "", "^[0-9a-fA-F]{4}$")) return "未知";
            return String.Equals(value, prefix + actual, StringComparison.OrdinalIgnoreCase) ? "相符" : "不符，请核对目标";
        }
    }

    internal sealed class DeviceDetails
    {
        private readonly Dictionary<string,string> items = new Dictionary<string,string>();
        private readonly List<string> programs = new List<string>();
        private static readonly string[] Loads = { "未加载", "已加载", "加载中", "加载错误", "卸载中", "正在完成加载" };
        private static readonly string[] Runs = { "停止", "运行中", "就绪", "已终止", "启动中", "正在关闭" };

        public DeviceDetails(string[] fields)
        {
            for (int i = 6; i < fields.Length; i++)
            {
                string[] kv = fields[i].Split('=');
                if (kv.Length == 2) items[kv[0]] = kv[1];
            }
            for (int i = 1; i <= 4; i++)
            {
                string[] app = Get("application" + i).Split(',');
                if (app.Length == 4) programs.Add(app[1]);
            }
        }

        private string Get(string key)
        {
            string value;
            return items.TryGetValue(key, out value) && value != "?" ? value : "未读到";
        }

        private static string State(string raw, string[] names)
        {
            byte index;
            if (!Byte.TryParse(raw, System.Globalization.NumberStyles.HexNumber, null, out index)) return "未知";
            return (index < names.Length ? names[index] : "未知") + " (" + raw + ")";
        }

        private static string AppId(string raw)
        {
            if (!Regex.IsMatch(raw, "^[0-9A-F]{10}$")) return null;
            return "M-" + raw.Substring(0,4) + "_A-" + raw.Substring(4,4) + "-" + raw.Substring(8);
        }

        public string Match(string id)
        {
            string key = programs.Count == 1 ? AppId(programs[0]) : null;
            if (key == null || !Regex.IsMatch(id, @"^M-[0-9A-F]{4}_A-[0-9A-F]{4}-[0-9A-F]{2}(-|$)", RegexOptions.IgnoreCase))
                return "未知";
            return id.StartsWith(key, StringComparison.OrdinalIgnoreCase) ? "相符" : "不符，请核对目标";
        }

        public string Report()
        {
            StringBuilder b = new StringBuilder();
            string order = Get("order");
            if (Regex.IsMatch(order, "^[0-9A-F]{20}$"))
            {
                StringBuilder ascii = new StringBuilder();
                for (int i = 0; i < order.Length; i += 2)
                {
                    int ch = Convert.ToInt32(order.Substring(i, 2), 16);
                    if (ch < 32 || ch > 126) break;
                    ascii.Append((char)ch);
                }
                if (ascii.Length > 0) order += "  (" + ascii + ")";
            }
            ushort apdu;
            string size = UInt16.TryParse(Get("apdu"), System.Globalization.NumberStyles.HexNumber, null, out apdu)
                ? apdu + " 字节" : "未读到";
            b.AppendLine("设备对象  ·  出厂信息");
            string serial = Get("serial");
            if (serial == "FFFFFFFFFFFF") serial += "（全 FF，待核实）";
            b.AppendLine("序列号       " + serial + "       硬件类型    " + Get("hardware"));
            b.AppendLine("订货号       " + order);
            b.AppendLine("最大 APDU    " + size
                + (items.ContainsKey("deviceVersion") ? "       设备对象 PID 13    " + Get("deviceVersion") : ""));
            b.AppendLine().AppendLine("应用与表  ·  接口对象索引 1–4");
            if (programs.Count == 0) b.AppendLine("未识别到应用对象，无法判断应用版本和运行状态。");
            if (programs.Count > 1) b.AppendLine("检测到多个应用对象，未自动选择。");
            for (int i = 1; i <= 4; i++)
            {
                string[] a = Get("application" + i).Split(',');
                if (a.Length != 4) continue;
                b.AppendLine("应用对象 " + i + "    " + (AppId(a[1]) ?? "版本未读到"));
                b.AppendLine("加载    " + State(a[0], Loads) + "      运行    " + State(a[2], Runs));
                if (items.ContainsKey("appDataPtr" + i))
                {
                    string ptr = Get("appDataPtr" + i);
                    b.AppendLine("应用数据指针 (PID 7)    " + (Regex.IsMatch(ptr, "^[0-9A-F]{8}$")
                        ? "0x" + ptr + (ptr == "00000000" || ptr == "FFFFFFFF" ? "（待核实）" : "") : "未读到"));
                }
                else b.AppendLine("参数区引用 (PID 51)    " + (a[3] == "?" ? "未知" : "0x" + a[3]));
            }
            string[] keys = { "address", "association", "groupObject" };
            string[] labels = { "组地址表", "关联表", "通信对象表" };
            for (int k = 0; k < keys.Length; k++)
            {
                bool found = false;
                for (int i = 1; i <= 4; i++)
                {
                    string[] t = Get(keys[k] + i).Split(',');
                    if (t.Length != 2) continue;
                    found = true;
                    b.AppendLine(labels[k] + "  #" + i + "    " + State(t[0], Loads)
                        + "      表引用    " + (t[1] == "?" ? "未知" : "0x" + t[1]));
                }
                if (!found) b.AppendLine(labels[k] + "    未识别");
            }
            if (items.ContainsKey("partial")) b.AppendLine("已达到读取时限，仅显示已返回的结果。");
            b.AppendLine().AppendLine(HasSample ? "采样结果见「配置样本」。" : "本次仅读取属性，未读取表内容或参数值。");
            return b.ToString();
        }

        public bool HasSample { get { return items.ContainsKey("sample"); } }

        private sealed class TableSample
        {
            internal int Count = -1;
            internal string Data = "";
            internal string Summary = "表头未读到";
            internal TableSample(string raw, int width, int maximum)
            {
                string[] chunks = raw.Split(',');
                if (!Regex.IsMatch(chunks[0], "^[0-9A-F]{4}$")) return;
                int n = Convert.ToInt32(chunks[0], 16);
                if (n > maximum) { Summary = "表头数量异常 (" + n + ")，未解析"; return; }
                Count = n;
                for (int i = 1; i < chunks.Length; i++)
                {
                    if (!Regex.IsMatch(chunks[i], "^[0-9A-F]+$") || chunks[i].Length % width != 0
                        || Data.Length + chunks[i].Length > n * width) break;
                    Data += chunks[i];
                }
                Summary = "表头 " + n + " 条    已读 " + (Data.Length / width) + " 条";
                if (chunks[chunks.Length - 1] == "?") Summary += "    读取中断";
            }

            internal int Word(int index) { return Convert.ToInt32(Data.Substring(4 * index, 4), 16); }
        }

        private static string GroupAddress(int raw)
        {
            return (raw >> 11) + "/" + ((raw >> 8) & 7) + "/" + (raw & 255);
        }

        private static string EnabledValue(int value)
        {
            return value == 1 ? "启用" : value == 0 ? "关闭" : "未识别 (" + value + ")";
        }

        public string SampleReport()
        {
            if (Get("sample") == "PROFILE") return "未采样。当前仅支持掩码 07B0、厂商 0337、应用 0081-00 的 PIR。";
            if (Get("sample") == "LAYOUT") return "未采样。请核对在线设备的加载状态、对象类型及四个引用地址。";
            if (Get("sample") != "PIR") return "勾选「配置采样」再读取设备信息。";
            TableSample ga = new TableSample(Get("ga"), 4, 700);
            TableSample links = new TableSample(Get("links"), 8, 700);
            TableSample objects = new TableSample(Get("objects"), 4, 276);
            StringBuilder b = new StringBuilder();
            b.AppendLine("PIR  ·  只读样本（按表内顺序，非完整备份）");
            b.AppendLine("组地址表   0x1002    " + ga.Summary);
            b.AppendLine("关联表      0x157C    " + links.Summary);
            b.AppendLine("对象表      0x206E    " + objects.Summary);
            if (ga.Count == 0 && links.Count == 0)
                b.AppendLine("两张表的有效条目数均为 0。若预期有绑定，请核对 ETS 中此设备的组地址关联和下载状态。");
            else if (ga.Count == 0 && links.Count > 0)
                b.AppendLine("组地址表为空但关联表非空，请核对表布局或重新读取。");
            string par = Get("params");
            b.Append("参数区      0x2298    ");
            if (Regex.IsMatch(par, "^[0-9A-F]{24}$"))
            {
                for (int i = 0; i < par.Length; i += 2) b.Append(par.Substring(i, 2)).Append(" ");
                // PIR M-0337_A-0081-00, P-1 to P-4. These are stored settings, not live sensor states.
                int delay = Convert.ToInt32(par.Substring(0, 2), 16);
                int cycle = Convert.ToInt32(par.Substring(2, 2), 16);
                int flags = Convert.ToInt32(par.Substring(4, 2), 16);
                b.AppendLine().AppendLine().AppendLine("参数设置（按 PIR 0081-00 布局解码）");
                b.AppendLine("电压恢复后发送延时    " + (delay <= 15 ? delay + " 秒" : "超出范围"));
                b.AppendLine("运行状态报文周期       " + (cycle == 0 ? "停用" : cycle <= 240 ? cycle + " 秒" : "超出范围"));
                b.AppendLine("重启后请求读取状态    " + EnabledValue(flags & 15));
                b.Append("夜间模式功能              " + EnabledValue(flags >> 4));
            }
            else b.Append("未读到");
            b.AppendLine();
            if (items.ContainsKey("partial")) b.AppendLine("达到时间上限，已保留成功读取的部分。");
            if (links.Data.Length > 0) b.AppendLine().AppendLine("关联序号    组地址索引    组地址    →    通信对象（按 PIR 布局解析）");
            for (int i = 0; i < links.Data.Length / 8; i++)
            {
                int index = links.Word(2 * i), co = links.Word(2 * i + 1);
                string target = index < 1 || (ga.Count >= 0 && index > ga.Count) ? "索引异常"
                    : index > ga.Data.Length / 4 ? "地址未采样" : GroupAddress(ga.Word(index - 1));
                string flag = co < 1 || (objects.Count >= 0 && co > objects.Count) ? "（编号待核实）" : "";
                b.AppendFormat("#{0}           [{1}]         {2}    →    CO {3}{4}\r\n", i + 1, index, target, co, flag);
            }
            if (ga.Data.Length > 0) b.AppendLine().AppendLine("组地址（三级显示）");
            for (int i = 0; i < ga.Data.Length / 4; i++)
                b.AppendFormat("[{0}]  {1}    0x{2:X4}\r\n", i + 1, GroupAddress(ga.Word(i)), ga.Word(i));
            if (objects.Data.Length > 0) b.AppendLine().AppendLine("通信对象描述符（原始字节）");
            for (int i = 0; i < objects.Data.Length / 4; i++)
                b.AppendFormat("CO {0}    {1} {2}\r\n", i + 1, objects.Data.Substring(i * 4, 2), objects.Data.Substring(i * 4 + 2, 2));
            return b.ToString();
        }
    }

    internal sealed class PreflightForm : Form
    {
        private readonly TextBox report = new TextBox();
        private readonly TextBox online = new TextBox();
        private readonly TabControl tabs = new TabControl();
        private readonly CheckBox detailed = new CheckBox();
        private readonly CheckBox sampling = new CheckBox();
        private readonly TextBox sampleReport = new TextBox();
        public bool Sampling { get { return sampling.Checked; } }
        private DeviceDetails details;
        public bool Detailed { get { return detailed.Checked; } }
        private readonly Label file = new Label(), device = new Label();
        private readonly Button read = new Button(), open = new Button();
        private PackageSummary package;
        private string dd0, manufacturer;

        public PreflightForm(string address, Action probe)
        {
            Text = "下载预检 · PIR 配置采样（只读）";
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(790, 580);
            MinimumSize = new Size(600, 390);
            TableLayoutPanel grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 2, RowCount = 4 };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 144));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new int[] { 44, 52, 0, 48 })
                grid.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
            open.Text = "打开产品或工程…";
            open.Click += delegate { ChooseFile(); };
            file.Text = "支持 .knxprod、.knxproj 和 .mtxml，可离线分析";
            file.AutoEllipsis = true;
            read.Text = "读取设备信息";
            read.Click += delegate { probe(); };
            device.Text = "目标 " + address + "    仅在点击读取时访问 KNX 总线";
            foreach (Label label in new Label[] { file, device }) label.TextAlign = ContentAlignment.MiddleLeft;
            Panel deviceRow = new Panel();
            detailed.Text = "详细读取";
            detailed.Dock = DockStyle.Right;
            detailed.Width = 100;
            sampling.Text = "配置采样";
            sampling.Width = 100;
            sampling.Dock = DockStyle.Right;
            sampling.CheckedChanged += delegate { if (Sampling) detailed.Checked = true; };
            detailed.CheckedChanged += delegate { if (!Detailed) sampling.Checked = false; };
            device.Dock = DockStyle.Fill;
            deviceRow.Controls.Add(device);
            deviceRow.Controls.Add(sampling);
            deviceRow.Controls.Add(detailed);
            foreach (Control c in new Control[] { open, file, read, deviceRow }) { c.Dock = DockStyle.Fill; grid.Controls.Add(c); }
            report.Multiline = true;
            report.ReadOnly = true;
            report.BackColor = Color.White;
            report.ScrollBars = ScrollBars.Vertical;
            report.Dock = DockStyle.Fill;
            report.Text = "打开文件查看应用、参数和通信对象统计。读取设备后可对照掩码与厂商号。";
            online.Multiline = true;
            online.ReadOnly = true;
            online.ScrollBars = ScrollBars.Vertical;
            online.BackColor = Color.White;
            online.Dock = DockStyle.Fill;
            online.Text = "勾选「详细读取」后点击「读取设备信息」，查看设备出厂信息、应用和表状态。";
            tabs.Dock = DockStyle.Fill;
            tabs.TabPages.Add("产品与工程");
            tabs.TabPages.Add("在线设备");
            tabs.TabPages.Add("配置样本");
            sampleReport.Multiline = true;
            sampleReport.ReadOnly = true;
            sampleReport.ScrollBars = ScrollBars.Vertical;
            sampleReport.BackColor = Color.White;
            sampleReport.Dock = DockStyle.Fill;
            sampleReport.Text = "勾选「配置采样」，再点「读取设备信息」。限已核对布局的 PIR，最多读取 32 个组地址、32 条关联、6 个对象描述符和 12 字节参数。";
            tabs.TabPages[2].Controls.Add(sampleReport);
            tabs.TabPages[0].Controls.Add(report);
            tabs.TabPages[1].Controls.Add(online);
            grid.Controls.Add(tabs, 0, 2);
            grid.SetColumnSpan(tabs, 2);
            Label note = new Label { Text = "统计包含未启用的定义。掩码和厂商相符仍需核对应用版本、实例及加载流程。本页不写入设备。",
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.DarkSlateGray };
            grid.Controls.Add(note, 0, 3);
            grid.SetColumnSpan(note, 2);
            Controls.Add(grid);
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (e.CloseReason == CloseReason.UserClosing && !read.Enabled) e.Cancel = true;
            };
        }

        private void ChooseFile()
        {
            using (OpenFileDialog picker = new OpenFileDialog { Filter = "KNX 产品或工程|*.knxprod;*.knxproj;*.mtxml" })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                string path = picker.FileName;
                package = null;
                tabs.SelectedIndex = 0;
                file.Text = Path.GetFileName(path);
                report.Text = "正在分析文件…";
                open.Enabled = false;
                BackgroundWorker worker = new BackgroundWorker();
                worker.DoWork += delegate(object s, DoWorkEventArgs e) { e.Result = PackageSummary.Read(path); };
                worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e) {
                    worker.Dispose();
                    if (IsDisposed) return;
                    open.Enabled = true;
                    if (e.Error != null) { report.Text = "读取失败，请核对文件格式及是否受保护。\r\n" + e.Error.Message; return; }
                    package = (PackageSummary)e.Result;
                    RefreshReports();
                };
                worker.RunWorkerAsync();
            }
        }

        private void RefreshReports()
        {
            string match = "";
            if (details != null && package != null)
                foreach (ApplicationSummary a in package.Applications)
                    match += a.Id + "    应用厂商、编号及版本 " + details.Match(a.Id) + "\r\n";
            if (package != null) report.Text = match + package.Report(dd0, manufacturer);
            if (details != null) online.Text = match + details.Report();
        }

        public void ShowDevice(string message, bool busy, string mask, string maker, string[] fields = null)
        {
            device.Text = message;
            read.Enabled = !busy;
            detailed.Enabled = !busy;
            details = fields != null && fields.Length > 6 ? new DeviceDetails(fields) : null;
            if (details == null) online.Text = message + (mask == null ? "" : "\r\n勾选「详细读取」可查看出厂信息和应用状态。");
            sampling.Enabled = !busy;
            sampleReport.Text = details != null && details.HasSample ? details.SampleReport()
                : (mask == null ? message : "本次没有配置样本。勾选「配置采样」后重新读取。");
            if (details != null) tabs.SelectedIndex = details.HasSample ? 2 : 1;
            dd0 = mask;
            manufacturer = maker;
            RefreshReports();
        }
    }
}
