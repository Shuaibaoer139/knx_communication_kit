# KNX Communication Kit

[客户版开发计划](docs/customer-roadmap.md)　·　[设备识别和使用范围](docs/workspace.md)

## 当前版本

双击 **KNX.cmd** 打开「选择设备」。输入线路或物理地址查找设备，首次导入对应的 .knxprod 后可从已识别的设备直接打开匹配配置。也可离线打开工程。点一次 Open 后可在两个页面使用左下读写。主下载菜单只保留全部下载和部分下载。请先阅读[单窗口使用与目标核对](docs/workspace.md)，其中说明了自动编程、可能的改址和实测范围。

下文保留历史入口与开发记录。需要旧版监视器时可用 `scripts\start.ps1 -Preview -Legacy`。

## 工程配置与下载

设备配置页的「开始调试」可持续监听当前 CO、当前文件夹或所有组地址，沿用同一连接读写。点「停止调试」后可继续下载。详见[监视器与配置操作](docs/function-view.md)。

[ETS6 功能调研及差异](docs/ets6-review.md)涵盖多地址关联、设备发送地址、测试目标、CO 标志、DPT、下载卸载与诊断。选中 CO 后可用「设为发送」和「解除选中」管理单个地址。

选中 CO 后点「预置地址…」，可直接编辑各 DPT 对应的默认地址、另存 XML 或将自定义表随本地工程保存。

双击 `OpenPirConfiguration.cmd` 离线打开新版[功能视图](docs/function-view.md)。左侧按功能查看 CO、组地址和已绑定对象的读写操作，中间选择参数页，右侧直接编辑。默认 XML 按 CO、DPT、位数及必要的引用号选择地址。

12 路执行器 31C5 工程可在「参数编辑 → 工程工具 → 通道模板与批量复制」中按通道生成模板，批量预览并应用到本地草稿。详见[通道模板说明](docs/channel-template.md)。

点击「快捷发送 → 从工程生成…」，从 .knxproj 或 .knxwork 中提取当前设备的有效绑定。选中实例后会生成带读写权限的临时列表，不覆盖手工快捷项。参见[工程快捷项与开关通道验证](docs/project-shortcuts.md)。

双击 `OpenRegression.cmd` 或选择主工具的「离线回归」，用 Python 3.11+ 对比已保存的 KNX 报文。可查看帧间隔、按失败项复测并导出 HTML 报告。内置示例保留了 PIR 独立上电后未收到运行报文的失败记录。详见[对比说明](docs/regression-queue.md)。

双击 `OpenDemoWorkbench.cmd`，或在主窗口点「··· → 多产品下载」。支持 11 种台架应用、17 套配置，可按签名工程摘要或在线设备识别。覆盖 Timer、ARED、RS485/232 和 DALI-2。Secure 测试只涉及台架固件的应用数据，未进行安全配对。详见[多产品操作说明](docs/demo-workbench.md)和[台架脚本](test/test_script/README.md)。

在本机用 `scripts/test-abb-demos.ps1 -DatabaseRoot D:\Knx\Code\knx_database_abb` 只做离线检查。依赖 Python 3、lxml、pyelftools、JDK 21 和本项目 runtime.config.json 指定的 Calimero 环境。脚本默认不连接硬件。仅在独立台架确认板卡、固件备份和恢复条件后才可选择实机模式；实机模式会覆盖测试板全部主 Flash，不适合在生产设备运行。

使用「参数编辑 → 工程工具 → 下载、卸载与恢复」，选择完整下载、部分下载或单独卸载应用。单独卸载后应用保持停止。如需马上恢复，先勾选台架确认再点击「恢复本次卸载」。详见 [操作说明](docs/project-download.md) 与 [报文回放队列](docs/regression-queue.md)。

[下载、卸载与部分下载说明](docs/project-download.md) · [完整参数区与差异写入](docs/parameter-transfer.md)

在「参数编辑 → 工程工具」中保存、重开 .knxwork 本地工程，或进入「完整下载与恢复」。此编辑器的在线全量范围为已验证的 PIR 0081-00。原有 PIR 基线重载文档保留历史试验过程。

[PIR 基线重载实测及恢复](docs/pir-full-load.md) · [组地址验证](docs/group-transfer.md)

当前预览版用 `KnxCommissioningPreview.cmd` 启动。可从「参数编辑」进入「本地 ETS」「对象与组地址」及「工程核对」。如需对当前测试工程重新打开界面，使用 `OpenPirWorkbench.cmd`。后者会只读加载 P-0007 并自动读取 1.1.1，不会自动写入。

[开发计划与验收标准](docs/commissioning-roadmap.md) · [只读预检与测试记录](docs/preflight.md)

双击 `KnxCommissioningPreview.cmd` 打开独立预览版。「下载预检」支持离线检查及只读采样。
「参数编辑」支持中文分类树、条件显示、模块独立编辑、草稿保存、[整段读取和差异下载](docs/parameter-transfer.md)。点「对象与组地址」查看工程、在线和草稿绑定，校验并导出逻辑表。详见[操作和实测记录](docs/parameter-editor.md)。
原 `KnxGroupMonitor.cmd` 继续使用原构建目录。

