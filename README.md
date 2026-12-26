# AmeLauncher

**Zero-MelonLoader · Zero-AMDaemon · Zero-Segatools · 100% Read-Only SDEZ Cartridge Launcher & Native Kernel**  
*by toto*

`AmeLauncher`（**AME-ZERO P8**）是一套面向单人竖屏框体与桌面游玩的轻量原生启动器与硅边界内核。游戏原盘（`Sinmai.exe`、`Assembly-CSharp.dll`、`AMDaemon.NET.dll`、`A000 / option`）保持 **100% 只读零修改**——无需 `amdaemon.exe`、`segatools`、`MelonLoader` 或任何机器码 Inline Hook，解压即玩。

---

## Kernel Architecture (`AME-ZERO P8`)

内核遵循**硅边界（Silicon Boundary）**原则：原版托管层接触外部硬件、加密与机台服务的唯一通道只有两条原生 C ABI——`amdaemon_api`（669 项导出）与 `Cake`（8 项导出）。`ame_kernel.dll`（零 CRT、零外部依赖）在进程首条指令执行前通过 Early APC 落地，用 Mono 官方 `mono_dllmap_insert` 将两条 C ABI 直接映射至内核自身，并在 COM / IAT 边界接管显示交换链、独占音频与 1000 Hz 外设总线。

```mermaid
flowchart TB
    subgraph Desktop["Desktop Concierge · 启动前礼宾与退场守护 (游戏运行期零干预)"]
        UI["AmeLauncher.exe<br/>Windose 20 WebView2 · 谱库 / 手台雷达 / 多卡包 / 渠道配置"]
        SLOT["CartridgeSlot & AssetView<br/>隔离卡槽联接 · 自制谱 A950 副本挂载 · 原盘 0 字节写入"]
        INJ["AmeInjector<br/>CREATE_SUSPENDED + QueueUserAPC(LoadLibraryW)"]
        WD["ame_watchdog.exe<br/>继承进程句柄 · 任意崩溃下自动还原屏幕方向 / 分辨率 / 刷新率"]
        MCP["Read-Only MCP & AmeTrace<br/>QPC 帧步进 / 音频 / HID 边沿只读诊断"]
    end

    subgraph Kernel["ame_kernel.dll · Zero-CRT Silicon Boundary (698 Exports · Zero Inline Hook)"]
        IAT["Loader & Mono Bridge<br/>UnityPlayer IAT · mono_dllmap_insert(amdaemon_api, Cake)"]
        ALLS["AME_ALLS & AME_CAKE<br/>669 amdaemon_api + 8 Cake ABI · ALL.Net PowerOn · AimeDB · 64-Slot Async Backup"]
        EXO["EXOSKELETON-0 · Project Singularity<br/>DXGI Flip Upgrade · Twin-HWND Direct-Scanout 90°/270° Portal · Chronos D3DKMT VBlank"]
        AUD["AudioExo<br/>IMMDevice::Activate VTable · 48kHz 4ms Exclusive WASAPI · Auto Shared Recovery"]
        PULSE["AME_PULSE 1000Hz Peripheral Manifold<br/>Maimoller ADX · SEGA IO4 · 34-Zone UART/Polar Touch · Keyboard Matrix · 4KB Lock-Free SHM"]
        RING["65,536-Slot QPC Telemetry Ring<br/>单调高精度时基 · Present / VBlank / Audio / HID 边沿"]
    end

    subgraph Game["Stock SDEZ Process · 100% Unmodified Read-Only Cartridge"]
        SDEZ["Sinmai.exe + Stock Assembly-CSharp.dll + AMDaemon.NET.dll<br/>原版入场资格、模式、判定窗口与分数结算"]
        RT["AmeRuntime.dll<br/>FastStartupChecks · 并行 80 路 Bundle / XML 预热 · 局内零 GC (CleanupPlan)"]
        FLOW["PageFlow & ModHost<br/>Page / Track / Session 精确生命周期 · 单源零分配判定流"]
        NATIVE["Ame.Api + Ame.Api.Unity<br/>ngo-style · ame-hud · ame-stats · hide-perfect-fx · maimai-pet"]
        LEGACY["SinMod.Api LegacyAdapter<br/>partner-live2d · ngo-plates"]
    end

    UI --> SLOT --> INJ
    INJ == "Early APC (0ms)" ==> IAT
    EXO -. "Inherit Handle" .-> WD
    IAT --> EXO & AUD & ALLS & PULSE
    ALLS <== "C ABI (dllmap)" ==> SDEZ
    EXO <== "DXGI Flip / Portal" ==> SDEZ
    AUD <== "MMDevice VTable" ==> SDEZ
    PULSE <== "JVS / 34-Zone Touch / LED" ==> SDEZ
    IAT == "mono_jit_init_version" ==> RT
    RT <--> SDEZ
    RT --> FLOW --> NATIVE & LEGACY
    EXO & AUD & PULSE & RT --> RING --> MCP
```

