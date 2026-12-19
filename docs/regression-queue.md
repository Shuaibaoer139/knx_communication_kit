# 多设备报文回放队列

## 窗口

双击 OpenRegression.cmd，或在主工具栏点击「离线回归」。已编译的窗口只需要 Python 3.11+ 和系统自带的 .NET Framework。打开时自动回放内置示例，不启动 USB、串口或设备下载。更换队列后先选择作为对照的 results.json，再点「运行全部」。可清除对照单独运行。复测只重跑上一批未通过项，其余项单列为未执行。每次运行新建目录，原始结果保留。

内置示例中 PIR 运行状态这一项预期会显示失败。两批记录使用相同的应用 0337/0081/00 和相同的运行状态判定条件。首批使用 14:39 上电后保存的运行状态记录，3 帧之间相隔 30,083 和 30,026 毫秒。第二批使用 14:54 的独立启动跟踪，约 116 秒的窗口内没有匹配的运行报文，设备描述符读取成功 28/82 次。两批供电和调试条件不同。不能据此归因于应用版本。原始证据见[上下电排查](pir-power-cycle.md)。

结果目录中的 report.html 支持按状态筛选、搜索和展开原始值。replay.csv 适合表格分析，results.json 用于下一次对照。comparison.json 区分已移除与本轮未执行项。每项保留输入文件的 SHA-256、设备来源、帧数、数据和相邻间隔。缺版本的旧记录标明版本未知。

## 如何解读

- 通过需要解码和断言都成功。失败表示完整记录与用例要求不符。证据不足表示文件缺失、时间截断、目标不符或解码出错。
- 比较使用同一用例 ID，另核对设备、用例、类型、源地址、组地址和断言。规则变化单列为不可比。版本标注变化、采集条件变化和是否复用相同输入独立记录。没有可验证应用编号时不会宣称已核对版本。
- 运行状态用例只接受本工具保存的 1.1.1 发往 0/0/1 的 30 秒记录。跟踪日志必须能核实设备、绑定、采集窗口、摘要和字段数量。完整窗口内的零帧属于失败。没有结束摘要的记录属于证据不足。

## 命令行

```powershell
python scripts/regression-queue.py tests/recorded/reference.json build/compare/reference
python scripts/regression-queue.py tests/recorded/startup.json build/compare/current --compare build/compare/reference/results.json
python scripts/regression-queue.py tests/recorded/startup.json build/compare/retry --failed build/compare/current/results.json --compare build/compare/reference/results.json
python tests/test_replay.py
```

第二和第三条命令会返回 1，表示回放检出了已知异常。判断运行过程是否完整请同时查看报告。从原始记录重新计算结果时，不使用原有通过标记。

在仓库根目录运行以下命令。只读离线回放不打开 USB，不发送报文。使用 Python 3.11 或更高版本和标准库。

```powershell
python scripts/regression-queue.py tests/recorded/queue.json build/queue/first
python scripts/regression-queue.py tests/recorded/queue.json build/queue/selected --only pir-window-presence
python scripts/regression-queue.py tests/recorded/queue.json build/queue/retry --failed build/queue/first/results.json
```

队列文件只声明用例、设备、版本说明、组地址、输入记录和断言。每项结果保存为单独 JSON，总表为 results.json 和 replay.csv。可检查输入摘要、步骤、时间、解析值、失败位置和原因。若指定 --failed，请使用确有失败项的结果文件。一次执行中某项失败不会终止其他项。

## 用例证据

对照当前开关 EITT 工程时，需注意 A 通道的 P-34 为 1，处于供暖模式。历史开关用例中的 0/1/1 在当前参数下未启用。已通过临时副本验证切换回开关模式后该对象重新启用，详见[工程快捷项核对](project-shortcuts.md)。

- PIR 温控模式仲裁。源记录为 2026-12-12 的 PIR-BF057-RTC-MODE-MAPPING-20261212-233355/result.json，文件内部的 caseId 为 PIR-BF056-RTC-ARBITRATION。只保留 1.1.1 发往 0/6/23 的运行模式帧。逐条从原始载荷解码，目标为 3、1、4、3、1、4、1、3、1。未使用源报告的通过标志，未把缺少时间戳的记录解释成定时验证。
- 12 路开关通道 1。源记录为 run-20261012/batch10.json 的 EITT-SW-18、19、24，只保留 0/1/1 的状态帧和相对时间。按原始计数区间及期望值复核，并增加高低电平交替断言。该记录不含发送者地址，无法独立确认具体样机。
- 两份存档均未提供可用于本次验收的明确设备应用版本，队列明确记录该缺口。输入文件未包含原有判定。实测队列正常时四项均通过。复制输入并改变第一条温控帧后，仅温控用例失败，使用原始输入仅复测失败项后通过。
- 本记录不等同于本次在开关执行器上实际切换负载，也不证明温控控制对象的所有分支。另有 PIR 实机下载、卸载、恢复和部分下载试验，分别保留原始日志和读回数据。
