using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using System.Xml;

namespace KnxGroupMonitor
{
    internal sealed class ParameterDefinition
    {
        public string Id, Key, Name, Symbol, Chinese, Type, Unit, Default, Segment, Offset, Bit, Base;
        internal bool InUnion;
        public string Label { get { return String.IsNullOrWhiteSpace(Chinese) ? Name : Chinese; } }
    }

    // Union offsets are relative to the containing Memory. Resolve module bases only per instance.
    internal sealed class ParameterCatalog
    {
        public readonly List<ParameterDefinition> Entries = new List<ParameterDefinition>();
        private readonly Dictionary<string,string> widths = new Dictionary<string,string>();
        private readonly HashSet<string> cycleTypes = new HashSet<string>();
        private ParameterDefinition parameter;
        private string type, segment;
        private int parameterDepth, typeDepth;
        private int unionDepth=-1;
        private ParameterDefinition union;

        public void Element(XmlReader x, string appId, Dictionary<string,ParameterDefinition> translations)
        {
            if (x.Depth <= parameterDepth) parameter = null;
            if (x.Depth <= typeDepth) type = null;
            string tag = x.LocalName;
            if (x.Depth <= unionDepth) { unionDepth=-1; union=null; }
            if (tag=="Union") { unionDepth=x.Depth; union=new ParameterDefinition(); }
            if (tag=="Memory" && union!=null && x.Depth==unionDepth+1)
            {
                union.Segment=x.GetAttribute("CodeSegment");
                union.Offset=x.GetAttribute("Offset");
                union.Bit=x.GetAttribute("BitOffset") ?? "0";
                union.Base=x.GetAttribute("BaseOffset");
            }
            if (tag == "RelativeSegment" && x.GetAttribute("LoadStateMachine") == "4"
                && x.GetAttribute("Offset") == "0" && x.GetAttribute("Size") == "4096")
                segment = x.GetAttribute("Id");
            if (tag == "ParameterType")
            {
                type = x.GetAttribute("Id");
                typeDepth = x.Depth;
            }
            else if (type != null && x.Depth == typeDepth + 1)
            {
                widths[type] = x.GetAttribute("SizeInBit") ?? "";
                if (tag == "TypeNumber" && widths[type] == "8" && x.GetAttribute("Type") == "unsignedInt"
                    && x.GetAttribute("minInclusive") == "0" && x.GetAttribute("maxInclusive") == "240")
                    cycleTypes.Add(type);
            }
            if (tag == "Parameter")
            {
                if (translations.Count >= 100000 || Entries.Count >= 50000)
                    throw new InvalidDataException("参数数量超出编辑器限制。");
                string id = x.GetAttribute("Id") ?? "";
                parameter = new ParameterDefinition {
                    Id = id, Key = id.StartsWith(appId + "_", StringComparison.Ordinal) ? id.Substring(appId.Length + 1) : id,
                    Name = (x.GetAttribute("Text") ?? x.GetAttribute("Name") ?? "").Trim(),
                    Symbol = x.GetAttribute("Name") ?? "",
                    Type = x.GetAttribute("ParameterType") ?? "", Default = x.GetAttribute("Value"),
                    Unit = x.GetAttribute("SuffixText") ?? ""
                };
                int start, offset, bit, relativeBit;
                if (union!=null && x.Depth==unionDepth+1 && Int32.TryParse(union.Offset,out start)
                    && Int32.TryParse(x.GetAttribute("Offset") ?? "0",out offset)
                    && Int32.TryParse(union.Bit,out bit) && Int32.TryParse(x.GetAttribute("BitOffset") ?? "0",out relativeBit))
                {
                    parameter.InUnion=true;
                    parameter.Segment=union.Segment; parameter.Base=union.Base;
                    parameter.Offset=checked(start+offset).ToString(); parameter.Bit=checked(bit+relativeBit).ToString();
                }
                Entries.Add(parameter);
                if (id.Length > 0) translations[id] = parameter;
                parameterDepth = x.Depth;
            }
            if (parameter != null && tag == "Memory" && x.Depth == parameterDepth + 1)
            {
                parameter.Segment = x.GetAttribute("CodeSegment");
                parameter.Offset = x.GetAttribute("Offset");
                parameter.Bit = x.GetAttribute("BitOffset") ?? "0";
                parameter.Base = x.GetAttribute("BaseOffset");
            }
        }

        public string Width(ParameterDefinition entry)
        {
            string value;
            return widths.TryGetValue(entry.Type, out value) ? value : "";
        }

        public bool CanEdit(ApplicationSummary app)
        {
            if (app == null || app.Catalog != this || app.Mask != "MV-07B0" ||
                !Regex.IsMatch(app.Id, @"^M-0337_A-0081-00-(5D55|0000)$") || String.IsNullOrEmpty(segment)) return false;
            List<ParameterDefinition> fields = Entries.FindAll(p => p.Key == "P-2");
            if (fields.Count != 1) return false;
            ParameterDefinition p2 = fields[0];
            return p2.Segment == segment && p2.Offset == "1" && p2.Bit == "0" && p2.Base == null
                && p2.Unit == "s" && cycleTypes.Contains(p2.Type);
        }