### Silicon Boundary Layering

```text
┌──────────────────────────────────────────────────────────────────────────────┐
│ Layer 3 · AmeLauncher.exe (Windose 20 UI · Simai/Maidata 导入 · 34 区手台台架) │
├──────────────────────────────────────────────────────────────────────────────┤
│ Layer 2 · AmeRuntime.dll  (PageFlow 生命周期 · 局内零 GC · Ame.Api 插件宿主)  │
├═══════════════════════ SILICON BOUNDARY (Zero Inline Hook) ══════════════════┤
│ Layer 1 · ame_kernel.dll  (Zero-CRT C++ · clang -ffreestanding /NODEFAULTLIB)│
│   ├─ Singularity Portal : 竖屏显示器临时切回横屏原生直扫 (Hardware Flip 0 抖动)│
│   ├─ AudioExo WASAPI    : 48 kHz / 4 ms 独占直写 + 设备失效同端点自动恢复      │
│   ├─ AME_PULSE Manifold : 1000 Hz HID 事件线程 · 8 键低电平 JVS + 34 区触控融合│
│   └─ ALLS + Cake Engine : mono_dllmap 接管 669+8 导出 · 私服 / 离线游客双活    │
├──────────────────────────────────────────────────────────────────────────────┤
│ Layer 0 · Stock SDEZ Cartridge (只读原盘 · 零代理 DLL 污染 · 存档独立落盘)     │
└──────────────────────────────────────────────────────────────────────────────┘
```

---

## Architecture Summary

- **只读卡槽挂载**：不向游戏原盘写入文件，不依赖 `MelonLoader` 或 `version.dll / winhttp.dll` 代理；存档、配置、日志、自制谱全部存放在启动器目录下。
- **Singularity 竖屏显示门户**：在守护进程 `ame_watchdog.exe` 就位后将竖置显示器临时切回横屏原生扫描方向，由整数纹素着色器完成 90°/270° 旋转并走 DXGI Flip 交换链输出；支持前台余量充足时提前提交（可在设置中开关），进程退出或异常终止时自动还原桌面方向。
- **WASAPI 独占音频与谱面音频锁相（AudioExo + MusicClock）**：在 `IMMDevice::Activate` 虚表层接管 48 kHz PCM16 独占直写；启用游戏原生同步计时器将谱面时钟锁相至音乐播放进度，配合 480 Hz CRI Atom 服务线程与正解音预延迟排程（`SetPreDelayTime`），消除卡顿后音画漂移与点击音抖动。
- **AME_PULSE 外设总线与实体读卡器**：支持 Maimoller（ADX HID）、SEGA IO4、9 字节串口 34 区触摸屏、Windows 多点触控极坐标 34 区映射与键盘矩阵；内置 Hinata（`aimeio`）实体读卡器轮询与灯光同步，同时支持 20 位 Aime 卡与 FeliCa 卡（Suica / Amusement IC，`FeliCaLookup2`）。
- **跨渠道成绩账本与云端对账补传**：跳过未配置外设探测并以 4 路并行加速登录数据下载；内置跨渠道/离线↔在线统一最佳成绩账本（`ScoreBook`）与补传台账（`ScoreLedger`），离线或中途退出的新高在下次在线登录时自动对账补传，前端支持水鱼 / 落雪双格式 CSV 导入与导出。
- **谱库与自制谱导入**：内置 `SinChart`（`simai / maidata → ma2`）导入 ZIP 或文件夹至隔离 `A950` 曲包，支持定数筛选、B50、列表/星图视图与节拍器。

