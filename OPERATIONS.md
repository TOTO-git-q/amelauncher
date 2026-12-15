# AME 本地维护与创作

日常直接打开桌面的 AmeLauncher。它读取当前设置并进入原版入口。刷卡、游客、普通、Freedom、曲目可用性、计分和判定继续由游戏决定。日常游玩无需打开维护工具。需要管理页时按住 Shift 启动。

以下示例在 AME 根目录的 PowerShell 下运行。工具使用 Python 3.10 或更新版的标准库。启动器为图形程序，直接查状态时通过管道读取输出。所有写入型维护请先正常退出游戏和启动器。

## 先确认运行环境

```powershell
.\dist\AmeLauncher.exe --doctor | Out-String
.\dist\AmeLauncher.exe --devices status | Out-String
.\dist\AmeLauncher.exe --library status | Out-String
```

预检只说明本机可读取组件、配置和依赖。音频能否独占、设备会不会在打歌中掉线、服务器是否正常和实际手感仍需运行检验。看到旧特效包不兼容时，保留原件，使用兼容的素材或原版特效。

设备档案由屏幕、音频输出和手台共同匹配。先核对屏幕位置、刷新率、声卡和手台，再用 `--devices capture` 保存当前偏移。自定义的三个参数依次是画面帧、判定帧、触控毫秒。更换硬件后重新核对。恢复该组合的默认行为用 `--devices forget`。不随个人资料迁走设备身份。

## 曲库与草稿

```powershell
.\dist\AmeLauncher.exe --library verify | Out-String
.\dist\AmeLauncher.exe --library show 5001 | Out-String
python -I -B -X utf8 .\tools\AmeStudio.py analyze .\demo
python -I -B -X utf8 .\tools\AmeStudio.py listen .\demo .\listen.html
python -I -B -X utf8 .\tools\AmeStudio.py prepare .\demo .\trial
```

示例中的 5001、demo 与 trial 需换成实际曲号、含 maidata.txt 的创作目录和全新工作目录。优先使用 track.wav 或 track.mp3。试听页把声音放在本地文件中，请按私人作品保管。试听位置用于找段落，不参与游戏判定。先处理超出音频、缺文件和多音源提示。演练目录为独立的离线游客环境。需要创建并立即游玩时用 `rehearse` 取代 `prepare` 并另选空位置。反馈可用 `feedback .\trial .\feedback.json --bar 8 --tag timing --note "检查第八小节"`，仅在本机生成。

确认满意后，再用 `--library import <文件夹或 ZIP 路径>` 导入个人曲库。`--library list` 列出自制谱和收藏的歌曲，`--library verify` 全量复核。`--library favorite <曲号> on` 和 `--library practice <曲号> <难度槽> <小节>` 写入本地收藏和练习位置，读取使用 `--library show <曲号>`。原有游戏成绩保持独立。

同一份谱和音源再次导入时，AME 可补缺失的大小封面，或替换逐字节匹配的 AME 占位图。其他图片和已有资源包会保留。演练反馈中的 `observation` 区分未进歌、进入其他歌曲、仅看到进歌、提前退出和游戏返回完成。

## 查刚才的一帧

```powershell
python -I -B -X utf8 .\tools\AmeTrace.py recent --slow-us 25000
python -I -B -X utf8 .\tools\AmeTrace.py recent --event 45678
python -I -B -X utf8 .\tools\AmeTrace.py capture .\sample
python -I -B -X utf8 .\tools\AmeTrace.py capture .\next --new-only --seconds 300
```

游戏运行时，前两条通过本机 MCP 查询最近达到阈值的更新、Unity 帧或提交，或按实际事件号展开前后测量。后两条分别导出当前环内数据和未来五分钟的数据。导出需要新目录，不会覆盖其它样本。一个读取器对应一局进程，检测到启动器失去游戏或进程改变就停止。内核只保留最近 65,536 个事件，时间跨度随事件密度变化。长时采集最多 30 分钟或 120 万行。没有读到的测量项保留为空。文件只有数字、布尔值、测量类型及少量采集状态，不含录屏、按了哪个键、卡号、账号或服务器信息。