        public string Online(ParameterDefinition p, byte[] sample)
        {
            if (sample == null || sample.Length < 3 || p.Segment != segment || p.Base != null) return "—";
            if (p.Key == "P-1" && p.Offset == "0" && p.Bit == "0" && Width(p) == "8") return sample[0] + " s";
            if (p.Key == "P-2" && p.Offset == "1" && p.Bit == "0" && Width(p) == "8") return sample[1] + " s";
            int flag;
            if (p.Key == "P-3" && p.Offset == "2" && p.Bit == "4" && Width(p) == "4") flag = sample[2] & 15;
            else if (p.Key == "P-4" && p.Offset == "2" && p.Bit == "0" && Width(p) == "4") flag = sample[2] >> 4;
            else return "—";
            return flag == 0 ? "0 · 关闭" : flag == 1 ? "1 · 启用" : flag.ToString();
        }
    }

    internal sealed class CycleSession
    {
        internal readonly string Java, ClassPath;
        internal int Current, Checked, Goal;
        private string group="0/0/1";
        private bool hasCurrent;
        internal byte[] Sample;
        internal bool Passed, WriteStarted, UsbWarning;
        internal string Error, LogFile;
        internal CycleSession(string java, string cp) { Java = java; ClassPath = cp; }

        internal static string Mode(int before, int goal)
        {
            if (goal == 0) return "read";
            if (before == 30 && goal == 15) return "apply15";
            if (before == 15 && goal == 30) return "restore30";
            if (before == goal && (goal == 15 || goal == 30)) return "observe";
            throw new InvalidOperationException("请先读取设备，再选择已验证的周期。");
        }

        internal void Accept(string line, Action<string> progress)
        {
            if (line.Contains("verify write failed")) UsbWarning = true;
            if (line.Contains("sample outside approved")) Error = "设备信息、参数样本或绑定与台架基线不一致。";
            else if (line.Contains("KNX_USB_")) Error = KitUsbChoice.Describe(line);
            else if (line.Contains("changed before") || line.Contains("changed since")) Error = "在线值已变化，已停止，请重新读取。";
            else if (line.Contains("cycle not confirmed")) Error = "未收到两个连续达标的间隔。";
            else if (line.Contains("readback mismatch") || line.Contains("postcheck failed")) Error = "回读与目标不一致，请重新采样。";
            else if (line.Contains("Exception") && Error == null) Error = "通信异常，请检查接口及日志。";
            if (line.Contains(" WRITE P2 ")) { WriteStarted = true; progress("正在写入 P-2，原始样本已保存。"); }
            if (line.Contains(" READBACK ")) progress("已回读参数，正在核对相邻字节和组地址绑定。");
            if (line.Contains(" BEFORE ") || line.Contains(" AFTER "))
            {
                Match raw = Regex.Match(line, @"\|params=([0-9A-F]{24})$");
                Sample = null;
                if (raw.Success)
                {
                    Sample = new byte[12];
                    for (int i = 0; i < 12; i++) Sample[i] = Convert.ToByte(raw.Groups[1].Value.Substring(i * 2, 2), 16);
                }
            }
            if (line.Contains(" GROUP_TARGET ")) group=line.Substring(line.LastIndexOf(' ')+1);
            if (line.Contains(" CURRENT ")) { Current = Number(line); hasCurrent=Current>=0; }
            if (line.Contains(" CHECKED "))
            {
                Checked = Number(line);
                progress("已核对 " + Checked + " 秒，正在监听 " + group + "。");
            }
            if (line.Contains(" RX ") && line.Contains("interval_ms="))
            {
                string value = line.Substring(line.LastIndexOf('=') + 1);
                progress(value == "0" ? "已收到首条运行状态报文。" : "收到报文，间隔 " + value + " ms");
            }
            if (line.Contains(" PASS consecutive intervals, cycle=" + Goal)) Passed = true;
        }

        private static int Number(string line)
        {
            byte value;
            return Byte.TryParse(line.Substring(line.LastIndexOf(' ')+1),out value) ? (int)value : -1;
        }

        internal bool Run(int before, int goal, Action<string> progress)
        {
            Goal = goal;
            string mode = Mode(before, goal);
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "parameter-logs");
            Directory.CreateDirectory(folder);
            string prefix = Path.Combine(folder, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + mode);
            LogFile = prefix + ".log";
            ProcessStartInfo start = new ProcessStartInfo(Java, "-cp \"" + ClassPath
                + "\" PirCycleTrial " + mode + " \"" + prefix + ".before.txt\"");
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardError = true;
            start.RedirectStandardOutput = true;
            using (StreamWriter log = new StreamWriter(LogFile, false, Encoding.UTF8))
            using (Process proc = new Process { StartInfo = start })
            {
                log.AutoFlush = true;
                proc.Start();
                var errors = proc.StandardError.ReadToEndAsync();
                Stopwatch timer = Stopwatch.StartNew();
                for (;;)
                {
                    var next = proc.StandardOutput.ReadLineAsync();
                    int remaining = Math.Max(1, 175000 - (int)timer.ElapsedMilliseconds);
                    if (!next.Wait(remaining))
                    {
                        if (!proc.HasExited) proc.Kill();
                        Error = "等待超时，设备状态待确认。";
                        return false;
                    }
                    string line = next.Result;
                    if (line == null) break;
                    log.WriteLine(line);
                    Accept(line, progress);
                }
                proc.WaitForExit();
                foreach (string line in errors.Result.Split('\n')) { log.WriteLine(line); Accept(line.Trim(), progress); }
                return proc.ExitCode == 0 && hasCurrent && Sample != null && Sample[1] == (goal == 0 ? Current : goal) && (goal == 0 ||
                    (Checked == goal && Passed && (before == goal || WriteStarted)));
            }
        }
    }

}
