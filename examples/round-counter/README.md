# Ame 插件开发与安装

## 安装

按住 Shift 打开 AmeLauncher，进入设置，把一个可信的 `.amemod` 包或含 `plugin.json` 的目录拖进去。确认后，启动器会检查包的路径、接口版本、依赖和资源。包中可以运行本地代码，请先审查来源。宿主回收注册的资源，不提供进程级沙箱。

已安装的插件位于启动器的 `dist/mods/<id>`。游戏退出后，把整个目录移到 `mods` 外即可移除。为了让重新安装后还能恢复设置，启动器会保留该 ID 的偏好和数据。更新时也可以先把旧目录移到外面再装新版，重名安装不会覆盖已有文件。

## 运行例子

示例插件在一局中从打歌进入结算时把曲数加一，在 `dist/logs/ame_runtime.log` 记下结果。它只在内存中计数，不读玩家身份，不修改游戏模式和成绩。整个示例的编译依赖只有随 SDK 提供的 `Ame.Api.dll` 和 Windows 的 .NET Framework。

1. 在本目录打开 Windows PowerShell，运行 `.\Build.ps1`。编译器会从 .NET Framework 读取，打包使用系统压缩库。
2. 把生成的 `round-counter.amemod` 拖入管理页的设置。
3. 重新进入游戏。日志中出现 `[Mod:round-counter] 游玩计数已就绪。` 后，正常打完一首即可看到计数。
4. 如果从管理页启动，回到该页面可以切换允许热启停的插件。进歌和打歌时，宿主延后处理开关。桌面直接游玩没有管理窗口，此时可在下一次启动前调整。

## 包结构

```text
round-counter.amemod
├── plugin.json
├── Ame.RoundCounter.dll
└── content/
    └── welcome.txt
```

使用 ZIP 格式，允许外面再套一层单独的目录。插件入口 DLL 放在清单旁边。私有依赖也放在同一目录，使用唯一的程序集名。请勿包含共享的 `Ame.Api.dll`、运行库或游戏文件。包内最多 8192 个条目，解压后至多 2 GiB。普通 ZIP 文件仍按谱面导入。

## 清单

```json
{
  "schemaVersion": 2,
  "kind": "plugin",
  "contract": "Ame.Api",
  "apiVersion": "1.0",
  "id": "round-counter",
  "version": "1.0.0",
  "name": "本次游玩计数",
  "description": "在运行日志中统计本次游玩已完成的曲数。",
  "entryDll": "Ame.RoundCounter.dll",
  "entryType": "Ame.Examples.RoundCounter",
  "hotToggle": true,
  "settings": [
    {
      "key": "label",
      "default": "本次已完成"
    }
  ]
}
```

- `id` 在本机唯一，比较时忽略大小写，保持稳定才能沿用配置和数据。
- `version` 使用数字版本。需要其他插件时可写 `"requires": ["base", "layout@>=1.2.0"]`。通过 `"conflicts": ["other-theme"]` 指明不兼容项。排序先满足依赖，再按 `loadOrder` 升序和 ID 排列。
- 缺依赖、版本不满足、循环、重复 ID 和冲突都会给出原因。安装时若与已启用插件冲突，新包保持停用。手动把两个冲突插件都打开时，宿主会跳过双方，避免按磁盘顺序随机选择。
- 旧版清单可以省略 `contract` 并继续使用 `SinMod.Api`。新插件请明确填写 `Ame.Api` 和 `apiVersion` 为 `1.0`。
- `hotToggle` 默认为关闭。设为 `true` 表示该插件支持反复初始化和清理。不热换 DLL，带资源替换清单的插件必须重启游戏。运行中新增插件也在下次启动时发现。

## 生命周期

- `OnLoad(context)` 接收插件独立上下文。通过 `ResourcePath("welcome.txt")` 访问包内 `content`，通过 `DataDirectory` 写入 `dist/assets/data/<id>`。不要写游戏安装目录。
- `OnEnable()` 注册阶段或帧事件。首选 `OnPhaseChanged`，有逐帧需求时再使用 `OnFrame`。回调在游戏线程上执行，打歌期间请避免磁盘访问、长时间工作和每帧分配内存。
- `OnDisable()` 允许在初始化只完成一半时被调用，应当可以安全退出。宿主随后按注册的逆序释放回调和 `Own(IDisposable)` 所托管的对象。请不要给同一个资源重复调用 `Own`。由插件自行启动的线程、原生资源和外部事件需要显式停止。
- 托管回调抛错后，该插件的剩余受管回调停止执行。宿主按依赖顺序停用受影响的插件，其他插件照常运行。已经载入的程序集会保留到退出游戏。本机制不能隔离进程崩溃、死循环或绕开宿主的任意代码。
- `Get` 读取显式设置、清单默认值或调用方提供的后备值。用 `Set` 写入自己的配置项，返回 `false` 表示未写入。宿主管理 `enable` 开关。写入时先读取最新文件，再按键更新。
- 其他常用数据包括 `Phase`、`MusicId`、`Difficulty(player)`、`ButtonHeld(player,button)`、`TouchMask(player)` 和 `IsOffline`。玩家索引从 0 开始。

## 资源替换

常规图片、文字和配置放在 `content` 即可。确实需要替换游戏资源时，在插件清单填写 `"skinPack":"skinpack.json"`，使用版本 1 的 `full` 清单。只接受替换已有的 `Sinmai_Data/resources.assets`，或 `Sinmai_Data/StreamingAssets/A###` 下的 XML 和 AB 文件。以下的哈希字段需换为真实的 64 位十六进制 SHA-256 值。

```json
{
  "schemaVersion": 1,
  "mode": "full",
  "entries": [{
    "op": "replace",
    "target": "Sinmai_Data/StreamingAssets/A000/example.xml",
    "source": "content/example.xml",
    "stockSha256": "<原文件 SHA-256>",
    "patchedSha256": "<替换文件 SHA-256>"
  }]
}
```

原文件、资源包和缓存命中都经过核对。目标重名、版本不符或内容校验失败时，整包的替换会被跳过。在游戏启动前准备独立视图，原盘不写入。退出并停用后，下一次启动直接读取未覆盖的资源。已在进程启动前挂载的文件不会在游戏过程中切换。旧版 NGO 安装留下的备份只用于验证与重新选择读取来源。缓存留在本地，不打入示例包。

## 排查

- `dist/logs/mods.log` 包含启动前的校验结果和读取方式。
- `dist/logs/ame_runtime.log` 中的 `[ModHost]` 是实际加载、停用与异常情况。插件可以用 `host.Log(...)` 输出带插件 ID 的日志。
- 内置 MCP 的 `game_status` 和 `launcher_status` 都是只读的。`mods.active` 是已启用成功的数量，`native` 统计使用 Ame.Api 的插件，`legacy` 统计兼容接口，`blocked` 统计未成功运行的已请求插件与无效清单。