Windows KNX group telegram monitor for GVS 28c2:0010 and LHT 7660:0002 USB interfaces.

The desktop UI is a .NET Framework WinForms executable. KNX USB communication uses the
already verified Calimero 2.6 link stack, so this project does not guess the LHT HID
protocol.

## Features

- receive live group telegrams from the KNX bus;
- show time, service, priority, source, destination, hop count, raw payload and decoded value;
- filter by source, destination, service or payload;
- import the product-specific ETS Group Address XML to show source name, group-object name,
  object number and the mapped DPT;
- search a send target directly by group address, object name or function name;
- toggle the selected device's programming mode by individual address using standard
  Device Object `PID_PROGMODE(54)`, then read back and display the confirmed state;
- send a group READ or WRITE using the selected GA, DPT and typed value;
- save named, reusable send shortcuts (GA + DPT + value) in a persistent
  `quick-sends.xml` file and send any of them with one click;
- show DPT-aware quick-send buttons (switch, percent, temperature, lux, humidity and
  numeric ranges);
- scene quick controls with ETS-style Recall and Learn/Store; the UI exposes scene numbers
  1-64 while the wire value is encoded as DPT17.001 `0-63` or DPT18.001 control byte;
- select common DPTs and decode DPT1/5/7/8/9/17/18/20 values;
- start, stop, clear and export CSV;
- group telegrams only; the monitor does not write ETS parameters, bindings or device memory.

## Requirements

- Windows with .NET Framework 4.x;
- `.NET Framework 64-bit csc.exe`;
- JDK 21;
- Calimero 2.6 jars;
- A supported KNX USB/KBUS interface. `runtime.config.json` can use
  `"usbDevice": "auto"` to select the attached interface automatically, or an explicit
  VID:PID or serial number. With one GVS and one LHT, Open asks which to use.
  The selected model stays fixed across download and monitor restart.
  Keep calimero-patch ahead of the Calimero jars for the LHT local descriptor.

The local machine paths are configured in `runtime.config.json`. ETS and this monitor
cannot own the KNX USB interface at the same time.

Product-specific address names live under `profiles/`. Point `groupMap` in
`runtime.config.json` to that product's exported ETS GA XML. `deviceNames` maps source
individual addresses to device names. Changing products therefore changes the profile
and configuration only; the monitor executable stays unchanged.

## Programming mode

Start the monitor, select or type the target individual address, then use:

- `按编程键`: read the current state and toggle it;
- `进入编程`: write `PID_PROGMODE(54)=1`;
- `退出编程`: write `PID_PROGMODE(54)=0`.
- `A_Restart`: send the standard application-restart service to the selected
  individual address.

Every action reads the property back and the status bar shows the confirmed result.
If the monitor is not running, the programming-mode buttons automatically start the KNX USB
connection, execute the action, and stop the connection afterwards. If the monitor was
already running, it is left running. Startup, command-send, bus-error and readback
failures are reported separately in the status bar.

`A_Restart` uses the same automatic start/stop transaction as the programming-mode
buttons. It is a device command, not a USB-interface restart.

Line protocol:

```text
PROGMODE|READ|1.1.1
PROGMODE|TOGGLE|1.1.1
PROGMODE|WRITE|1.1.1|1
PROGMODE|WRITE|1.1.1|0
RESTART|1.1.1
```

This is a bus write to a standard, optional device property. A device that rejects the
write returns an `ERROR` line; software still cannot physically press a device button when
that device does not implement writable `PID_PROGMODE`.

## Send shortcuts

Open `快捷发送 (F7)` from the main toolbar. Add a shortcut by entering:

- a user-facing name;
- the group address, using either `0/0/1` or `0.0.1`;
- the DPT, for example `1.001`, `5.001` or `9.001`;
- the value to send.

Saved shortcuts appear in a table. `发送` queues that exact WRITE command without changing
the group-address selector at the top. `读取` issues a group READ for the same GA/DPT.
New send-value fields default to `0`. `删除` removes the shortcut. Name, group address,
DPT and value can also be edited directly in the table. Shortcuts are stored next to the
executable in `quick-sends.xml`: adding, editing and deleting save automatically, and the
`保存` button forces an explicit save. Typing a complete group address fills the name and
DPT from the currently loaded ETS Group Address XML; a manually edited name is preserved.

The shortcut set can also be stored as a named configuration:

- `保存配置` writes the current set to `quick-send-configs/<name>.xml`;
- `覆盖配置` overwrites the currently loaded configuration after confirmation;
- `载入配置` selects one of those saved configurations;
- `导出配置` writes the current set to any chosen location;
- `导入配置` loads a set from any chosen XML file.

Loading or importing replaces the current shortcut set after confirmation.

## Run

Double-click `KnxGroupMonitor.cmd`.

Or run:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\start.ps1
```

Rebuild without starting:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1
```

## Layout

```text
src/KnxGroupMonitor/        WinForms desktop UI
src/CalimeroGroupMonitor/   KNX USB receive backend
scripts/                    build and launch scripts
profiles/                   product-specific ETS GA XML files
runtime.config.json         local Java/Calimero/USB settings
build/                      generated binaries and classes (ignored)
```