---

## Bundled Plugins (`dist/mods`)

内置 7 个插件（原生 `Ame.Api` + `SinMod.Api` 兼容层，启动器前端支持真实启停）：

| ID | 契约 | 说明 |
| :--- | :--- | :--- |
| `ngo-style` | `Ame.Api` | Windose 20 像素皮肤、开机动画、过场与选曲界面 |
| `ame-hud` | `Ame.Api` | 局内中心准心环、实时判定偏差条与结算上屏「偏差分布」小窗 |
| `ame-stats` | `Ame.Api` | 局内单源判定采集、双权中心（Tukey Biweight）与本地游玩统计 |
| `hide-perfect-fx` | `Ame.Api` | 隐藏 `CRITICAL / PERFECT` 大特效 |
| `maimai-pet` | `Ame.Api` | 原生 3.1.0 待机页体素像素桌宠叠层（`F9` 呼出 / 收起） |
| `partner-live2d` | `SinMod.Api` | Cubism Core 多图层交叉淡化选曲/结算 Live2D 动态搭档与内存搭档注册 |
| `ngo-plates` | `SinMod.Api` | 动态像素姓名框支持 |

---

## Quick Start

1. 从 [**Releases**](../../releases) 下载最新 `AmeLauncher-P8.zip` 并解压到任意非系统盘目录（如 `D:\AmeLauncher`）。
2. 双击 `AmeLauncher.exe` 进入首次引导页，拖入或选择你本地原版游戏的 `Package` 目录（含 `Sinmai.exe`）。
3. 填入你的服务器地址、Keychip 与 20 位卡号（也可点「随机」生成新卡，或点「稍后填写」直接离线游客开玩）。
4. 点击 **启动游戏**。日常已配置状态下支持 `--play` 直通启动，按住 `Shift` 启动可随时回到管理台。

---

## Repository Structure & Build

```text
amelauncher/
├── api/            # Ame.Api 核心插件契约 (IPlugin, IPluginContext, IVisitContext, IHitFeedback)
├── api-unity/      # Ame.Api.Unity 扩展契约 (INoteJudgements, IKernelStatus, IOverlayHost)
├── native/         # ame_kernel.dll (零 CRT, 698 导出) 与 ame_watchdog.exe C++ 源码
├── runtime/        # AmeRuntime.dll (EarlyInit, PageFlow, FastStartupChecks, ModHost)
├── launcher/       # AmeLauncher.exe (WinForms + WebView2 Windose 20 前端 + 卡带隔离挂载)
├── plugins/        # 原生 Ame.Api 插件源码 (ame-hud, ame-stats, hide-perfect-fx)
├── shared/         # 启动器与运行时共享的包清单、校准、主题与内存预算模型
├── themes/         # JSON 公共主题示例 (tideline)
├── tools/          # AmeCare.py (体检/备份/回滚) · AmeTrace.py · TraceReport.py · AmeStudio.py
├── tests/          # 内核导出、PageFlow、外设边沿、启动状态机与 ModHost 回归测试集
├── ENGINE.md       # 运行时生命周期、内存维护与帧步进技术规范
└── OPERATIONS.md   # 日常体检、帧追踪、自制谱演练与版本恢复手册
```

### Build from Source

环境要求：Windows 10/11 x64、`.NET Framework 4.7.2` Developer Pack / .NET SDK、`LLVM/Clang`（`clang++` + `lld-link`，用于零 CRT 内核编译）。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

构建完成后产物位于 `dist\`，运行预检确认完整性：

```powershell
.\dist\AmeLauncher.exe --doctor | Out-String
```

详细架构边界与诊断指令请参阅 [ENGINE.md](ENGINE.md) 与 [OPERATIONS.md](OPERATIONS.md)。

## License / 许可证

Original project-owned source code and associated documentation: [MIT License](LICENSE). Third-party material is excluded; see [license scope](LICENSE-SCOPE.md) and the existing attribution notices.
