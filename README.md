# Cmly 下载 · cmly-magnet-downloader

[English](./README.en.md)

磁力搜索 + 双引擎下载一体的 Windows 桌面程序（WinForms / .NET Framework 4.8 / x64）。

> ## ⚠️ 重要声明
>
> **本程序由一名未系统学习过编程的作者，借助 AI 编程工具（豆包 / Doubao）对话生成，仅供学习与交流使用。**
>
> - 作者并非专业开发者，代码由 AI 辅助编写，可能存在缺陷、安全隐患或不规范之处；
> - 本项目**仅用于学习** WinForms 界面、进程间通信、BT/ed2k 下载原理等，**不构成任何专业建议**，也不保证可用性、稳定性或安全性；
> - 请勿将本程序用于任何商业、生产或违法用途；下载的内容请自行遵守当地法律法规与版权规定；
> - 作者不对任何人使用本程序所产生的任何直接或间接后果承担责任。
>
> 如果你也是编程初学者，欢迎把它当作一个“AI 辅助开发”的学习样本阅读；若发现明显问题，欢迎提 Issue 交流。

---

## 简介

一个**单文件**桌面下载器：把磁力搜索和下载合并在一个窗口里。程序内嵌两套开源下载引擎，
首次运行时解包到本地数据目录，以无窗口后台进程运行，用户只看到自研的深色/浅色界面。

- **磁力搜索**：聚合 BTSOW / BT磁力天堂 / 海盗湾 三个来源，按标题相关性过滤、表头点击排序。
- **BT 下载**：内置 [qBittorrent](https://www.qbittorrent.org/) 5.3.1 / libtorrent 2.0（magnet、.torrent、种子 URL）。
- **ed2k 下载**：内置 [aMule](https://www.amule.org/) 3.2.0（粘贴 `ed2k://` 链接即下载）。
- 自绘无边框窗口、黑白双主题、并发下载个数控制、在线 tracker 刷新、UPnP 端口映射等。

## 技术栈

- C# / WinForms / .NET Framework 4.8（x64）
- 通过本地 HTTP API 驱动 qBittorrent WebUI 与 aMule REST（引擎以独立进程运行）
- 自绘控件（卡片/按钮/列表/下拉），无原生标题栏

## 目录结构

```
src/                     程序源码（C#）
  Program.cs             入口 + 单实例互斥 + AppUserModelID
  MainForm.cs            主窗口：字段 + 构造函数（partial 分部类的壳）
  MainForm.Window.cs     无边框窗口：圆角/拖动/八向拉伸/最大化/最小化
  MainForm.Shell.cs      外壳：顶栏、状态栏、侧边导航、视图切换、Toast
  MainForm.Search.cs     磁力搜索视图 + 相关性过滤 + 结果填充
  MainForm.Download.cs   下载任务视图 + 操作按钮自动换行布局
  MainForm.Settings.cs   设置视图（主题/目录/限速/并发数/引擎状态）
  MainForm.List.cs       自绘列表：列宽自适应、表头排序、进度条/状态胶囊
  MainForm.Logic.Engine.cs 引擎部署、看门狗、拖放添加、设置读写
  MainForm.Logic.Tasks.cs  任务轮询刷新、并发下载数限制
  Ui.cs                  双主题调色板 + 自绘控件
  Sources.cs             三源搜索（BTSOW/BT磁力天堂/海盗湾）
  TorrentItem.cs         搜索结果模型
  QbitClient.cs          qBittorrent WebUI 客户端
  AmuleClient.cs         aMule amuled+amuleapi REST 客户端
  EnginePack.cs          内嵌引擎解包部署 + 防火墙放行
  AssemblyInfo.cs        程序集元数据（版本 0.1.0.0）
  Cmly 下载.csproj       工程文件
  app.manifest           DPI 感知清单
docs/
  使用说明.md             面向使用者的使用说明与常见问题
  DESIGN.md              源码设计要点与踩坑备忘
LICENSE                  MIT 许可证（适用于本程序原创源码）
```

> 主窗口为避免单文件过长，按职责拆成 9 个 `partial` 分部类（均属同一个 `MainForm` 类），
> 阅读时可当作一张图的多个分区，不影响编译与运行。

## 构建说明

本仓库**只包含本程序的原创源码与文档**，不含第三方引擎二进制与图标资源（体积大且涉及版权，见下）。

1. 安装 Visual Studio 2022 与 **.NET Framework 4.8 开发包**。
2. 准备以下资源（仓库未附带）：
   - `src/app.ico`：程序图标（可自行制作任意 `.ico`，或移除 csproj 中的 `<ApplicationIcon>`）。
   - `engine.zip` / `engine_amule.zip`：放在**仓库根目录**（csproj 以 `..\engine.zip` 引用）。
     - `engine.zip` = qBittorrent 5.3.1 的 `qbittorrent.exe` + `qt.conf` + 中文翻译；
     - `engine_amule.zip` = aMule 3.2.0 的 `amuled/amuleapi/amulecmd/ed2k` 及依赖 dll + `server.met` + `nodes.dat`。
     - 请从各自官方渠道获取，并遵守其开源协议。
3. 用 VS 打开 `src/Cmly 下载.csproj` 编译；交付形态为把两个引擎 zip 作为嵌入资源打进单一 exe。

> 仅阅读学习源码无需上述资源；`docs/DESIGN.md` 记录了各模块的设计与已知坑位。

## 第三方引擎与 GPL 说明

- 本程序以**独立进程 + 本地 API** 方式调用 qBittorrent（GPLv2+）与 aMule（GPLv2+），二者均为各自作者的开源作品，版权归原作者。
- 本仓库**不随附**上述引擎的二进制；如需自行打包分发含引擎的成品，请遵守 GPLv2+ 义务（保留版权与许可、提供对应源码等）。
- 本程序**原创源码**（`src/` 下的 C# 代码）以 **MIT** 许可证发布（见 `LICENSE`）。当你把本程序与 GPL 引擎组合分发时，组合作品的分发须同时满足 GPL 要求。

## 许可证

本程序原创源码采用 [MIT](./LICENSE) 许可证。第三方引擎遵循其各自的开源协议。

## 免责声明

本项目为 AI 辅助生成的学习作品，按“现状”提供，不作任何明示或暗示的保证。使用风险自负。
