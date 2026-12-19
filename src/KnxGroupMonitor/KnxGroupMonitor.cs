using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Xml;
using Interlocked = System.Threading.Interlocked;

namespace KnxGroupMonitor
{
    internal sealed class MonitorRow
    {
        public int Number { get; set; }
        public string Time { get; set; }
        public string Service { get; set; }
        public string Priority { get; set; }
        public string Source { get; set; }
        public string SourceName { get; set; }
        public string Destination { get; set; }
        public string DestinationName { get; set; }
        public string ObjectNumber { get; set; }
        public string ObjectName { get; set; }
        public string Hop { get; set; }
        public string Payload { get; set; }
        public string Dpt { get; set; }
        public string Decoded { get; set; }
    }

    internal sealed class GaInfo
    {
        public string Name { get; set; }
        public string Dpt { get; set; }
        public string ObjectNumber { get; set; }
        public string ObjectName { get; set; }
        public string Group { get; set; }
    }

    internal sealed class GaChoice
    {
        public string Address { get; set; }
        public string Display { get; set; }

        public override string ToString()
        {
            return Display;
        }
    }


    internal sealed class MainForm : Form
    {
        private readonly string javaExe;
        private readonly string classPath;
        private readonly string usbDevice;
        private readonly string toolAddress;
        private readonly string initialGroupMapPath;
        private readonly Dictionary<string, string> deviceNames;
        private readonly Dictionary<string, GaInfo> groupMap;
        private readonly DataGridView grid;
        private readonly TextBox search;
        private readonly ToolStripTextBox gaSearch;
        private readonly ComboBox dpt;
        private readonly ComboBox sendGa;
        private readonly ComboBox programAddress;
        private PreflightForm preflight;
        private string infoRequest;
        private readonly TextBox sendValue;
        private readonly FlowLayoutPanel quickSendPanel;
        private readonly ToolStripStatusLabel status;
        private readonly ToolStripStatusLabel hostStatus;
        private readonly List<MonitorRow> rows;
        private Process monitorProcess;
        private int sequence;
        private bool updatingGaSearch;
        private readonly Timer programmingTimer;
        private bool monitorReady;
        private bool autoStartedForProgramming;
        private string pendingProgrammingAction;
        private string pendingProgrammingAddress;
        private string pendingProgrammingExpectedState;
        private string pendingGroupCommand;
        private readonly ConcurrentQueue<MonitorRow> pendingRows;
        private int rowFlushPosted;
        private DateTime operationStatusHoldUntil;
        private bool groupCommandPending;
        private QuickSendForm quickSendForm;