```powershell
python -I -B -X utf8 .\tools\TraceReport.py .\sample\events.jsonl --chart demo-master --setup station2 --automation guest --build v1 --target-hz 60 --result .\baseline.json
python -I -B -X utf8 .\tools\TraceReport.py .\next\events.jsonl --chart demo-master --setup station2 --automation guest --build v2 --target-hz 60 --baseline .\baseline.json --result .\comparison.json
```

请把示例标签换成实际版本、谱面版本与难度、相同设备音画参数及插件组合，避免填入私人标识。用模拟游客操作选 guest，真人操作选 human。对照窗口须覆盖完整演奏且曲序和时长一致。报告区分前后台、开头 20 秒、后半段、长帧连发和接近半速。退出码 2 提示复测，3 表示数据不足，4 表示条件不匹配。保留 capture.json 与原始事件。

`hidReportRate` 按主机累计收到的 HID 报告数计算，多个匹配设备时是汇总值。`headroom` 给出本机物理内存与可提交余量下限、该进程工作集的观察范围。`recent` 的 `memory` 使用长帧前后邻近的真实样本，缺页计数含软缺页，无法单靠它判定硬盘读写。`mainThreadWindows` 保留与该帧交叠的整段主线程 CPU 计时，`overlapUs` 标明重合了多久。证据不完整时请保留空值。

报告中 `presentStarts` 是相邻两次 Present 调用开始的间隔，只计算有效、连续、同一显示路径且调用时长已知的帧。`submit` 是两次调用返回的间隔，`presentCall` 是单次调用耗时。`dxgi.interval` 只采用有效的相邻刷新样本。两次返回的间隔发生变化时，先核对调用起点和刷新样本，再判断是否真的少显示一帧。

`noteMotion.chartSteps` 和 `noteMotion.visualSteps` 分别描述原版取时和绘制位置相邻步长。`targetError` 是与目标帧周期的绝对差，单位为微秒。清理事件 1 表示提交异步卸载，2 表示完整原版流程的同步部分返回，3 表示异步卸载已经完成，4 表示仅执行了原方法中的托管回收。

`failed` 是未成功提交的尝试数，可能包含系统报告的窗口遮挡。`submit` 只统计连续成功提交之间的间隔。分析时要同时看这两项和 `ame_kernel.log` 中的恢复记录。不能用长帧数推断一整局都正常显示。

从 P8 起，`audio_empty` 表示正在播放的设备流一次成功查询到缓冲为零。`tUs` 和同一流的 `lastWriteUs` 共用游戏事件时基。缺少写入记录时后者为空。`emptyPolls` 是全进程累计计数。查询单帧时，`emptyPadding` 给出帧内次数、前后各 1 毫秒范围内的观测总数以及至多 8 条首尾样本。没有观测时返回 null，旧记录无法从整曲总数推回单帧。`audioClock` 是同期时钟读数，旧字段 `audioInterruptions` 只记录读数不可用的事件。上述观测都不能单独证明听到了断音。

GPU、刷新和音频都有采样空缺。DXGI 相邻样本只代表取得的刷新间隔，手台等待从收到报告开始计算，音频时钟差也不等于扬声器到人耳的延迟。

## 主题作者

```powershell
.\dist\AmeLauncher.exe --theme list | Out-String
.\dist\AmeLauncher.exe --theme check .\themes\tideline | Out-String
python -I -B -X utf8 .\tools\AmeStudio.py theme tideline .\preview.html
```

从 `themes/tideline/theme.json` 入手，另建一个有自己标识的主题，保存在 `dist/themes/<标识>`。先做语法和素材检查，再预览。主题只需声明分类卡片、选中框、标题、难度、背景、过场的表现。颜色映射、文字、图像、偏移、缩放、淡入和运动周期交给宿主。示意预览采用中性的参考坐标，需要在游戏中核对实际遮挡与可视范围。

用 `--theme select tideline` 选用示例，`--theme select auto` 恢复插件提供的主题，`--theme select off` 关闭公共主题层。操作在下次启动生效。它们只控制公共主题，插件自身的开机演出、专用布局和搭档分别由插件决定。

