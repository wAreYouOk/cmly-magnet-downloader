# Cmly 下载 · 源码设计要点

开发备忘：给想读懂这份 AI 辅助生成代码的人看的“地图”，不追求教科书式完整，只记真正踩过的坑。

## 1. 总体形状

交付形态是**单 exe**：两个开源引擎包（`engine.zip` / `engine_amule.zip`）作为嵌入资源打进 exe，首次运行时释放到本地数据目录，然后以无窗口后台进程运行，由主程序通过本地 HTTP API 驱动。

```
Cmly 下载.exe
  ├─ WinForms 主程序（本仓库 src/ 下的代码）
  │    └─ 本地 HTTP → 127.0.0.1
  ├─ qbittorrent.exe（BT 引擎，WebUI API）
  └─ amuled / amuleapi（ed2k 引擎，REST API）
数据目录：%LOCALAPPDATA%\MagnetDL
  ├─ engine\            解包后的引擎（可重解包恢复）
  ├─ amule\             aMule 配置与临时目录
  └─ settings.json      保存目录 / 主题 / 并发下载个数
```

选择“独立进程 + 本地 API”而不是进程内嵌 libtorrent 的原因：C# 侧无需维护原生绑定，引擎崩溃不会拖垮 UI，引擎的成熟度直接复用了 upstream 的成熟度。代价是：打包体积大、首次启动要解包、需要处理孤儿进程。

## 2. 模块职责

| 文件 | 职责 |
| --- | --- |
| `Program.cs` | 入口；单实例互斥；设置 AppUserModelID（让任务栏用本程序图标而不是宿主图标） |
| `EnginePack.cs` | 定位数据目录、解包嵌入资源、防火墙放行、给出引擎根路径 |
| `QbitClient.cs` | 启动/监控 qbittorrent，登录 WebUI，封装列表/添加/暂停/删除/限速/汇报等 API |
| `AmuleClient.cs` | 启动 amuled + amuleapi，调用其 REST 接口管理 ed2k 任务 |
| `Sources.cs` | 三个搜索源（BTSOW / BT磁力天堂 / 海盗湾）的统一接口与解析 |
| `TorrentItem.cs` | 搜索结果数据模型 |
| `Ui.cs` | 主题调色板 + 全部自绘控件（按钮/卡片/列表/下拉/输入框/面板） |
| `MainForm.*.cs` | 主窗口，见下 |

主窗口按职责拆为 9 个 `partial` 分部类（同一个 `MainForm` 类，只是拆文件方便阅读）：

- `MainForm.cs`：字段与构造函数（总体装配）
- `MainForm.Window.cs`：无边框窗口、八向拉伸、最大化/最小化、任务栏行为
- `MainForm.Shell.cs`：顶栏/状态栏/侧边导航/视图切换/Toast
- `MainForm.Search.cs`：搜索视图与结果填充
- `MainForm.Download.cs`：下载任务视图
- `MainForm.Settings.cs`：设置视图
- `MainForm.List.cs`：自绘列表的列宽、排序、进度条、状态胶囊
- `MainForm.Logic.Engine.cs`：引擎部署、看门狗、拖放添加、设置读写
- `MainForm.Logic.Tasks.cs`：任务轮询刷新、并发下载数限制

## 3. 几个关键实现

### 3.1 无边框窗口的边缘拉伸

窗口是 `FormBorderStyle.None` + 自绘标题栏，靠 `WM_NCHITTEST` 返回 `HT*` 让系统接管缩放。

坑在于：**鼠标在子控件上按下时，`WM_NCHITTEST` 由 user32 直接派发给光标下的子窗口**，不走消息循环（`IMessageFilter` 拦不到），`Form` 的 `WndProc` 也收不到。所以只在窗体上处理边缘命中，会出现“窗口边缘拉不动、但列表内部反而能拉”的现象。

解法：递归给窗口树里每个控件挂原生子类钩子（`ResizeHook : NativeWindow`），在子控件 WndProc 里拦：

- `0x84`（WM_NCHITTEST）：光标落在窗口边缘 6px 内时返回 `HTLEFT/HTRIGHT/...`；
- `0xA1` / `0xA3`（非客户区按下/双击）：子控件不会启动缩放循环，转发给主窗口；
- `0x20`（WM_SETCURSOR）：边缘显示对应拉伸光标。

子窗口句柄是迟创建的，因此 `HookResize` 同时监听 `HandleCreated` 逐个补挂，关闭时统一 `ReleaseHandle`。

### 3.2 列宽：按“设计比例”一次重算