        public MainForm(
            string javaExe,
            string classPath,
            string usbDevice,
            string toolAddress,
            string groupMapPath,
            Dictionary<string, string> deviceNames)
        {
            this.javaExe = javaExe;
            this.classPath = classPath;
            this.usbDevice = usbDevice;
            this.toolAddress = toolAddress;
            initialGroupMapPath = groupMapPath;
            this.deviceNames = deviceNames;
            groupMap = new Dictionary<string, GaInfo>(StringComparer.OrdinalIgnoreCase);
            rows = new List<MonitorRow>();
            pendingRows = new ConcurrentQueue<MonitorRow>();
            programmingTimer = new Timer();
            programmingTimer.Interval = 15000;
            programmingTimer.Tick += ProgrammingTimer_Tick;

            Text = "KNX 群组报文监视器";
            Width = 1380;
            Height = 800;
            MinimumSize = new Size(900, 520);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            ToolStrip toolStrip = new ToolStrip();
            toolStrip.GripStyle = ToolStripGripStyle.Hidden;
            ToolStripButton start = new ToolStripButton("开始");
            ToolStripButton stop = new ToolStripButton("停止");
            ToolStripButton clear = new ToolStripButton("清除");
            ToolStripButton save = new ToolStripButton("保存");
            ToolStripButton loadMap = new ToolStripButton("载入 XML");
            ToolStripButton quickSend = new ToolStripButton("快捷发送");
            ToolStripButton inspect = new ToolStripButton("下载预检");
            ToolStripButton parameters = new ToolStripButton("参数编辑");
            ToolStripButton demos = new ToolStripButton("多产品下载");
            ToolStripButton replay = new ToolStripButton("离线回归");
            replay.Click += delegate {
                try { using(var w=new RegressionWindow(RegressionWindow.LocateRoot()))w.ShowDialog(this); }
                catch(Exception error){status.Text=error.Message;}
            };
            demos.Click += delegate { ShowDemos(); };
            ToolStripButton addressTask = new ToolStripButton("分配地址");
            addressTask.Click += delegate {
                if (monitorProcess != null && !monitorProcess.HasExited) {
                    MessageBox.Show(this,"请先停止监听，以便单独检查 USB 总线。","分配地址");
                    return;
                }
                using(var window=new AddressWindow(javaExe,classPath,toolAddress,programAddress.Text.Trim()))
                {
                    if(window.ShowDialog(this)==DialogResult.OK && window.Confirmed!=null)
                    {
                        programAddress.Text=window.Confirmed;
                        SetOperationStatus("已确认新物理地址 "+window.Confirmed,6000);
                    }
                }
            };
            parameters.Click += delegate { ShowParameterEditor(null); };
            inspect.Click += delegate {
                using (PreflightForm window = new PreflightForm(programAddress.Text.Trim(), BeginInspection))
                {
                    preflight = window;
                    try { window.ShowDialog(this); }
                    finally { preflight = null; }
                }
            };
            quickSend.ToolTipText =
                "管理常用组地址、名称、DPT 和发送值，一键发送";
            ToolStripLabel searchLabel = new ToolStripLabel("筛选");
            search = new TextBox();
            search.Width = 220;
            ToolStripControlHost searchHost = new ToolStripControlHost(search);
            searchHost.AutoSize = false;
            searchHost.Width = 240;
            searchHost.Height = 25;
            ToolStripLabel gaSearchLabel = new ToolStripLabel("搜索 GA");
            gaSearch = new ToolStripTextBox();
            gaSearch.Width = 120;
            gaSearch.ToolTipText = "输入组地址、对象名或功能名，自动定位发送目标";
            ToolStripLabel dptLabel = new ToolStripLabel("DPT");
            ToolStripLabel gaLabel = new ToolStripLabel("组地址");
            sendGa = new ComboBox();
            sendGa.DropDownStyle = ComboBoxStyle.DropDown;
            sendGa.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            sendGa.AutoCompleteSource = AutoCompleteSource.ListItems;
            sendGa.Width = 360;
            sendGa.SelectedIndexChanged += delegate
            {
                GaChoice choice = sendGa.SelectedItem as GaChoice;
                if (choice == null) return;
                GaInfo info;
                if (groupMap.TryGetValue(choice.Address, out info)
                    && !String.IsNullOrWhiteSpace(info.Dpt))
                {
                    dpt.Text = info.Dpt;
                }
                ConfigureQuickSend();
            };
            sendGa.KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode != Keys.Enter) return;
                GaChoice match = FindGaChoice(sendGa.Text);
                if (match != null)
                {
                    sendGa.SelectedItem = match;
                    args.SuppressKeyPress = true;
                }
            };
            ToolStripControlHost gaHost = new ToolStripControlHost(sendGa);
            ToolStripLabel valueLabel = new ToolStripLabel("值");
            sendValue = new TextBox();
            sendValue.Width = 110;
            ToolStripControlHost valueHost = new ToolStripControlHost(sendValue);
            valueHost.AutoSize = false;
            valueHost.Width = 120;
            valueHost.Height = 25;
            ToolStripButton write = new ToolStripButton("写入");
            ToolStripButton read = new ToolStripButton("读取");
            dpt = new ComboBox();
            dpt.DropDownStyle = ComboBoxStyle.DropDown;
            dpt.Width = 110;
            dpt.Items.AddRange(new object[] {
                "1.001", "1.002", "1.005", "1.017", "1.024",
                "2.001", "2.002", "3.007",
                "5.001", "5.010", "7.001", "8.001", "9.001",
                "9.004", "9.007", "12.001", "13.001", "14.056",
                "17.001", "18.001", "20.102"
            });
            dpt.SelectedIndex = 0;
            ToolStripControlHost dptHost = new ToolStripControlHost(dpt);
            ToolStripLabel programAddressLabel = new ToolStripLabel("个体地址");
            programAddress = new ComboBox();
            programAddress.DropDownStyle = ComboBoxStyle.DropDown;
            programAddress.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            programAddress.AutoCompleteSource = AutoCompleteSource.ListItems;
            programAddress.Width = 110;
            string[] addressItems = new string[deviceNames.Count];
            deviceNames.Keys.CopyTo(addressItems, 0);
            Array.Sort(addressItems, StringComparer.OrdinalIgnoreCase);
            programAddress.Items.AddRange(addressItems);
            for (int i = 0; i < addressItems.Length; i++)
            {
                if (!String.Equals(addressItems[i], toolAddress,
                    StringComparison.OrdinalIgnoreCase))
                {
                    programAddress.Text = addressItems[i];
                    break;
                }
            }
            if (programAddress.Text.Length == 0 && addressItems.Length > 0)
            {
                programAddress.Text = addressItems[0];
            }
            ToolStripControlHost programAddressHost =
                new ToolStripControlHost(programAddress);
            ToolStripButton programModeButton = new ToolStripButton("按编程键");
            programModeButton.ToolTipText =
                "读取目标个体地址的 PID_PROGMODE(54)，切换 ON/OFF 并读回确认";
            ToolStripButton programOnButton = new ToolStripButton("进入编程");
            programOnButton.ToolTipText =
                "向目标个体地址写入 PID_PROGMODE(54)=1，并读回确认";
            programOnButton.ForeColor = Color.DarkOrange;
            ToolStripButton programOffButton = new ToolStripButton("退出编程");
            programOffButton.ToolTipText =
                "向目标个体地址写入 PID_PROGMODE(54)=0，并读回确认";
            programOffButton.ForeColor = Color.DarkRed;
            ToolStripButton restartButton = new ToolStripButton("A_Restart");
            restartButton.ToolTipText =
                "向目标个体地址发送 A_Restart；监控未启动时自动启停";
            restartButton.ForeColor = Color.DarkOrange;
            start.Click += delegate { StartMonitor(); };
            stop.Click += delegate { StopMonitor(); };
            clear.Click += delegate { ClearRows(); };
            save.Click += delegate { SaveRows(); };
            loadMap.Click += delegate { ChooseGroupMap(); };
            write.Click += delegate { SendCommand("WRITE"); };
            read.Click += delegate { SendCommand("READ"); };
            quickSend.Click += delegate { ShowQuickSend(); };
            programModeButton.Click += delegate {
                BeginProgrammingAction("TOGGLE", null);
            };
            programOnButton.Click += delegate {
                BeginProgrammingAction("WRITE", "1");
            };
            programOffButton.Click += delegate {
                BeginProgrammingAction("WRITE", "0");
            };
            restartButton.Click += delegate {
                BeginProgrammingAction("RESTART", null);
            };
            search.TextChanged += delegate { RebuildGrid(); };
            gaSearch.TextChanged += delegate { SelectFirstGaMatch(gaSearch.Text); };
            gaSearch.KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode != Keys.Enter) return;
                SelectFirstGaMatch(gaSearch.Text);
                args.SuppressKeyPress = true;
            };
            dpt.SelectedIndexChanged += delegate
            {
                RebuildGrid();
                ConfigureQuickSend();
            };
            dpt.TextChanged += delegate { ConfigureQuickSend(); };

            ToolStrip sendToolStrip = new ToolStrip();
            sendToolStrip.GripStyle = ToolStripGripStyle.Hidden;
            sendToolStrip.Dock = DockStyle.Fill;
            sendToolStrip.Items.Add(gaSearchLabel);
            sendToolStrip.Items.Add(gaSearch);
            sendToolStrip.Items.Add(new ToolStripSeparator());
            sendToolStrip.Items.Add(dptLabel);
            sendToolStrip.Items.Add(dptHost);
            sendToolStrip.Items.Add(new ToolStripSeparator());
            sendToolStrip.Items.Add(gaLabel);
            sendToolStrip.Items.Add(gaHost);
            sendToolStrip.Items.Add(valueLabel);
            sendToolStrip.Items.Add(valueHost);
            sendToolStrip.Items.Add(write);
            sendToolStrip.Items.Add(read);
            sendToolStrip.Items.Add(new ToolStripSeparator());
            sendToolStrip.Items.Add(programAddressLabel);
            sendToolStrip.Items.Add(programAddressHost);
            sendToolStrip.Items.Add(programModeButton);
            sendToolStrip.Items.Add(programOnButton);
            sendToolStrip.Items.Add(programOffButton);
            sendToolStrip.Items.Add(restartButton);

            toolStrip.Items.Add(start);
            toolStrip.Items.Add(stop);
            toolStrip.Items.Add(new ToolStripSeparator());
            toolStrip.Items.Add(clear);
            toolStrip.Items.Add(save);
            toolStrip.Items.Add(loadMap);
            toolStrip.Items.Add(quickSend);
            toolStrip.Items.Add(inspect);
            toolStrip.Items.Add(parameters);
            toolStrip.Items.Add(demos);
            toolStrip.Items.Add(replay);
            toolStrip.Items.Add(addressTask);
            toolStrip.Items.Add(new ToolStripSeparator());
            toolStrip.Items.Add(searchLabel);
            toolStrip.Items.Add(searchHost);

            quickSendPanel = new FlowLayoutPanel();
            quickSendPanel.Dock = DockStyle.Fill;
            quickSendPanel.WrapContents = false;
            quickSendPanel.AutoScroll = true;
            quickSendPanel.Padding = new Padding(8, 6, 8, 6);
            quickSendPanel.BackColor = Color.FromArgb(245, 247, 250);

            TableLayoutPanel topLayout = new TableLayoutPanel();
            topLayout.Dock = DockStyle.Top;
            topLayout.AutoSize = true;
            topLayout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            topLayout.ColumnCount = 1;
            topLayout.RowCount = 3;
            topLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            topLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            topLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            topLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 82f));
            toolStrip.Dock = DockStyle.Fill;
            topLayout.Controls.Add(toolStrip, 0, 0);
            topLayout.Controls.Add(sendToolStrip, 0, 1);
            topLayout.Controls.Add(quickSendPanel, 0, 2);

            grid = new DataGridView();
            grid.Dock = DockStyle.Fill;
            grid.ReadOnly = true;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.RowHeadersVisible = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.VirtualMode = false;
            grid.Columns.Add("number", "#");
            grid.Columns.Add("time", "时间");
            grid.Columns.Add("service", "服务");
            grid.Columns.Add("priority", "优先级");
            grid.Columns.Add("source", "源地址");
            grid.Columns.Add("sourceName", "源名称");
            grid.Columns.Add("destination", "目标地址");
            grid.Columns.Add("destinationName", "目标名称");
            grid.Columns.Add("object", "对象");
            grid.Columns.Add("objectName", "对象名称");
            grid.Columns.Add("hop", "跳数");
            grid.Columns.Add("payload", "原始数据");
            grid.Columns.Add("dpt", "DPT");
            grid.Columns.Add("decoded", "解码值");
            grid.Columns["number"].FillWeight = 35;
            grid.Columns["time"].FillWeight = 105;
            grid.Columns["service"].FillWeight = 110;
            grid.Columns["priority"].FillWeight = 70;
            grid.Columns["source"].FillWeight = 70;
            grid.Columns["sourceName"].FillWeight = 120;
            grid.Columns["destination"].FillWeight = 80;
            grid.Columns["destinationName"].FillWeight = 170;
            grid.Columns["object"].FillWeight = 50;
            grid.Columns["objectName"].FillWeight = 180;
            grid.Columns["hop"].FillWeight = 40;
            grid.Columns["payload"].FillWeight = 180;
            grid.Columns["dpt"].FillWeight = 65;
            grid.Columns["decoded"].FillWeight = 130;

            StatusStrip statusStrip = new StatusStrip();
            status = new ToolStripStatusLabel();
            status.Text = "未连接";
            hostStatus = new ToolStripStatusLabel();
            hostStatus.Spring = true;
            hostStatus.TextAlign = ContentAlignment.MiddleLeft;
            hostStatus.Text = "DUT USB " + usbDevice + " / Tool " + toolAddress;
            statusStrip.Items.Add(new ToolStripStatusLabel("状态:"));
            statusStrip.Items.Add(status);
            statusStrip.Items.Add(hostStatus);
            TableLayoutPanel rootLayout = new TableLayoutPanel();
            rootLayout.Dock = DockStyle.Fill;
            rootLayout.ColumnCount = 1;
            rootLayout.RowCount = 3;
            rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            topLayout.Dock = DockStyle.Fill;
            statusStrip.Dock = DockStyle.Fill;
            rootLayout.Controls.Add(topLayout, 0, 0);
            rootLayout.Controls.Add(grid, 0, 1);
            rootLayout.Controls.Add(statusStrip, 0, 2);
            Controls.Add(rootLayout);
            if (!String.IsNullOrWhiteSpace(initialGroupMapPath))
            {
                try
                {
                    LoadGroupMap(initialGroupMapPath);
                }
                catch (Exception error)
                {
                    status.Text = "映射加载失败: " + error.Message;
                }
            }

            FormClosing += delegate { StopMonitor(); };
        }

        internal void ShowQuickSend(string file=null)
        {
            if (quickSendForm != null && !quickSendForm.IsDisposed)
            {
                if (quickSendForm.WindowState == FormWindowState.Minimized)
                {
                    quickSendForm.WindowState = FormWindowState.Normal;
                }
                quickSendForm.Activate();
                return;
            }

            List<QuickSendItem> items;
            try
            {
                items = QuickSendStore.Load();
            }
            catch (Exception error)
            {
                MessageBox.Show(
                    "快捷发送配置读取失败：" + error.Message,
                    "快捷发送",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                items = new List<QuickSendItem>();
            }

            QuickSendItem suggestion = new QuickSendItem();
            GaChoice choice = sendGa.SelectedItem as GaChoice;
            if (choice == null && !String.IsNullOrWhiteSpace(sendGa.Text))
            {
                choice = FindGaChoice(sendGa.Text);
            }
            if (choice != null)
            {
                suggestion.Address = choice.Address;
                GaInfo info;
                if (groupMap.TryGetValue(choice.Address, out info))
                {
                    suggestion.Name = QuickSendForm.DisplayName(info);
                }
            }
            suggestion.Dpt = dpt.Text.Trim();
            suggestion.Value = sendValue.Text.Trim();

            try
            {
                status.Text = "正在打开快捷发送...";
                quickSendForm = new QuickSendForm(
                    items, groupMap, suggestion,
                    new Action<QuickSendItem>(SendQuickWrite),
                    new Action<QuickSendItem>(SendQuickRead));
                quickSendForm.FormClosed += delegate { quickSendForm = null; };
                quickSendForm.Show(this);
                status.Text = "快捷发送已打开";
                if(!String.IsNullOrEmpty(file))quickSendForm.OpenProjectPath(file);
            }
            catch (Exception error)
            {
                quickSendForm = null;
                status.Text = "快捷发送打开失败";
                MessageBox.Show(
                    "快捷发送窗口打开失败：" + error.Message,
                    "快捷发送",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void SendQuickWrite(QuickSendItem item)
        {
            if(!item.CanWrite){status.Text="此对象不允许写入。";return;}
            string line = "WRITE|" + item.Address + "|" + item.Dpt + "|" + item.Value;
            QueueGroupCommand(
                line,
                "快捷发送 " + (String.IsNullOrWhiteSpace(item.Name)
                    ? item.Address : item.Name));
        }

        private void SendQuickRead(QuickSendItem item)
        {
            if(!item.CanRead){status.Text="此对象不允许读取。";return;}
            string line = "READ|" + item.Address + "|" + item.Dpt;
            QueueGroupCommand(
                line,
                "快捷读取 " + (String.IsNullOrWhiteSpace(item.Name)
                    ? item.Address : item.Name));
        }

        private void ChooseGroupMap()
        {
            OpenFileDialog dialog = new OpenFileDialog();
            dialog.Filter = "ETS Group Address XML (*.xml)|*.xml|All files (*.*)|*.*";
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }
            try
            {
                LoadGroupMap(dialog.FileName);
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "加载组地址 XML", MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void LoadGroupMap(string path)
        {
            XmlDocument document = new XmlDocument();
            document.Load(path);
            groupMap.Clear();
            sendGa.Items.Clear();
            XmlNodeList nodes = document.GetElementsByTagName("GroupAddress");
            for (int i = 0; i < nodes.Count; i++)
            {
                XmlElement element = nodes[i] as XmlElement;
                if (element == null) continue;
                string address = element.GetAttribute("Address");
                if (String.IsNullOrWhiteSpace(address)) continue;
                string description = element.GetAttribute("Description");
                string[] pieces = description.Split('|');
                string function = pieces.Length > 1 ? pieces[1].Trim() : element.GetAttribute("Name");
                int objectAt = function.IndexOf("CO ", StringComparison.OrdinalIgnoreCase);
                if (objectAt == 0)
                {
                    int separator = function.IndexOf(' ', 3);
                    if (separator + 1 < function.Length)
                    {
                        function = function.Substring(separator + 1).Trim();
                    }
                }
                XmlNode parent = element.ParentNode;
                string groupName = parent == null ? "" : parent.Attributes == null ? ""
                    : parent.Attributes["Name"] == null ? "" : parent.Attributes["Name"].Value;
                GaInfo info = new GaInfo();
                if (pieces.Length > 2)
                {
                    info.ObjectNumber = ExtractObjectNumber(pieces[1]);
                }
                info.ObjectName = element.GetAttribute("Name");
                info.Name = function;
                info.Dpt = DptFromDpst(element.GetAttribute("DPTs"));
                info.Group = groupName;
                groupMap[address] = info;
                GaChoice choice = new GaChoice();
                choice.Address = address;
                choice.Display = address + " · " + info.ObjectName;
                if (!String.IsNullOrWhiteSpace(info.Name))
                {
                    choice.Display += " · " + info.Name;
                }
                sendGa.Items.Add(choice);
            }
            if (sendGa.Items.Count > 0)
            {
                sendGa.SelectedIndex = 0;
            }
            ConfigureQuickSend();
            RebuildGrid();
            status.Text = "已载入组地址 XML · " + groupMap.Count + " 条";
            Text = "KNX 群组报文监视器 · 参数编辑 · " + Path.GetFileNameWithoutExtension(path);
        }

        private static string ExtractObjectNumber(string description)
        {
            if (String.IsNullOrWhiteSpace(description)) return "";
            string text = description.Trim();
            if (!text.StartsWith("CO ", StringComparison.OrdinalIgnoreCase)) return "";
            int end = text.IndexOf(' ', 3);
            return end < 0 ? text.Substring(3) : text.Substring(3, end - 3);
        }

        private static string DptFromDpst(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return "";
            string first = value.Split(' ')[0];
            string[] parts = first.Split('-');
            if (parts.Length != 3) return "";
            int sub;
            if (!Int32.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture,
                out sub))
            {
                return "";
            }
            return parts[1] + "." + sub.ToString("000", CultureInfo.InvariantCulture);
        }

        private void ResolveNames(MonitorRow row)
        {
            string name;
            row.SourceName = deviceNames.TryGetValue(row.Source, out name) ? name : "未知设备";
            GaInfo info;
            if (groupMap.TryGetValue(row.Destination, out info))
            {
                row.DestinationName = info.Name;
                row.ObjectNumber = info.ObjectNumber;
                row.ObjectName = info.ObjectName;
                if (!String.IsNullOrWhiteSpace(info.Dpt))
                {
                    row.Dpt = info.Dpt;
                }
            }
            else
            {
                row.DestinationName = "";
                row.ObjectNumber = "";
                row.ObjectName = "";
            }
        }

        private GaChoice FindGaChoice(string term)
        {
            if (String.IsNullOrWhiteSpace(term)) return null;
            string searchText = term.Trim();
            for (int i = 0; i < sendGa.Items.Count; i++)
            {
                GaChoice choice = sendGa.Items[i] as GaChoice;
                if (choice != null
                    && String.Equals(choice.Address, searchText, StringComparison.OrdinalIgnoreCase))
                {
                    return choice;
                }
            }
            for (int i = 0; i < sendGa.Items.Count; i++)
            {
                GaChoice choice = sendGa.Items[i] as GaChoice;
                if (choice != null
                    && choice.Display.IndexOf(searchText, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return choice;
                }
            }
            return null;
        }

        private void SelectFirstGaMatch(string term)
        {
            if (updatingGaSearch) return;
            GaChoice match = FindGaChoice(term);
            if (match == null) return;
            updatingGaSearch = true;
            try
            {
                sendGa.SelectedItem = match;
            }
            finally
            {
                updatingGaSearch = false;
            }
        }

        private void AddQuickButton(string text, string value)
        {
            Button button = new Button();
            button.Text = text;
            button.AutoSize = true;
            button.Margin = new Padding(3, 3, 3, 3);
            button.Click += delegate
            {
                sendValue.Text = value;
                SendCommand("WRITE", null, value);
            };
            quickSendPanel.Controls.Add(button);
        }

        private void AddSceneControls()
        {
            Label sceneLabel = new Label();
            sceneLabel.Text = "场景号(1-64)";
            sceneLabel.AutoSize = true;
            sceneLabel.Margin = new Padding(10, 9, 3, 3);
            NumericUpDown scene = new NumericUpDown();
            scene.Minimum = 1;
            scene.Maximum = 64;
            scene.Value = 1;
            scene.Width = 58;
            scene.Margin = new Padding(3, 6, 3, 3);
            Button recall = new Button();
            recall.Text = "Recall";
            recall.AutoSize = true;
            recall.Margin = new Padding(3, 3, 3, 3);
            recall.Click += delegate
            {
                SendCommand("WRITE", "17.001",
                    ((int)scene.Value - 1).ToString(CultureInfo.InvariantCulture));
            };
            Button recallControl = new Button();
            recallControl.Text = "Recall(18.001)";
            recallControl.AutoSize = true;
            recallControl.Margin = new Padding(3, 3, 3, 3);
            recallControl.Click += delegate
            {
                SendCommand("WRITE", "18.001",
                    "activate " + ((int)scene.Value - 1).ToString(CultureInfo.InvariantCulture));
            };
            Button learn = new Button();
            learn.Text = "Learn / Store";
            learn.AutoSize = true;
            learn.Margin = new Padding(3, 3, 3, 3);
            learn.Click += delegate
            {
                SendCommand("WRITE", "18.001",
                    "learn " + ((int)scene.Value - 1).ToString(CultureInfo.InvariantCulture));
            };
            quickSendPanel.Controls.Add(sceneLabel);
            quickSendPanel.Controls.Add(scene);
            quickSendPanel.Controls.Add(recall);
            quickSendPanel.Controls.Add(recallControl);
            quickSendPanel.Controls.Add(learn);
            for (int number = 1; number <= 6; number++)
            {
                int sceneNumber = number;
                Button preset = new Button();
                preset.Text = "R" + sceneNumber;
                preset.AutoSize = true;
                preset.Margin = new Padding(2, 3, 2, 3);
                preset.Click += delegate
                {
                    scene.Value = sceneNumber;
                    SendCommand("WRITE", "17.001",
                        (sceneNumber - 1).ToString(CultureInfo.InvariantCulture));
                };
                quickSendPanel.Controls.Add(preset);
            }
        }

        private void ConfigureQuickSend()
        {
            if (quickSendPanel == null || quickSendPanel.IsDisposed) return;
            quickSendPanel.SuspendLayout();
            try
            {
                while (quickSendPanel.Controls.Count > 0)
                {
                    quickSendPanel.Controls[0].Dispose();
                }
                GaChoice choice = sendGa.SelectedItem as GaChoice;
                if (choice == null && !String.IsNullOrWhiteSpace(sendGa.Text))
                {
                    choice = FindGaChoice(sendGa.Text);
                }
                if (choice == null)
                {
                    Label empty = new Label();
                    empty.Text = "选择组地址后显示按 DPT 区分的快捷发送";
                    empty.AutoSize = true;
                    empty.Margin = new Padding(3, 9, 3, 3);
                    quickSendPanel.Controls.Add(empty);
                    return;
                }
                GaInfo info;
                groupMap.TryGetValue(choice.Address, out info);
                string selectedDpt = dpt.Text.Trim();
                string title = choice.Address + " / "
                    + (info == null ? "" : info.ObjectName + " / ");
                Label titleLabel = new Label();
                titleLabel.Text = title + "DPT " + selectedDpt;
                titleLabel.AutoSize = true;
                titleLabel.Margin = new Padding(3, 9, 10, 3);
                quickSendPanel.Controls.Add(titleLabel);

                if (selectedDpt.StartsWith("1."))
                {
                    AddQuickButton("ON", "1");
                    AddQuickButton("OFF", "0");
                }
                else if (selectedDpt.StartsWith("2."))
                {
                    AddQuickButton("控制 0", "0");
                    AddQuickButton("控制 1", "1");
                }
                else if (selectedDpt.StartsWith("3."))
                {
                    AddQuickButton("减小", "1");
                    AddQuickButton("停止", "0");
                    AddQuickButton("增大", "9");
                }
                else if (selectedDpt.StartsWith("5.001"))
                {
                    AddQuickButton("0%", "0");
                    AddQuickButton("10%", "10");
                    AddQuickButton("25%", "25");
                    AddQuickButton("50%", "50");
                    AddQuickButton("75%", "75");
                    AddQuickButton("90%", "90");
                    AddQuickButton("100%", "100");
                }
                else if (selectedDpt.StartsWith("5."))
                {
                    AddQuickButton("0", "0");
                    AddQuickButton("1", "1");
                    AddQuickButton("10", "10");
                    AddQuickButton("50", "50");
                    AddQuickButton("100", "100");
                    AddQuickButton("255", "255");
                }
                else if (selectedDpt.StartsWith("6."))
                {
                    AddQuickButton("-128", "-128");
                    AddQuickButton("-50", "-50");
                    AddQuickButton("0", "0");
                    AddQuickButton("50", "50");
                    AddQuickButton("127", "127");
                }
                else if (selectedDpt.StartsWith("7."))
                {
                    AddQuickButton("0", "0");
                    AddQuickButton("1", "1");
                    AddQuickButton("100", "100");
                    AddQuickButton("1000", "1000");
                    AddQuickButton("65535", "65535");
                }
                else if (selectedDpt.StartsWith("8."))
                {
                    AddQuickButton("-32768", "-32768");
                    AddQuickButton("-1000", "-1000");
                    AddQuickButton("0", "0");
                    AddQuickButton("1000", "1000");
                    AddQuickButton("32767", "32767");
                }
                else if (selectedDpt.StartsWith("9.001"))
                {
                    string[] values = { "-10", "0", "16", "18", "20", "22", "24", "25", "30" };
                    for (int i = 0; i < values.Length; i++) AddQuickButton(values[i] + "°C", values[i]);
                }
                else if (selectedDpt.StartsWith("9.004"))
                {
                    string[] values = { "0", "1", "10", "50", "100", "200", "500", "1000" };
                    for (int i = 0; i < values.Length; i++) AddQuickButton(values[i] + " lux", values[i]);
                }
                else if (selectedDpt.StartsWith("9.007") || selectedDpt.StartsWith("9.008"))
                {
                    string[] values = { "0", "20", "30", "50", "70", "90", "100" };
                    for (int i = 0; i < values.Length; i++) AddQuickButton(values[i] + "%", values[i]);
                }
                else if (selectedDpt.StartsWith("9."))
                {
                    AddQuickButton("0", "0");
                    AddQuickButton("1", "1");
                    AddQuickButton("10", "10");
                    AddQuickButton("100", "100");
                }
                else if (selectedDpt.StartsWith("12.") || selectedDpt.StartsWith("13.")
                    || selectedDpt.StartsWith("14."))
                {
                    AddQuickButton("0", "0");
                    AddQuickButton("1", "1");
                    AddQuickButton("100", "100");
                    AddQuickButton("1000", "1000");
                }
                else if (selectedDpt.StartsWith("17.") || selectedDpt.StartsWith("18."))
                {
                    AddSceneControls();
                }
                else if (selectedDpt.StartsWith("20."))
                {
                    AddQuickButton("0", "0");
                    AddQuickButton("1", "1");
                    AddQuickButton("2", "2");
                    AddQuickButton("3", "3");
                    AddQuickButton("4", "4");
                    AddQuickButton("5", "5");
                }
                else
                {
                    AddQuickButton("0", "0");
                    AddQuickButton("1", "1");
                }
            }
            finally
            {
                quickSendPanel.ResumeLayout();
            }
        }

        private void SendCommand(string command)
        {
            SendCommand(command, null, null);
        }

        internal static bool IsRemoteAddress(string address, string tool)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(address,
                @"^(0|[1-9]|1[0-5])\.(0|[1-9]|1[0-5])\.(0|[1-9][0-9]?|1[0-9]{2}|2[0-4][0-9]|25[0-5])\z"))
                return false;
            return address != tool;
        }

        internal void ShowDemos()
        {
            if (monitorProcess != null && !monitorProcess.HasExited)
            {
                MessageBox.Show(this,"多产品下载需独占 USB。请先停止本窗口的监听。","多产品下载");
                return;
            }
            try {
                using(var view=new DemoWindow(javaExe,classPath,programAddress.Text.Trim(),toolAddress,usbDevice))
                    view.ShowDialog(this);
            } catch(Exception ex){status.Text="产品目录读取失败："+ex.Message;}
        }

        internal void ShowParameterEditor(string file, bool readOnOpen = false, string store=null, bool channels=false,string memory=null,int preset=0)
        {
            if (monitorProcess != null && !monitorProcess.HasExited)
            {
                MessageBox.Show(this, "参数编辑器需要独占 USB 接口。请先停止本窗口的监听。", "参数编辑");
                return;
            }
            using (ParameterEditor editor = new ParameterEditor(javaExe, classPath, programAddress.Text.Trim(),
                toolAddress, usbDevice, file))
            {
                editor.ReadOnOpen = readOnOpen;
                editor.ChannelsOnOpen=channels;
                editor.MemoryOnOpen=memory;
                editor.PresetOnOpen=preset;
                editor.StoreOnOpen=store;
                editor.AutoFull = readOnOpen;
                editor.ShowDialog(this);
            }
        }

        private void BeginInspection()
        {
            string address = programAddress.Text.Trim();
            if (!IsRemoteAddress(address, toolAddress))
            {
                preflight.ShowDevice("请在主窗口选择有效的远端个体地址，例如 1.1.1。", false, null, null);
                return;
            }
            if (groupCommandPending || !String.IsNullOrEmpty(pendingGroupCommand)
                || !String.IsNullOrEmpty(pendingProgrammingAction))
            {
                preflight.ShowDevice("已有总线操作，请等待完成后重试。", false, null, null);
                return;
            }
            infoRequest = Guid.NewGuid().ToString("N");
            preflight.ShowDevice("正在读取 " + address + " 的设备信息…", true, null, null);
            BeginProgrammingAction("INFO", null);
        }

        private void BeginProgrammingAction(string action, string expectedState)
        {
            if (!String.IsNullOrEmpty(pendingProgrammingAction))
            {
                status.Text = "已有编程操作正在执行，请稍候";
                return;
            }

            string address = programAddress.Text.Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(
                address, @"^\d{1,2}\.\d{1,2}\.\d{1,3}$"))
            {
                MessageBox.Show("请输入有效的个体地址，例如 1.1.1。", "KNX Monitor",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                programAddress.Focus();
                return;
            }

            bool wasRunning = monitorProcess != null && !monitorProcess.HasExited;
            pendingProgrammingAction = action;
            pendingProgrammingAddress = address;
            pendingProgrammingExpectedState = expectedState;
            autoStartedForProgramming = !wasRunning;
            programmingTimer.Stop();
            programmingTimer.Interval = action == "INFO" && preflight.Detailed ? 45000 : 15000;
            programmingTimer.Start();

            if (!wasRunning)
            {
                status.Text = "正在自动启动 KNX USB 连接...";
                if (!StartMonitor())
                {
                    FailProgramming("启动监控进程失败");
                    return;
                }
                return;
            }

            if (monitorReady)
            {
                SendProgrammingCommand();
            }
            else
            {
                status.Text = "等待 KNX USB 连接就绪...";
            }
        }

        private void SendProgrammingCommand()
        {
            if (monitorProcess == null || monitorProcess.HasExited)
            {
                FailProgramming("KNX USB 连接不存在");
                return;
            }
            if (!monitorReady)
            {
                status.Text = "等待 KNX USB 连接就绪...";
                return;
            }

            string line;
            if (pendingProgrammingAction == "INFO")
            {
                line = "INFO|" + infoRequest + "|" + pendingProgrammingAddress;
                if (preflight.Sampling) line += "|SAMPLE";
                else if (preflight.Detailed) line += "|DETAIL";
                status.Text = "正在读取 " + pendingProgrammingAddress + " 的设备信息";
            }
            else if (pendingProgrammingAction == "TOGGLE")
            {
                line = "PROGMODE|TOGGLE|" + pendingProgrammingAddress;
                status.Text = "正在切换 " + pendingProgrammingAddress + " 的编程模式";
            }
            else if (pendingProgrammingAction == "RESTART")
            {
                line = "RESTART|" + pendingProgrammingAddress;
                status.Text = "正在重启 " + pendingProgrammingAddress + " 的应用";
            }
            else
            {
                line = "PROGMODE|WRITE|" + pendingProgrammingAddress + "|"
                    + pendingProgrammingExpectedState;
                status.Text = (pendingProgrammingExpectedState == "1"
                    ? "正在进入 " : "正在退出 ")
                    + pendingProgrammingAddress + " 的编程模式";
            }

            try
            {
                monitorProcess.StandardInput.WriteLine(line);
                monitorProcess.StandardInput.Flush();
            }
            catch (Exception error)
            {
                FailProgramming("命令发送失败: " + error.Message);
            }
        }

        private void CompleteProgramming(string message)
        {
            programmingTimer.Stop();
            bool shouldStop = autoStartedForProgramming;
            pendingProgrammingAction = null;
            pendingProgrammingAddress = null;
            pendingProgrammingExpectedState = null;
            autoStartedForProgramming = false;

            if (shouldStop)
            {
                StopMonitor(message + "；已自动关闭监控");
            }
            else
            {
                status.Text = message;
            }
        }

        private void FailProgramming(string reason)
        {
            bool inspection = pendingProgrammingAction == "INFO";
            if (inspection && preflight != null)
                preflight.ShowDevice("读取失败：" + reason, false, null, null);
            programmingTimer.Stop();
            bool shouldStop = autoStartedForProgramming;
            pendingProgrammingAction = null;
            pendingProgrammingAddress = null;
            pendingProgrammingExpectedState = null;
            autoStartedForProgramming = false;

            string message = (inspection ? "设备读取失败: " : "编程操作失败: ") + reason;
            if (shouldStop)
            {
                StopMonitor(message + "；已自动关闭监控");
            }
            else
            {
                status.Text = message;
            }
        }

        private void ProgrammingTimer_Tick(object sender, EventArgs args)
        {
            programmingTimer.Stop();
            if (!String.IsNullOrEmpty(pendingProgrammingAction))
            {
                FailProgramming(
                    pendingProgrammingAction == "INFO" ? "等待设备信息超时" :
                    pendingProgrammingAction == "RESTART"
                        ? "A_Restart 等待设备确认超时"
                        : "等待 KNX 连接或 PID54 回读超时");
            }
        }

        private void SendCommand(string command, string dptOverride, string valueOverride)
        {
            GaChoice choice = sendGa.SelectedItem as GaChoice;
            if (choice == null) choice = FindGaChoice(sendGa.Text);
            if (choice == null)
            {
                MessageBox.Show("请选择组地址。", "KNX Monitor",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string selectedDpt = String.IsNullOrWhiteSpace(dptOverride)
                ? dpt.Text.Trim() : dptOverride.Trim();
            if (String.IsNullOrWhiteSpace(selectedDpt))
            {
                MessageBox.Show("请选择或输入 DPT。", "KNX Monitor",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string line;
            if (command == "WRITE")
            {
                string value = valueOverride;
                if (String.IsNullOrWhiteSpace(value)) value = sendValue.Text;
                if (String.IsNullOrWhiteSpace(value))
                {
                    MessageBox.Show("请输入要写入的值。", "KNX Monitor",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                sendValue.Text = value;
                line = "WRITE|" + choice.Address + "|" + selectedDpt + "|"
                    + value.Trim();
            }
            else
            {
                line = "READ|" + choice.Address + "|" + selectedDpt;
            }
            QueueGroupCommand(
                line,
                command + " " + choice.Address + " " + selectedDpt);
        }

        private void QueueGroupCommand(string line, string operationText)
        {
            if (pendingProgrammingAction == "INFO")
            {
                SetOperationStatus("正在读取设备信息，请稍后再发送", 3000);
                return;
            }
            if (monitorProcess == null || monitorProcess.HasExited)
            {
                MessageBox.Show("请先点击“开始”建立 KNX USB 连接。", "KNX Monitor",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string command = line.StartsWith("READ|", StringComparison.OrdinalIgnoreCase)
                ? "READ" : "WRITE";
            if (!monitorReady)
            {
                pendingGroupCommand = line;
                SetOperationStatus(
                    "等待 KNX USB 连接就绪，连接后发送 " + command, 3000);
                return;
            }
            if (groupCommandPending)
            {
                pendingGroupCommand = line;
                SetOperationStatus(
                    "上一条命令未完成，已排队 " + command, 3000);
                return;
            }
            groupCommandPending = true;
            try
            {
                monitorProcess.StandardInput.WriteLine(line);
                monitorProcess.StandardInput.Flush();
                SetOperationStatus(operationText, 1500);
            }
            catch (Exception error)
            {
                groupCommandPending = false;
                status.Text = "发送命令失败: " + error.Message;
            }
        }

        private bool StartMonitor()
        {
            if (monitorProcess != null && !monitorProcess.HasExited)
            {
                return true;
            }
            try
            {
                monitorReady = false;
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = javaExe;
                info.Arguments = "-cp \"" + classPath + "\" CalimeroGroupMonitor \""
                    + usbDevice + "\" \"" + toolAddress + "\"";
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                info.RedirectStandardOutput = true;
                info.RedirectStandardError = true;
                info.RedirectStandardInput = true;
                info.WorkingDirectory = Path.GetDirectoryName(typeof(MainForm).Assembly.Location);
                monitorProcess = new Process();
                monitorProcess.StartInfo = info;
                monitorProcess.OutputDataReceived += OnOutput;
                monitorProcess.ErrorDataReceived += OnError;
                monitorProcess.Exited += OnExited;
                monitorProcess.EnableRaisingEvents = true;
                monitorProcess.Start();
                monitorProcess.BeginOutputReadLine();
                monitorProcess.BeginErrorReadLine();
                status.Text = "正在连接 " + usbDevice;
                return true;
            }
            catch (Exception error)
            {
                status.Text = "启动失败";
                if (String.IsNullOrEmpty(pendingProgrammingAction))
                {
                    MessageBox.Show(error.Message, "KNX Monitor", MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                monitorProcess = null;
                monitorReady = false;
                return false;
            }
        }

        private void StopMonitor(string finalStatus = null)
        {
            if (monitorProcess == null)
            {
                monitorReady = false;
                pendingGroupCommand = null;
                groupCommandPending = false;
                if (finalStatus != null) status.Text = finalStatus;
                return;
            }
            try
            {
                if (!monitorProcess.HasExited)
                {
                    monitorProcess.Kill();
                    monitorProcess.WaitForExit(3000);
                }
            }
            catch (Exception)
            {
            }
            monitorProcess = null;
            monitorReady = false;
            pendingGroupCommand = null;
            groupCommandPending = false;
            status.Text = finalStatus ?? "已停止";
        }

        private void SendGroupLine(string line)
        {
            if (monitorProcess == null || monitorProcess.HasExited)
                throw new InvalidOperationException("KNX USB 连接不存在");
            monitorProcess.StandardInput.WriteLine(line);
            monitorProcess.StandardInput.Flush();
        }

        private void OnExited(object sender, EventArgs args)
        {
            BeginInvoke(new Action(delegate
            {
                // A stopped process may report its exit after the next session starts.
                if (sender != monitorProcess) return;
                monitorProcess = null;
                monitorReady = false;
                pendingGroupCommand = null;
                groupCommandPending = false;
                if (!String.IsNullOrEmpty(pendingProgrammingAction))
                {
                    FailProgramming("KNX USB 连接进程已退出");
                    return;
                }
                status.Text = "连接已停止";
            }));
        }

        private void OnError(object sender, DataReceivedEventArgs args)
        {
            if (String.IsNullOrWhiteSpace(args.Data))
            {
                return;
            }
            string message = args.Data;
            BeginInvoke(new Action(delegate
            {
                if (sender != monitorProcess) return;
                if (!String.IsNullOrEmpty(pendingProgrammingAction) && !monitorReady)
                {
                    FailProgramming("启动/连接错误: " + message);
                    return;
                }
                status.Text = message;
            }));
        }

        private void OnOutput(object sender, DataReceivedEventArgs args)
        {
            if (String.IsNullOrWhiteSpace(args.Data))
            {
                return;
            }
            string[] fields = args.Data.Split('|');
            if (fields.Length > 0 && fields[0] == "READY")
            {
                BeginInvoke(new Action(delegate
                {
                    if (sender != monitorProcess) return;
                    monitorReady = true;
                    hostStatus.Text = "DUT USB " + fields[1] + " / Tool " + fields[2];
                    operationStatusHoldUntil = DateTime.MinValue;
                    status.Text = "监听中";
                    if (!String.IsNullOrEmpty(pendingProgrammingAction))
                    {
                        SendProgrammingCommand();
                    }
                    else if (!String.IsNullOrEmpty(pendingGroupCommand))
                    {
                        string pending = pendingGroupCommand;
                        pendingGroupCommand = null;
                        try
                        {
                            groupCommandPending = true;
                            SendGroupLine(pending);
                            status.Text = "连接就绪，已发送待发命令";
                        }
                        catch (Exception error)
                        {
                            status.Text = "待发命令发送失败: " + error.Message;
                        }
                    }
                }));
                return;
            }
            if (fields.Length >= 3 && (fields[0] == "INFO" || fields[0] == "INFO-ERROR"))
            {
                BeginInvoke(new Action(delegate
                {
                    if (sender != monitorProcess || pendingProgrammingAction != "INFO"
                        || fields[1] != infoRequest || preflight == null) return;
                    if (fields[0] == "INFO-ERROR") { FailProgramming(fields[2]); return; }
                    if (fields.Length < 6 || fields[2] != pendingProgrammingAddress)
                    {
                        FailProgramming("响应与目标不一致");
                        return;
                    }
                    string mode = fields[5] == "1" ? "开启" : fields[5] == "0" ? "关闭" : "未知";
                    string message = fields[2] + "    DD0 " + fields[3] + "    厂商 "
                        + (fields[4] == "?" ? "未知" : fields[4]) + "    编程模式 " + mode;
                    preflight.ShowDevice(message, false, fields[3], fields[4], fields);
                    CompleteProgramming(message);
                }));
                return;
            }
            if (fields.Length >= 4 && fields[0] == "READ-RESULT")
            {
                BeginInvoke(new Action(delegate
                {
                    FinishGroupCommand();
                    SetOperationStatus(
                        "读取 " + fields[1] + " " + fields[2]
                        + " = " + fields[3], 3000);
                }));
                return;
            }
            if (fields.Length >= 4 && fields[0] == "TX")
            {
                BeginInvoke(new Action(delegate
                {
                    FinishGroupCommand();
                    SetOperationStatus(
                        "已写入 " + fields[1] + " " + fields[2]
                        + " = " + fields[3], 3000);
                }));
                return;
            }
            if (fields.Length >= 5 && fields[0] == "PROGMODE")
            {
                string responseAction = fields[4];
                string before = fields[2];
                string after = fields[3];
                string target = fields[1];
                BeginInvoke(new Action(delegate
                {
                    if (!String.IsNullOrEmpty(pendingProgrammingAction)
                        && responseAction == pendingProgrammingAction)
                    {
                        bool confirmed = pendingProgrammingAction == "TOGGLE"
                            ? before != after
                            : after == pendingProgrammingExpectedState;
                        if (!confirmed)
                        {
                            FailProgramming(
                                "PID54 回读不一致: " + before + " -> " + after);
                            return;
                        }
                        CompleteProgramming(
                            target + " 编程模式 = "
                            + (after == "1" ? "ON" : "OFF")
                            + "，PID54: " + before + " -> " + after
                            + "，操作 " + responseAction);
                        return;
                    }
                    SetOperationStatus(
                        fields[1] + " 编程模式 = "
                        + (fields[3] == "1" ? "ON" : "OFF")
                        + "，PID54: " + fields[2] + " -> " + fields[3]
                        + "，操作 " + fields[4], 3000);
                }));
                return;
            }
            if (fields.Length >= 3 && fields[0] == "RESTART")
            {
                string target = fields[1];
                string result = fields[2];
                BeginInvoke(new Action(delegate
                {
                    if (pendingProgrammingAction == "RESTART")
                    {
                        CompleteProgramming("A_Restart " + target + "：" + result);
                        return;
                    }
                    SetOperationStatus("A_Restart " + target + "：" + result, 3000);
                }));
                return;
            }
            if (fields.Length >= 2 && fields[0] == "ERROR")
            {
                string message = String.Join("|", fields, 1, fields.Length - 1);
                BeginInvoke(new Action(delegate
                {
                    if (sender != monitorProcess) return;
                    FinishGroupCommand();
                    if (!String.IsNullOrEmpty(pendingProgrammingAction))
                    {
                        FailProgramming("总线返回错误: " + message);
                        return;
                    }
                    SetOperationStatus("总线操作错误: " + message, 5000);
                }));
                return;
            }
            if (fields.Length < 8 || fields[0] != "GROUP")
            {
                return;
            }
            long milliseconds = 0;
            Int64.TryParse(fields[1], out milliseconds);
            MonitorRow row = new MonitorRow();
            row.Number = ++sequence;
            row.Time = milliseconds > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds)
                    .LocalDateTime.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)
                : DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
            row.Service = fields[2];
            row.Priority = fields[3];
            row.Source = fields[4];
            row.Destination = fields[5];
            row.Hop = fields[6];
            row.Payload = fields[7];
            row.Dpt = Convert.ToString(dpt.Text);
            ResolveNames(row);
            EnqueueRow(row);
        }

        private void EnqueueRow(MonitorRow row)
        {
            pendingRows.Enqueue(row);
            if (Interlocked.CompareExchange(ref rowFlushPosted, 1, 0) != 0)
            {
                return;
            }
            PostRowFlush();
        }

        private void PostRowFlush()
        {
            if (IsDisposed || !IsHandleCreated)
            {
                Interlocked.Exchange(ref rowFlushPosted, 0);
                return;
            }
            BeginInvoke(new Action(delegate
            {
                if (groupCommandPending)
                {
                    Interlocked.Exchange(ref rowFlushPosted, 0);
                    return;
                }
                try
                {
                    grid.SuspendLayout();
                    int count = 0;
                    MonitorRow pending;
                    while (count < 100 && pendingRows.TryDequeue(out pending))
                    {
                        rows.Add(pending);
                        if (Matches(pending, search.Text))
                        {
                            AddGridRow(pending);
                        }
                        count++;
                    }
                    if (DateTime.UtcNow >= operationStatusHoldUntil)
                    {
                        status.Text = "监听中 · " + rows.Count + " 条";
                    }
                }
                finally
                {
                    grid.ResumeLayout();
                    Interlocked.Exchange(ref rowFlushPosted, 0);
                    if (!pendingRows.IsEmpty)
                    {
                        EnqueueRowFlushOnly();
                    }
                }
            }));
        }

        private void SetOperationStatus(string text, int holdMilliseconds)
        {
            status.Text = text;
            operationStatusHoldUntil =
                DateTime.UtcNow.AddMilliseconds(holdMilliseconds);
        }

        private void FinishGroupCommand()
        {
            groupCommandPending = false;
            if (!String.IsNullOrEmpty(pendingGroupCommand))
            {
                string next = pendingGroupCommand;
                pendingGroupCommand = null;
                try
                {
                    groupCommandPending = true;
                    SendGroupLine(next);
                    SetOperationStatus("已发送排队命令", 1500);
                    return;
                }
                catch (Exception error)
                {
                    groupCommandPending = false;
                    SetOperationStatus("排队命令发送失败: " + error.Message, 5000);
                }
            }
            if (!pendingRows.IsEmpty)
            {
                EnqueueRowFlushOnly();
            }
        }

        private void EnqueueRowFlushOnly()
        {
            if (Interlocked.CompareExchange(ref rowFlushPosted, 1, 0) != 0)
            {
                return;
            }
            PostRowFlush();
        }

        private bool Matches(MonitorRow row, string term)
        {
            if (String.IsNullOrWhiteSpace(term))
            {
                return true;
            }
            string all = row.Number + " " + row.Time + " " + row.Service + " "
                + row.Priority + " " + row.Source + " " + row.SourceName + " "
                + row.Destination + " " + row.DestinationName + " "
                + row.ObjectNumber + " " + row.ObjectName + " "
                + row.Hop + " " + row.Payload;
            return all.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void AddGridRow(MonitorRow row)
        {
            string selectedDpt = String.IsNullOrWhiteSpace(row.Dpt)
                ? Convert.ToString(dpt.Text) : row.Dpt;
            int index = grid.Rows.Add(
                row.Number,
                row.Time,
                row.Service,
                row.Priority,
                row.Source,
                row.SourceName,
                row.Destination,
                row.DestinationName,
                row.ObjectNumber,
                row.ObjectName,
                row.Hop,
                row.Payload,
                selectedDpt,
                DptDecoder.Decode(selectedDpt, row.Payload));
            if (index >= 0)
            {
                grid.FirstDisplayedScrollingRowIndex = index;
            }
        }

        private void RebuildGrid()
        {
            grid.Rows.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                if (Matches(rows[i], search.Text))
                {
                    AddGridRow(rows[i]);
                }
            }
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == Keys.F7)
            {
                ShowQuickSend();
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        private void ClearRows()
        {
            MonitorRow ignored;
            while (pendingRows.TryDequeue(out ignored)) { }
            rows.Clear();
            sequence = 0;
            grid.Rows.Clear();
            operationStatusHoldUntil = DateTime.MinValue;
            status.Text = monitorProcess == null || monitorProcess.HasExited
                ? "已清除 · 未连接"
                : monitorReady ? "已清除 · 监听中" : "已清除 · 连接中";
        }

        private void SaveRows()
        {
            SaveFileDialog dialog = new SaveFileDialog();
            dialog.Filter = "CSV (*.csv)|*.csv";
            dialog.FileName = "KNX-Group-Monitor-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv";
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }
            StringBuilder csv = new StringBuilder();
            csv.AppendLine("编号,时间,服务,优先级,源地址,目标地址,跳数,原始数据,DPT,解码值");
            csv.Clear();
            csv.AppendLine("Number,Time,Service,Priority,Source,SourceName,Destination,DestinationName,Object,Hop,Payload,DPT,Decoded");
            for (int i = 0; i < rows.Count; i++)
            {
                MonitorRow row = rows[i];
                string selectedDpt = String.IsNullOrWhiteSpace(row.Dpt)
                    ? Convert.ToString(dpt.Text) : row.Dpt;
                string[] values = new string[] {
                    row.Number.ToString(CultureInfo.InvariantCulture),
                    row.Time,
                    row.Service,
                    row.Priority,
                    row.Source,
                    row.SourceName,
                    row.Destination,
                    row.DestinationName,
                    row.ObjectNumber,
                    row.ObjectName,
                    row.Hop,
                    row.Payload,
                    selectedDpt,
                    DptDecoder.Decode(selectedDpt, row.Payload)
                };
                for (int j = 0; j < values.Length; j++)
                {
                    if (j > 0) csv.Append(',');
                    csv.Append('"');
                    csv.Append(values[j].Replace("\"", "\"\""));
                    csv.Append('"');
                }
                csv.AppendLine();
            }
            File.WriteAllText(dialog.FileName, csv.ToString(), new UTF8Encoding(true));
            status.Text = "已保存 " + dialog.FileName;
        }
    }

    internal sealed class QuickSendForm : Form
    {
        private readonly List<QuickSendItem> items;
        private readonly Dictionary<string, GaInfo> groupMap;
        private readonly Action<QuickSendItem> sendAction;
        private readonly Action<QuickSendItem> readAction;
        private readonly DataGridView grid;
        private readonly TextBox nameInput;
        private readonly ComboBox gaInput;
        private readonly ComboBox dptInput;
        private readonly TextBox valueInput;
        private readonly ToolStripStatusLabel status;
        private bool updatingGroupLookup;
        private string lastAutoName;
        private string currentProfilePath;
        private readonly ProjectShortcuts project;

        public QuickSendForm(
            List<QuickSendItem> items,
            Dictionary<string, GaInfo> groupMap,
            QuickSendItem suggestion,
            Action<QuickSendItem> sendAction,
            Action<QuickSendItem> readAction,
            ProjectShortcuts project=null)
        {
            this.items = items ?? new List<QuickSendItem>();
            this.groupMap = groupMap;
            this.sendAction = sendAction;
            this.readAction = readAction;
            this.project=project;
            if(project!=null)Font=new Font("Microsoft YaHei UI",9.5F);

            Text = "快捷发送";
            Width = 1040;
            Height = 620;
            MinimumSize = new Size(820, 460);
            StartPosition = FormStartPosition.CenterParent;
            ShowIcon = false;

            Label header = new Label();
            header.Text = "组地址可下拉或按地址/名称搜索，选中后自动带出名称和 DPT。";
            header.Dock = DockStyle.Fill;
            header.TextAlign = ContentAlignment.MiddleLeft;
            header.Padding = new Padding(10, 4, 10, 4);
            header.BackColor = Color.FromArgb(245, 247, 250);

            grid = new DataGridView();
            grid.Dock = DockStyle.Fill;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.RowHeadersVisible = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = false;
            grid.EditMode = DataGridViewEditMode.EditOnEnter;
            grid.RowTemplate.Height = 30;
            if(project!=null){
                grid.EnableHeadersVisualStyles=false;
                grid.ColumnHeadersHeight=34;
                grid.ColumnHeadersDefaultCellStyle.BackColor=Color.FromArgb(224,236,240);
                grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(204,236,232);
                grid.DefaultCellStyle.SelectionForeColor=Color.FromArgb(20,50,65);
                grid.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(246,249,250);
                grid.GridColor=Color.FromArgb(214,227,232);
                grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            }

            DataGridViewTextBoxColumn nameColumn =
                new DataGridViewTextBoxColumn();
            nameColumn.Name = "name";
            nameColumn.HeaderText = "名称";
            nameColumn.FillWeight = project==null?130:265;
            grid.Columns.Add(nameColumn);

            DataGridViewTextBoxColumn addressColumn =
                new DataGridViewTextBoxColumn();
            addressColumn.Name = "address";
            addressColumn.HeaderText = "组地址";
            addressColumn.FillWeight = 80;
            grid.Columns.Add(addressColumn);

            DataGridViewTextBoxColumn dptColumn =
                new DataGridViewTextBoxColumn();
            dptColumn.Name = "dpt";
            dptColumn.HeaderText = "DPT";
            dptColumn.FillWeight = 65;
            grid.Columns.Add(dptColumn);

            DataGridViewTextBoxColumn valueColumn =
                new DataGridViewTextBoxColumn();
            valueColumn.Name = "value";
            valueColumn.HeaderText = "发送值";
            valueColumn.FillWeight = 95;
            grid.Columns.Add(valueColumn);

            DataGridViewButtonColumn readColumn =
                new DataGridViewButtonColumn();
            readColumn.Name = "read";
            readColumn.HeaderText = "操作";
            readColumn.Text = "读取";
            readColumn.UseColumnTextForButtonValue = false;
            readColumn.FillWeight = 52;
            grid.Columns.Add(readColumn);

            DataGridViewButtonColumn sendColumn =
                new DataGridViewButtonColumn();
            sendColumn.Name = "send";
            sendColumn.HeaderText = "操作";
            sendColumn.Text = "发送";
            sendColumn.UseColumnTextForButtonValue = false;
            sendColumn.FillWeight = 52;
            grid.Columns.Add(sendColumn);

            DataGridViewButtonColumn deleteColumn =
                new DataGridViewButtonColumn();
            deleteColumn.Name = "delete";
            deleteColumn.HeaderText = "删除";
            deleteColumn.Text = "删除";
            deleteColumn.UseColumnTextForButtonValue = true;
            deleteColumn.FillWeight = 50;
            grid.Columns.Add(deleteColumn);
            if(project!=null)deleteColumn.Visible=false;
            grid.Columns.Add(new DataGridViewTextBoxColumn{Name="permission",HeaderText="权限",FillWeight=56,ReadOnly=true});

            for (int i = 0; i < 4; i++)
            {
                grid.Columns[i].ReadOnly = false;
            }
            grid.Columns["read"].ReadOnly = true;
            grid.Columns["send"].ReadOnly = true;
            grid.Columns["delete"].ReadOnly = true;
            grid.CellBeginEdit += delegate(object sender, DataGridViewCellCancelEventArgs args)
            {
                if (args.ColumnIndex >= 4)
                {
                    args.Cancel = true;
                }
            };
            grid.CellEndEdit += GridCellEndEdit;
            grid.CellContentClick += GridCellContentClick;

            FlowLayoutPanel editor = new FlowLayoutPanel();
            editor.Dock = DockStyle.Fill;
            editor.WrapContents = false;
            editor.AutoScroll = true;
            editor.Padding = new Padding(8, 5, 8, 3);
            editor.BackColor = Color.FromArgb(248, 249, 251);

            nameInput = new TextBox();
            nameInput.Width = 170;
            nameInput.Margin = new Padding(3, 7, 10, 3);
            gaInput = new ComboBox();
            gaInput.DropDownStyle = ComboBoxStyle.DropDown;
            gaInput.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            gaInput.AutoCompleteSource = AutoCompleteSource.ListItems;
            gaInput.Width = 350;
            gaInput.Margin = new Padding(3, 6, 10, 3);
            string[] groupAddresses = new string[groupMap.Count];
            groupMap.Keys.CopyTo(groupAddresses, 0);
            Array.Sort(groupAddresses, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < groupAddresses.Length; i++)
            {
                GaInfo info;
                if (!groupMap.TryGetValue(groupAddresses[i], out info)) continue;
                GaChoice choice = new GaChoice();
                choice.Address = groupAddresses[i];
                choice.Display = groupAddresses[i] + " · " + DisplayName(info);
                gaInput.Items.Add(choice);
            }
            dptInput = new ComboBox();
            dptInput.DropDownStyle = ComboBoxStyle.DropDown;
            dptInput.Width = 90;
            dptInput.Margin = new Padding(3, 6, 10, 3);
            dptInput.Items.AddRange(new object[] {
                "1.001", "1.002", "1.005", "1.017", "1.024",
                "2.001", "2.002", "3.007",
                "5.001", "5.010", "7.001", "8.001", "9.001",
                "9.004", "9.007", "12.001", "13.001", "14.056",
                "17.001", "18.001", "20.102"
            });
            dptInput.Text = "1.001";
            valueInput = new TextBox();
            valueInput.Width = 110;
            valueInput.Margin = new Padding(3, 7, 10, 3);
            valueInput.Text = "0";

            Button addButton = new Button();
            addButton.Text = "添加";
            addButton.AutoSize = true;
            addButton.Margin = new Padding(3, 4, 3, 3);
            addButton.Click += delegate { AddItemFromEditor(); };
            Button saveButton = new Button();
            saveButton.Text = "保存";
            saveButton.AutoSize = true;
            saveButton.Margin = new Padding(3, 4, 3, 3);
            saveButton.Click += delegate
            {
                if (SaveItems())
                {
                    status.Text = "已保存：" + QuickSendStore.DefaultPath;
                }
            };
            valueInput.KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode != Keys.Enter) return;
                AddItemFromEditor();
                args.SuppressKeyPress = true;
            };
            gaInput.TextChanged += delegate { FillFromGroupMap(); };
            gaInput.SelectedIndexChanged += delegate { FillFromGroupMap(); };
            gaInput.Leave += delegate { FillFromGroupMap(); };
            gaInput.KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode != Keys.Enter) return;
                GaChoice match = FindGaChoice(gaInput.Text);
                if (match == null) return;
                gaInput.SelectedItem = match;
                FillFromGroupMap();
                args.SuppressKeyPress = true;
            };

            editor.Controls.Add(MakeFieldLabel("名称"));
            editor.Controls.Add(nameInput);
            editor.Controls.Add(MakeFieldLabel("组地址"));
            editor.Controls.Add(gaInput);
            editor.Controls.Add(MakeFieldLabel("DPT"));
            editor.Controls.Add(dptInput);
            editor.Controls.Add(MakeFieldLabel("发送值"));
            editor.Controls.Add(valueInput);
            editor.Controls.Add(addButton);
            editor.Controls.Add(saveButton);

            FlowLayoutPanel profileBar = new FlowLayoutPanel();
            profileBar.Dock = DockStyle.Fill;
            profileBar.WrapContents = false;
            profileBar.AutoScroll=true;
            profileBar.Padding = new Padding(8, 5, 8, 3);
            profileBar.BackColor = Color.FromArgb(236, 240, 245);
            Button saveConfigButton = MakeProfileButton("保存配置");
            Button overwriteConfigButton = MakeProfileButton("覆盖配置");
            Button loadConfigButton = MakeProfileButton("载入配置");
            Button exportConfigButton = MakeProfileButton("导出配置");
            Button importConfigButton = MakeProfileButton("导入配置");
            saveConfigButton.Click += delegate { SaveProfile(); };
            overwriteConfigButton.Click += delegate { OverwriteProfile(); };
            loadConfigButton.Click += delegate { LoadProfile(); };
            exportConfigButton.Click += delegate { ExportProfile(); };
            importConfigButton.Click += delegate { ImportProfile(); };
            if(project==null){
                var generate=MakeProfileButton("从工程生成…");
                generate.Click+=delegate{OpenProject();};
                profileBar.Controls.Add(generate);
                profileBar.Controls.Add(saveConfigButton);
                profileBar.Controls.Add(overwriteConfigButton);
                profileBar.Controls.Add(loadConfigButton);
                profileBar.Controls.Add(importConfigButton);
            }
            else{
                Text="工程快捷项  ·  "+Path.GetFileName(project.FileName);
                header.Text=project.Application+"   ·   "+(project.Address??"未分配个体地址")+"   ·   "+
                    project.ObjectCount+" 个绑定对象    "+items.Count+" 个快捷项    已排除 "+project.Inactive.Count+" 个非活动或未匹配的引用";
                var excluded=MakeProfileButton("查看排除项");
                excluded.Enabled=project.Inactive.Count>0;
                excluded.Click+=delegate{
                    using(var list=new Form{Text="未纳入的工程引用",Width=720,Height=460,StartPosition=FormStartPosition.CenterParent}){
                        list.Controls.Add(new TextBox{Text=String.Join("\r\n",project.Inactive),Multiline=true,ReadOnly=true,
                            ScrollBars=ScrollBars.Both,WordWrap=false,Dock=DockStyle.Fill});
                        list.ShowDialog(this);
                    }
                };
                profileBar.Controls.Add(excluded);
                editor.Visible=false;
            }
            profileBar.Controls.Add(exportConfigButton);

            StatusStrip statusStrip = new StatusStrip();
            status = new ToolStripStatusLabel();
            status.Spring = true;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.Text = "双击名称、组地址、DPT 或发送值可直接修改。";
            statusStrip.Items.Add(status);

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 5;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, project==null?64f:0f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(header, 0, 0);
            root.Controls.Add(profileBar, 0, 1);
            root.Controls.Add(editor, 0, 2);
            root.Controls.Add(grid, 0, 3);
            root.Controls.Add(statusStrip, 0, 4);
            Controls.Add(root);

            FillEditor(suggestion);
            RenderItems();
            if(project!=null)status.Text="工程临时列表，不覆盖手工配置。读取和发送会访问组地址，请先核对总线。";
        }

        private ProjectShortcuts.Instance ChooseInstance(List<ProjectShortcuts.Instance> choices)
        {
            using(var picker=new Form{Text="选择工程设备",Width=740,Height=370,StartPosition=FormStartPosition.CenterParent}){
                var list=new ListBox{Dock=DockStyle.Fill,HorizontalScrollbar=true};
                foreach(var choice in choices)list.Items.Add(choice);
                var ok=new Button{Dock=DockStyle.Bottom,Text="生成所选设备的快捷项",Height=38,Enabled=false,DialogResult=DialogResult.OK};
                list.SelectedIndexChanged+=delegate{ok.Enabled=list.SelectedIndex>=0;};
                picker.Controls.Add(list);picker.Controls.Add(ok);picker.AcceptButton=ok;
                return picker.ShowDialog(this)==DialogResult.OK?list.SelectedItem as ProjectShortcuts.Instance:null;
            }
        }
        private void OpenProject()
        {
            using(var dialog=new OpenFileDialog{Title="从已保存的工程生成快捷项",Filter="KNX 工程|*.knxwork;*.knxproj"}){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                OpenProjectPath(dialog.FileName);
            }
        }
        internal void OpenProjectPath(string file)
        {
            try{
                var generated=ProjectShortcuts.Load(file,ChooseInstance);
                if(generated==null)return;
                using(var w=new QuickSendForm(generated.Items,groupMap,null,sendAction,readAction,generated))
                    w.ShowDialog(this);
            }catch(Exception ex){MessageBox.Show(this,ex.Message,"工程快捷项",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }

        private static Label MakeFieldLabel(string text)
        {
            Label label = new Label();
            label.Text = text;
            label.AutoSize = true;
            label.Margin = new Padding(3, 10, 3, 3);
            return label;
        }

        private static Button MakeProfileButton(string text)
        {
            Button button = new Button();
            button.Text = text;
            button.AutoSize = true;
            button.Margin = new Padding(3, 3, 8, 3);
            return button;
        }

        private void SaveProfile()
        {
            Directory.CreateDirectory(QuickSendStore.ProfilesDirectory);
            SaveFileDialog dialog = new SaveFileDialog();
            dialog.Title = "保存快捷发送配置";
            dialog.Filter = "快捷发送配置 (*.xml)|*.xml|所有文件 (*.*)|*.*";
            dialog.InitialDirectory = QuickSendStore.ProfilesDirectory;
            dialog.FileName = "快捷发送配置.xml";
            dialog.OverwritePrompt = true;
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                QuickSendStore.Save(dialog.FileName, items);
                currentProfilePath = dialog.FileName;
                status.Text = "已保存配置："
                    + Path.GetFileNameWithoutExtension(dialog.FileName);
            }
            catch (Exception error)
            {
                MessageBox.Show(
                    "保存配置失败：" + error.Message,
                    "快捷发送",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void OverwriteProfile()
        {
            if (String.IsNullOrWhiteSpace(currentProfilePath))
            {
                SaveProfile();
                return;
            }
            DialogResult answer = MessageBox.Show(
                "用当前快捷项覆盖配置“"
                + Path.GetFileNameWithoutExtension(currentProfilePath)
                + "”吗？",
                "快捷发送",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;
            try
            {
                QuickSendStore.Save(currentProfilePath, items);
                status.Text = "已覆盖配置："
                    + Path.GetFileNameWithoutExtension(currentProfilePath);
            }
            catch (Exception error)
            {
                MessageBox.Show(
                    "覆盖配置失败：" + error.Message,
                    "快捷发送",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void LoadProfile()
        {
            Directory.CreateDirectory(QuickSendStore.ProfilesDirectory);
            OpenFileDialog dialog = new OpenFileDialog();
            dialog.Title = "载入快捷发送配置";
            dialog.Filter = "快捷发送配置 (*.xml)|*.xml|所有文件 (*.*)|*.*";
            dialog.InitialDirectory = QuickSendStore.ProfilesDirectory;
            dialog.CheckFileExists = true;
            dialog.Multiselect = false;
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            LoadConfiguration(dialog.FileName, "载入");
        }

        private void ExportProfile()
        {
            SaveFileDialog dialog = new SaveFileDialog();
            dialog.Title = "导出快捷发送配置";
            dialog.Filter = "快捷发送配置 (*.xml)|*.xml|所有文件 (*.*)|*.*";
            dialog.FileName = "快捷发送配置.xml";
            dialog.OverwritePrompt = true;
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                QuickSendStore.Save(dialog.FileName, items);
                status.Text = "已导出：" + dialog.FileName;
            }
            catch (Exception error)
            {
                MessageBox.Show(
                    "导出配置失败：" + error.Message,
                    "快捷发送",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void ImportProfile()
        {
            OpenFileDialog dialog = new OpenFileDialog();
            dialog.Title = "导入快捷发送配置";
            dialog.Filter = "快捷发送配置 (*.xml)|*.xml|所有文件 (*.*)|*.*";
            dialog.CheckFileExists = true;
            dialog.Multiselect = false;
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            LoadConfiguration(dialog.FileName, "导入");
        }

        private void LoadConfiguration(string path, string action)
        {
            List<QuickSendItem> loaded;
            try
            {
                loaded = QuickSendStore.Load(path);
            }
            catch (Exception error)
            {
                MessageBox.Show(
                    action + "配置失败：" + error.Message,
                    "快捷发送",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }
            if (items.Count > 0)
            {
                DialogResult answer = MessageBox.Show(
                    action + "配置会替换当前快捷项，是否继续？",
                    "快捷发送",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (answer != DialogResult.Yes) return;
            }
            items.Clear();
            items.AddRange(loaded);
            currentProfilePath = path;
            SaveItems();
            RenderItems();
            status.Text = "已" + action + "配置："
                + Path.GetFileNameWithoutExtension(path)
                + "（" + items.Count + " 条）";
        }

        private void FillEditor(QuickSendItem item)
        {
            if (item == null) return;
            nameInput.Text = item.Name ?? "";
            gaInput.Text = item.Address ?? "";
            dptInput.Text = String.IsNullOrWhiteSpace(item.Dpt)
                ? "1.001" : item.Dpt;
            valueInput.Text = String.IsNullOrWhiteSpace(item.Value)
                ? "0" : item.Value;
            lastAutoName = item.Name;
        }

        private void FillFromGroupMap()
        {
            if (updatingGroupLookup) return;
            string address = CurrentGroupAddress();
            GaInfo info;
            if (!TryFindGroupInfo(address, out info)) return;
            string displayName = DisplayName(info);
            updatingGroupLookup = true;
            try
            {
                if (!String.IsNullOrWhiteSpace(displayName)
                    && (String.IsNullOrWhiteSpace(nameInput.Text)
                        || nameInput.Text == lastAutoName))
                {
                    nameInput.Text = displayName;
                    lastAutoName = displayName;
                }
                if (!String.IsNullOrWhiteSpace(info.Dpt))
                {
                    dptInput.Text = info.Dpt;
                }
            }
            finally
            {
                updatingGroupLookup = false;
            }
        }

        private string CurrentGroupAddress()
        {
            GaChoice choice = gaInput.SelectedItem as GaChoice;
            if (choice != null) return choice.Address;
            return gaInput.Text.Trim();
        }

        private GaChoice FindGaChoice(string term)
        {
            if (String.IsNullOrWhiteSpace(term)) return null;
            string searchText = term.Trim();
            for (int i = 0; i < gaInput.Items.Count; i++)
            {
                GaChoice choice = gaInput.Items[i] as GaChoice;
                if (choice != null
                    && String.Equals(choice.Address, searchText,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return choice;
                }
            }
            for (int i = 0; i < gaInput.Items.Count; i++)
            {
                GaChoice choice = gaInput.Items[i] as GaChoice;
                if (choice != null
                    && choice.Display.IndexOf(searchText,
                        StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return choice;
                }
            }
            return null;
        }

        private bool TryFindGroupInfo(string address, out GaInfo info)
        {
            info = null;
            if (String.IsNullOrWhiteSpace(address)) return false;
            if (groupMap.TryGetValue(address, out info)) return true;
            string slashAddress = address.Replace('.', '/');
            if (groupMap.TryGetValue(slashAddress, out info)) return true;
            string dotAddress = address.Replace('/', '.');
            return groupMap.TryGetValue(dotAddress, out info);
        }

        internal static string DisplayName(GaInfo info)
        {
            if (info == null) return "";
            return String.IsNullOrWhiteSpace(info.Name)
                ? info.ObjectName : info.Name;
        }

        private void AddItemFromEditor()
        {
            FillFromGroupMap();
            QuickSendItem item = new QuickSendItem();
            item.Name = nameInput.Text.Trim();
            item.Address = CurrentGroupAddress();
            item.Dpt = dptInput.Text.Trim();
            item.Value = valueInput.Text.Trim();
            if (String.IsNullOrWhiteSpace(item.Name))
            {
                item.Name = item.Address;
            }
            string error = ValidateItem(item);
            if (error != null)
            {
                MessageBox.Show(error, "快捷发送",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            items.Add(item);
            if (!SaveItems()) return;
            AddGridRow(item);
            status.Text = "已添加：" + item.Name;
            nameInput.Clear();
            gaInput.SelectedIndex = -1;
            gaInput.Text = "";
            dptInput.Text = "1.001";
            valueInput.Text = "0";
            nameInput.Focus();
        }

        private void AddGridRow(QuickSendItem item)
        {
            int index = grid.Rows.Add(
                item.Name,
                item.Address,
                item.Dpt,
                item.Value,
                item.CanRead?"读取":null,
                item.CanWrite?"发送":null,
                "删除",item.Permission);
            grid.Rows[index].Tag = item;
            var row=grid.Rows[index];
            if(item.Generated){
                row.Cells["address"].ReadOnly=row.Cells["dpt"].ReadOnly=true;
                row.Cells["value"].ReadOnly=!item.CanWrite;
                row.Cells["name"].ReadOnly=project!=null;
                row.Cells["name"].ToolTipText=item.Application+"  "+item.Reference;
                if(!item.CanRead)row.Cells["read"]=UnavailableCell();
                if(!item.CanWrite)row.Cells["send"]=UnavailableCell();
            }
        }

        private static DataGridViewCell UnavailableCell(){
            var cell=new DataGridViewTextBoxCell{Value="—",ToolTipText="工程对象未启用此操作"};
            cell.Style.Alignment=DataGridViewContentAlignment.MiddleCenter;
            cell.Style.ForeColor=Color.SlateGray;
            return cell;
        }

        private void RenderItems()
        {
            grid.Rows.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                AddGridRow(items[i]);
            }
        }

        private void GridCellContentClick(
            object sender, DataGridViewCellEventArgs args)
        {
            if (args.RowIndex < 0 || args.RowIndex >= grid.Rows.Count || args.ColumnIndex<0) return;
            QuickSendItem item = grid.Rows[args.RowIndex].Tag as QuickSendItem;
            if (item == null) return;
            string column = grid.Columns[args.ColumnIndex].Name;
            if((column=="read" && !item.CanRead) || (column=="send" && !item.CanWrite)){
                status.Text="工程对象未启用此操作。";return;
            }
            if(project!=null && (column=="read" || column=="send")){
                try{project.CheckSource();}
                catch(Exception ex){status.Text=ex.Message;grid.Enabled=false;return;}
            }
            if (column == "read")
            {
                string error = ValidateItem(item, false);
                if (error != null)
                {
                    MessageBox.Show(error, "快捷发送",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                readAction(item);
                status.Text = "已提交读取：" + item.Name
                    + "  " + item.Address + " / " + item.Dpt;
                return;
            }
            if (column == "send")
            {
                string error = ValidateItem(item, true);
                if (error != null)
                {
                    MessageBox.Show(error, "快捷发送",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                sendAction(item);
                status.Text = "已提交发送：" + item.Name
                    + "  " + item.Address + " = " + item.Value;
                return;
            }
            if (column == "delete")
            {
                if(project!=null)return;
                DialogResult answer = MessageBox.Show(
                    "确定删除快捷项“" + item.Name + "”吗？",
                    "快捷发送",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (answer != DialogResult.Yes) return;
                items.Remove(item);
                if (!SaveItems()) return;
                RenderItems();
                status.Text = "已删除：" + item.Name;
            }
        }

        private void GridCellEndEdit(
            object sender, DataGridViewCellEventArgs args)
        {
            if (args.RowIndex < 0 || args.RowIndex >= grid.Rows.Count) return;
            if (args.ColumnIndex < 0 || args.ColumnIndex > 3) return;
            DataGridViewRow row = grid.Rows[args.RowIndex];
            QuickSendItem item = row.Tag as QuickSendItem;
            if (item == null) return;

            string oldName = item.Name;
            string oldAddress = item.Address;
            string oldDpt = item.Dpt;
            string oldValue = item.Value;
            item.Name = Convert.ToString(row.Cells["name"].Value).Trim();
            item.Address = Convert.ToString(row.Cells["address"].Value).Trim();
            item.Dpt = Convert.ToString(row.Cells["dpt"].Value).Trim();
            item.Value = Convert.ToString(row.Cells["value"].Value).Trim();
            if (String.IsNullOrWhiteSpace(item.Name))
            {
                item.Name = item.Address;
            }
            string error = ValidateItem(item,!item.Generated);
            if (error != null)
            {
                item.Name = oldName;
                item.Address = oldAddress;
                item.Dpt = oldDpt;
                item.Value = oldValue;
                row.Cells["name"].Value = oldName;
                row.Cells["address"].Value = oldAddress;
                row.Cells["dpt"].Value = oldDpt;
                row.Cells["value"].Value = oldValue;
                MessageBox.Show(error, "快捷发送",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            row.Cells["name"].Value = item.Name;
            if (SaveItems())
            {
                status.Text = "已修改：" + item.Name;
            }
        }

        private bool SaveItems()
        {
            if(project!=null)return true;
            try
            {
                QuickSendStore.Save(items);
                return true;
            }
            catch (Exception error)
            {
                MessageBox.Show(
                    "快捷发送配置保存失败：" + error.Message,
                    "快捷发送",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return false;
            }
        }

        private static string ValidateItem(QuickSendItem item)
        {
            return ValidateItem(item, true);
        }

        private static string ValidateItem(QuickSendItem item, bool requireValue)
        {
            if (String.IsNullOrWhiteSpace(item.Name))
            {
                return "请填写名称。";
            }
            if (!IsValidGroupAddress(item.Address))
            {
                return "组地址格式错误，应为 0/0/1 或 0.0.1。";
            }
            if (!IsValidDpt(item.Dpt))
            {
                return "DPT 格式错误，例如 1.001、5.001、9.001。";
            }
            if(item.Value!=null && item.Value.IndexOfAny(new[]{'\r','\n','|'})>=0)return "发送值含无效分隔符。";
            if (requireValue && String.IsNullOrWhiteSpace(item.Value))
            {
                return "请填写发送值。";
            }
            return null;
        }

        private static bool IsValidGroupAddress(string address)
        {
            if (String.IsNullOrWhiteSpace(address)) return false;
            string[] parts = address.Trim().Split('.', '/');
            if (parts.Length != 3) return false;
            int area;
            int line;
            int device;
            if (!Int32.TryParse(parts[0], NumberStyles.Integer,
                CultureInfo.InvariantCulture, out area)) return false;
            if (!Int32.TryParse(parts[1], NumberStyles.Integer,
                CultureInfo.InvariantCulture, out line)) return false;
            if (!Int32.TryParse(parts[2], NumberStyles.Integer,
                CultureInfo.InvariantCulture, out device)) return false;
            return area >= 0 && area <= 31
                && line >= 0 && line <= 7
                && device >= 0 && device <= 255;
        }

        private static bool IsValidDpt(string dpt)
        {
            if (String.IsNullOrWhiteSpace(dpt)) return false;
            string[] parts = dpt.Trim().Split('.');
            if (parts.Length != 2) return false;
            int main;
            int sub;
            return Int32.TryParse(parts[0], NumberStyles.Integer,
                       CultureInfo.InvariantCulture, out main)
                && Int32.TryParse(parts[1], NumberStyles.Integer,
                       CultureInfo.InvariantCulture, out sub)
                && main > 0 && main <= 999
                && sub >= 0 && sub <= 999;
        }
    }


    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if(Argument(args,"-replay")=="1"){
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try{Application.Run(new RegressionWindow(RegressionWindow.LocateRoot()));}
                catch(Exception error){MessageBox.Show(error.Message,"离线回归");}
                return;
            }
            string java = Argument(args, "-java");
            string classPath = Argument(args, "-classpath");
            string usb = Argument(args, "-usb");
            string tool = Argument(args, "-tool");
            string groupMap = Argument(args, "-groupmap");
            string devices = Argument(args, "-devices");
            if (String.IsNullOrWhiteSpace(usb)) usb = "auto";
            Environment.SetEnvironmentVariable(KitUsbChoice.Variable, usb.Trim());
            if (String.IsNullOrEmpty(tool)) tool = "1.0.65";
            if (String.IsNullOrEmpty(java) || String.IsNullOrEmpty(classPath))
            {
                MessageBox.Show("必须提供 -java 与 -classpath 参数。",
                    "KNX Monitor", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            Dictionary<string, string> deviceNames =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string[] devicePairs = devices.Split(';');
            for (int i = 0; i < devicePairs.Length; i++)
            {
                string pair = devicePairs[i].Trim();
                int separator = pair.IndexOf('=');
                if (separator > 0 && separator + 1 < pair.Length)
                {
                    deviceNames[pair.Substring(0, separator).Trim()] =
                        pair.Substring(separator + 1).Trim();
                }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string file = Argument(args, "-parameterfile");
            bool readOnOpen = Argument(args, "-readparameters") == "1";
            string quickProject=Argument(args,"-quickproject");
            if(quickProject.Length==0 && Argument(args,"-demos")!="1" && Argument(args,"-legacy")!="1"){
                string target="1.1.1";
                foreach(var key in deviceNames.Keys)if(key!=tool){target=key;break;}
                int presetNumber;
                Int32.TryParse(Argument(args,"-preset"),out presetNumber);
                var workspace=new ParameterEditor(java,classPath,target,tool,usb,file){
                    ReadOnOpen=readOnOpen,AutoFull=readOnOpen,StoreOnOpen=Argument(args,"-etsproject"),
                    ChannelsOnOpen=Argument(args,"-channels")=="1",MemoryOnOpen=Argument(args,"-memory"),PresetOnOpen=presetNumber
                };
                Application.Run(workspace);
                return;
            }
            MainForm main = new MainForm(java, classPath, usb, tool, groupMap, deviceNames);
            if(!String.IsNullOrEmpty(quickProject))main.Shown+=delegate{main.ShowQuickSend(quickProject);};
            else if (Argument(args,"-demos")=="1") main.Shown += delegate { main.ShowDemos(); };
            else if (file.Length > 0) main.Shown += delegate {
                int preset;
                Int32.TryParse(Argument(args,"-preset"),out preset);
                main.ShowParameterEditor(file, readOnOpen,Argument(args,"-etsproject"),Argument(args,"-channels")=="1",Argument(args,"-memory"),preset);
            };
            Application.Run(main);
        }

        private static string Argument(string[] args, string name)
        {
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (String.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }
            return "";
        }
    }
}
