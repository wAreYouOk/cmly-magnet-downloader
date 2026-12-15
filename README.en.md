# Cmly Download · cmly-magnet-downloader

[中文说明](./README.md)

A Windows desktop app that combines magnet search and download in one window (WinForms / .NET Framework 4.8 / x64).

> ## ⚠️ Important notice
>
> **This program was generated through conversations with an AI coding assistant (Doubao) by an author who has never formally studied programming. It is provided for learning and communication only.**
>
> - The author is not a professional developer. The code was written with AI assistance and may contain defects, security issues, or non-idiomatic patterns.
> - This project is **for learning only** — WinForms UI, inter-process communication, and the basics of BT/ed2k downloading. It is **not professional advice** and comes with no guarantee of usability, stability, or security.
> - Do not use it for any commercial, production, or illegal purpose. You are responsible for complying with the laws and copyright rules of your jurisdiction when downloading anything.
> - The author accepts no liability for any direct or indirect consequence of using this program.
>
> If you are also a beginner, feel free to read it as a sample of “AI-assisted development”. Bug reports and issues are welcome.

---

## What it does

A single-exe desktop downloader that puts magnet search and downloading into one window. Two open-source download engines are embedded in the exe; on first launch they are extracted to the local data directory and run as windowless background processes, so all you ever see is the custom dark/light UI.

- **Magnet search**: aggregates three sources (BTSOW / BT磁力天堂 / The Pirate Bay), filters by title relevance, sortable columns.
- **BT downloads**: bundled [qBittorrent](https://www.qbittorrent.org/) 5.3.1 / libtorrent 2.0 (magnet links, `.torrent` files, torrent URLs).
- **ed2k downloads**: bundled [aMule](https://www.amule.org/) 3.2.0 (paste an `ed2k://` link and it downloads).
- Custom-drawn borderless window, dark/light themes, concurrent-download limit, online tracker refresh, UPnP port mapping.

## Tech stack

- C# / WinForms / .NET Framework 4.8 (x64)
- Drives qBittorrent WebUI and the aMule REST API over local HTTP (engines run as separate processes)
- Fully custom-drawn controls (cards, buttons, list views, dropdowns) and no native title bar

## Repository layout

```
src/                     Source code (C#)
  Program.cs             Entry point, single-instance mutex, AppUserModelID
  MainForm.cs            Main window: fields + constructor (the partial-class shell)
  MainForm.Window.cs     Borderless window: rounded corners, drag, 8-way resize, max/min
  MainForm.Shell.cs      Shell: title bar, status bar, sidebar nav, view switching, toasts
  MainForm.Search.cs     Search view, relevance filtering, result filling
  MainForm.Download.cs   Download view, auto-wrapping action buttons
  MainForm.Settings.cs   Settings view (theme / folder / speed limit / concurrency / engines)
  MainForm.List.cs       Custom list rendering: adaptive columns, sorting, progress bars, state chips
  MainForm.Logic.Engine.cs  Engine deployment, watchdog, drag & drop, settings I/O
  MainForm.Logic.Tasks.cs   Task polling and concurrent-download limiting
  Ui.cs                  Dual theme palette + custom-drawn controls
  Sources.cs             Three search sources (BTSOW / BT磁力天堂 / The Pirate Bay)
  TorrentItem.cs         Search result model
  QbitClient.cs          qBittorrent WebUI client
  AmuleClient.cs         aMule amuled + amuleapi REST client
  EnginePack.cs          Embedded engine extraction + firewall rules
  AssemblyInfo.cs        Assembly metadata (version 0.1.0.0)
  Cmly 下载.csproj       Project file
  app.manifest           DPI awareness manifest
docs/
  使用说明.md              User guide and FAQ (Chinese)
  DESIGN.md              Design notes and pitfalls (Chinese)
LICENSE                  MIT license (for the original source code)
```

> To keep a single file from growing too long, the main window is split into 9 `partial` classes
> that all belong to the same `MainForm` type. Think of them as sections of one diagram — this
> does not affect compilation or behaviour.

## Building

This repository contains **only the original source code and documentation**. It does **not** ship the third-party engine binaries or the icon (large and copyright-related — see below).

1. Install Visual Studio 2022 and the **.NET Framework 4.8 developer pack**.
2. Prepare the assets that are not included:
   - `src/app.ico`: application icon (any `.ico` will do, or remove `<ApplicationIcon>` from the csproj).
   - `engine.zip` / `engine_amule.zip`: place them in the **repository root** (the csproj references `..\engine.zip`).
     - `engine.zip` = qBittorrent 5.3.1 `qbittorrent.exe` + `qt.conf` + Chinese translations;
     - `engine_amule.zip` = aMule 3.2.0 `amuled/amuleapi/amulecmd/ed2k`, their dependent DLLs, `server.met` + `nodes.dat`.
     - Obtain them from their official channels and comply with their licenses.
3. Open `src/Cmly 下载.csproj` in VS and build. The shipped form embeds both engine zips as resources so the result is a single exe.

> Reading the source requires none of the above; `docs/DESIGN.md` documents the module design and known pitfalls.

## Third-party engines and the GPL

- This program invokes qBittorrent (GPLv2+) and aMule (GPLv2+) as **separate processes over local APIs**. Both are open-source works by their respective authors, who retain the copyright.
- This repository **does not bundle** those engine binaries. If you build and distribute a package that includes them, you must comply with the GPLv2+ obligations (keep copyright and license notices, provide the corresponding source, etc.).
- The **original source code** of this program (`src/`) is released under the **MIT** license (see `LICENSE`). When you distribute this program together with the GPL engines, the combined distribution must satisfy both licenses.

## License

The original source code is licensed under [MIT](./LICENSE). Third-party engines remain under their own licenses.

## Disclaimer

This is an AI-assisted learning project provided “as is”, without warranty of any kind, express or implied. Use at your own risk.
