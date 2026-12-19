# PIR 测试板下载脚本

对象为独立的 STM32G070RB 测试板，地址 1.1.1，工具 1.0.65。命令在仓库根目录使用 PowerShell 7 运行，依赖 runtime.config.json、JDK 21、Calimero 2.6、Python、lxml、pyelftools 和 J-Link Commander。使用前关闭占用接口的工具。所有镜像和本次运行数据保留在本地 build 下。不要分享烧录镜像、调试器转储或证书。

## PIR

- `device-table-contract.json` 记录 PIR 的参数区、三表、加载控制对象及硬件限制。固件构建是参考值，板上原件以本次读取为准。
- `plans/PIR.json` 包含签名工程和下载数据摘要。诊断工具 `tools/PirBenchProbe.java` 只读取设备身份、属性和四段开头。先单独确认当前运行状态对象有设备响应。
- `Invoke-PirBench.ps1` 运行与界面相同的 PirCommission。对 C-FULL 使用下载计划目录中的 target，完整写入已确认的 PIR 工程。切换前的组地址来自当前设备实测。随后按顺序运行 C-PARTIAL、C-RESTORE 和 C-SAME，均使用 0/0/1。仅 P-2 的变化会在 30 秒与 15 秒间切换。预期 C-SAME 不写入。
- 每项都重新校验不可变的 target 摘要。参数为 `-Project <knxproj> -Target <target目录> -CurrentGroup <已核实的地址> -CaseId <用例> -IsolatedPir`。脚本不会自动调整物理供电。发生失败先查看会话日志和当前应用状态。

## 11 款默认配置

1. 运行 `scripts/test-abb-demos.ps1 -DatabaseRoot <数据库仓库>`，保留其 RUN 目录。此命令默认离线。它从对应的 verified.json、签名工程、ELF 和 HEX 生成 11 个产品的 plan、profile.json、demo.bin 和本次类文件，交叉核对应用、订单、内存和数据摘要。不要使用 Full-ETS 子目录替代 Secure 台架工程。旧脚本的 RunOnIsolatedPir 仅适用历史四机型夹具。
2. 在安装目标 PIR 配置并确认亮机后，指定正确的 J-Link 探头。用 Cortex-M0、SWD、1000 kHz 暂停已确认的 PIR，分别保存地址 0x08000000 的 0x20000 字节到本次 RUN 目录的 before-a.bin 和 before-b.bin，然后立即继续运行。确认两次摘要一致、型号和内容为待恢复的 PIR，记录 SHA-256。该步骤是切换 MCU 固件前的恢复保障，与日常 KNX 下载无关。
3. 运行 `test/test_script/tools/Invoke-DemoMatrix.ps1 -RunDirectory <RUN目录> -Probe <探头序号> -RestoreSha256 <原件摘要> -IsolatedPir`。默认接口为 LHT，也可传入 `-Usb 28c2:0010`。可用 Models 指定以逗号分隔的子集。脚本在第一次烧录前重新校验芯片标识、完整镜像和当前 PIR 响应。不要中途拔线或结束进程。
4. 每项先烧录单独匹配的台架镜像，读回校验。只有在线固件身份、应用号、订单和指针与该项一致时才会置位编程模式，确认唯一编程响应并关闭，然后用 KNX 完整下载 4 段。应用重启后读取加载状态、控制块和数据样本，再用 SWD 对照 Flash 全部目标字节、字段与 RAM 运行态。测试不操作实际负载，也不启用或更改安全配置。
5. finally 恢复两份原件中经核对的第一份，检查整片回读、PIR 参数和组地址表、运行态、连续两次心跳间隔。异常中断导致无法自动恢复时，本次 before-a.bin 与 before-b.bin 是人工恢复依据，不要用历史 PIR 镜像覆盖。
6. `python -B test/test_script/tools/report_bench.py <RUN目录> build/pir-bench <报告目录>` 生成 Markdown、结构化结果及脱敏取证包。缺少任意一项实测、恢复或心跳证据时拒绝汇总为通过。