需要只试一局时，在测试进程的环境里设 `AME_THEME_PREVIEW=tideline` 和 `AME_THEME_INSPECT=1`。用该安装的 `AmeLauncher.exe --mcp` 读取 `game_status`。观察选曲两侧的锚点、父级、尺寸、可见性、层所有者与访问编号，退场后上一页的记录应该失效。MCP 不提供控制游戏、读取任意路径或写入设置的操作。不要将测试环境变量设置为系统变量。

## 版本恢复与换机

维护只处理本机文件。先正常退出，再在 AME 根目录使用下面的命令。

```powershell
python -I -B -X utf8 .\tools\AmeCare.py doctor
python -I -B -X utf8 .\tools\AmeCare.py backup .\program.zip
python -I -B -X utf8 .\tools\AmeCare.py backup .\ngo.zip --plugin ngo-style
python -I -B -X utf8 .\tools\AmeCare.py history
python -I -B -X utf8 .\tools\AmeCare.py rollback --dry-run
```

- 程序包用于同系列本机核心和已支持插件的二进制与清单，只收录列出的组件。素材库、游戏文件、用户曲谱、设备和账号另行保留。换机时先准备有权使用的游戏和匹配的插件素材。
- 只接收已知来源的安装包。从独立可信的记录取得 SHA-256。哈希用于核对版本，不能认证陌生发布者。先运行 `update <包> --sha256 <摘要> --dry-run`，确认后再去掉 `--dry-run`。工具会重新核对现有文件，再备份并更换。完成时检查组件与插件依赖。
- 回退请先用 `history` 选中恢复点，再试算 `rollback --id <编号> --dry-run`。只回退一个插件加 `--plugin ngo-style`。去掉 `--dry-run` 执行。目标文件若已被另外编辑会停下，不覆盖未记录的更改。含新宿主契约的插件请和对应版本的核心一并回退。
- 突然断电或更新中断时，下次启动会提示有未完成的操作。保持游戏关闭，运行 `recover` 复核日志并处理未完成的事务，再运行 `doctor`。保留 `dist/recovery` 和上个能用的完整版本。
- 换机前用 `export .\personal.zip` 导出支持的个人曲库、收藏、练习、主题、搭档素材和部分非敏感偏好。文件为本地明文包，可能包含你的原创音频、美术和模型，请私下保存。留好工具输出的 SHA-256。在新机先试算 `import <包> --sha256 <摘要> --dry-run`。已有同名个人文件默认保留。确需替换时先另做导出备份，确认冲突后再加 `--replace`。
- 偏好使用 `apply-preferences --dry-run` 单独预览，应用前会在原配置旁保留副本。需要撤销导入时使用 `rollback --personal --dry-run` 核对范围。账号、卡号、游戏成绩和服务器地址不随包迁移。原机存档请留在原处。换机后重新检查 `--devices status`，不要复制其它机器的校准档案。

## 日常故障定位

| 现象 | 先看这里 |
|---|---|
| 之前可玩，今天开机后一直卡 | 查 `--doctor` 的 `memory` 和 `--devices status`。观察启动前的可提交余量与 RAM，确认显示器、刷新率和音频端点。 |
| 自制谱少了一首 | 先看 `dist/logs/chart-check.txt`，再执行 `--library verify`。有重复编号、缺音源或缺少成对的左右谱时保留源文件，修复后再启动。 |
| 选曲正常，开歌或结算丢封面 | 看 MCP 的 intro、play、result 中记录的曲号、匹配面数与尺寸。需要启用测量的隔离测试时设 `AME_PLAY_PROBE=1`。 |
| 选曲开始时卡住 | 比对 `MusicSelectProcess` 对应访问的 setupUs 和 work 事件。区分页面创建、后台模板整合和完整演奏区间。 |
| 音符时快时慢 | 查提交间隔、游戏更新、可见刷新样本和音符变化量，再查系统负载。只凭平均帧率不足以判断。 |
| 旧插件不再响应 | 核对 doctor 列出的插件版本和依赖状态。优先恢复对应版本，保留插件素材与本地配置。 |

管理目录的数据留在本机。向他人反馈时只提供必要的数值报告或脱敏摘要。完整日志、配置和个人导出包可能包含私人信息。