搜索/下载列表的列宽不是固定值，而是启动时记下一组“设计宽度”，之后每次 `Resize` 按比例重算，合计恒等于**表头宽度**。两个细节：

- 总长取表头实际宽度（`LVM_GETHEADER` + `GetWindowRect`），而不是 `ClientSize.Width`。因为表头横跨到垂直滚动条上方，用客户区宽会差一个滚动条宽度，右侧留下一条原生白色 filler；
- 先全部缩放到整数像素、再把舍入误差补给最宽的列，并设 48px 下限。早版用“当前宽度”迭代缩放 + 末列补差，误差逐次复合，曾把末列压成负值。

同时 `ShowScrollBar(handle, SB_HORZ, false)` 常隐水平滚动条。

### 3.3 表头锁

自绘表头想支持“点击排序”，但原生 ListView 表头默认允许拖拽改列宽、拖拽换列序，会把上面的比例布局打乱。于是用 `HeaderLock : NativeWindow` 子类化表头窗口：吞掉移动消息（含按住拖拽），仅放行干净单击以触发 `ColumnClick`；双击分隔线也吞掉。

### 3.4 下载页的手动布局

下载视图没有用 Dock 叠层，而是每次 `Resize` 手算四块区域（标题/工具条/列表/底栏）。原因是：嵌套 Dock 面板在窗口最小化→恢复后，会被布局引擎按陈旧边界重排，出现底栏整块跳到列表中间、按钮“全部消失”的现象。底栏按钮自己实现“按宽度自动换行”，因为 `FlowLayoutPanel` 在 `AutoSize` 下会把按钮拉成整行宽、并且裁掉换行。

### 3.5 搜索：聚合与相关性过滤

三个源实现同一个 `ISource` 接口，并发搜索，结果先按 hash 去重。填入列表前做相关性打分：标题含完整关键词=2，含任一分词=1，其余=0；只要存在≥1 分的匹配，就只展示匹配项，并在信息栏告诉你过滤了多少条。

这样做的原因：多数磁力站的“热门/推荐”会混入大量与关键词无关的条目（例如搜中文片名却出来一堆英文热门包），纯按做种数排序会让首页全是噪声。

### 3.6 任务轮询与并发下载数

`RefreshTasks` 每秒拉一次两个引擎的任务列表，按 `eng:hash` 作为稳定 key 做 upsert，避免列表整表重建导致闪烁与选中丢失。每个引擎一个单飞标志（`Interlocked.CompareExchange`），上一轮没回来就跳过本轮。

并发下载个数（默认 3）由 `MainForm.Logic.Tasks.cs` 的 `EnforceLimitAsync` 执行：两引擎合计处于“下载中”的任务数超过上限时，按添加顺序暂停最新的；出现空位时按添加顺序恢复之前被“自动暂停”的那些。

引擎健康状态做了 3 次防抖：单次查询失败不改状态，连续三次才判掉线，避免看门狗重启瞬间的误报。

### 3.7 看门狗

10 秒一跳：引擎进程没了就重启并重新接管；重启前先 `CleanupStray` 清掉上次崩溃遗留的孤儿引擎进程（仅认数据目录下的可执行文件，不误杀用户自装软件）。

## 4. 数据与配置

`settings.json`（在数据目录）字段：

| 键 | 含义 |
| --- | --- |
| `saveDir` | 下载保存目录 |
| `theme` | `dark` / `light` |
| `maxDl` | 并发下载个数（1~16，默认 3） |

## 5. 已知局限（不是 bug 清单，是“知道但未做”）

- 搜索源是第 3 方站点，页面结构变化或域名失效时解析会失败，需要改 `Sources.cs`；程序里做了域名探活但做不到永久免疫。
- ed2k 下载速度完全取决于源（持有该文件的客户端）数量与排队，程序侧能调的只有连接数、端口映射与服务器列表；没有源的 ed2k 链接本来就可能长时间 0 速度。
- BT 能否跑满取决于 tracker/DHT 能否返回 peers、以及是否拿到公网可达端口；内网环境下即使 UPnP 也未必成功。
- 自绘控件在非常规 DPI（如 125%+ 非整数缩放）下仍可能有 1~2px 的排版毛刺，未做逐 DPI 微调。
- 代码整体风格是“能跑优先”，没有单元测试，异常处理以 `try/catch` 兑底为主。

## 6. 许可提醒

`src/` 原创代码为 MIT；两个引擎分别为 GPLv2+（qBittorrent、aMule），本仓库不随附其二进制。若要分发含引擎的成品，需同时满足 GPL 义务。
