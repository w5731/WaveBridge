# WaveBridge

[![CI](https://github.com/w5731/WaveBridge/actions/workflows/ci.yml/badge.svg)](https://github.com/w5731/WaveBridge/actions/workflows/ci.yml)
[![Release](https://github.com/w5731/WaveBridge/actions/workflows/release.yml/badge.svg)](https://github.com/w5731/WaveBridge/actions/workflows/release.yml)
[![Latest Release](https://img.shields.io/github/v/release/w5731/WaveBridge?display_name=tag)](https://github.com/w5731/WaveBridge/releases)

**低延迟局域网双向音频同步工具 — 在 Android 手机与 Windows 电脑之间无损直传声音，零云端中转。**

你可以让蓝牙耳机一直连在电脑上收听手机里的广播、小说、音乐；也可以把电脑声卡声音实时传到手机耳机；甚至开启双向模式同时互通两台设备的音频，无需反复切换蓝牙，也无需经过任何服务器。

---

## 核心特性

- **双端同步 UI / UX**：Windows 桌面端与 Android 手机端采用统一的 Obsidian Studio 深色工作室风格，配备同视角动态桥接流向图（`[手机端] ──▶ [电脑端]`）与 24 段峰值保持 FFT 频谱仪。
- **三向传输模式实时联动**：支持 **手机 → 电脑**、**电脑 → 手机**、**双向** 三种模式，在任意一端切换，另一端瞬间同步生效且不断线。
- **延迟与音量双端同步**：`低延迟` / `均衡` / `高稳定` 三档延迟预设及电脑播放音量/静音状态在双端实时同步，手机端可直接调节或静音电脑播放。
- **跨网段局域网自动发现**：基于 UDP `38652` 主动探测、多网卡子网广播与跨网段限速单播发现，不仅同一 Wi‑Fi 下即开即用，在二级路由、多网段（如 `192.168.0.x` 与 `192.168.1.x`）环境下也能自动找到电脑。
- **完整桌面软件体验**：提供标准 Windows 安装程序（Inno Setup）及独立偏好设置面板，支持**开机自动启动**、**自启动静默托盘**、**窗口置顶**、**桌面/开始菜单快捷方式管理**与优化后的 Windows 11 深色圆角托盘菜单。
- **双向回声隔离**：Windows 10 (20348+) / Windows 11 双向模式优先启用进程级音频回环，自动排除 WaveBridge 自身播放，防止回声啸叫。
- **远程媒体控制**：在电脑端可通过界面按钮、空格键、蓝牙耳机按键、键盘媒体键、Windows SMTC 浮层或系统托盘控制手机的播放/暂停、上一集、下一集，并结合手机媒体状态与音频信号自动同步按钮显示。
- **隐私优先 & 零依赖**：音频仅通过局域网 TCP `38651` 以 PCM16 直传，手机端免 Root（Android 底层 `AudioPlaybackCapture` 要求声明录音权限，仅用于内录媒体播放，绝不开启麦克风采集环境音）。

---

## 下载安装

前往 [GitHub Releases](https://github.com/w5731/WaveBridge/releases) 下载最新正式版本（当前 `v1.1.0`）：

| 平台 | 推荐产物 | 说明 |
| --- | --- | --- |
| Windows 10/11 (安装包) | `WaveBridge-v1.1.0-win-x64-setup.exe` | 支持开始菜单、桌面图标、开机自启动与卸载 |
| Windows 10/11 (x64) | `WaveBridge-v1.1.0-win-x64.exe` | 独立单文件，无需预装 .NET 运行时，双击即用 |
| Windows 10/11 (轻量版) | `WaveBridge-v1.1.0-win-x64-portable.zip` | 需已安装 .NET 8 Desktop Runtime |
| Android 10+ (API 29+) | `WaveBridge-v1.1.0-android.apk` | 原生安装即可 |

---

## 快速上手

1. **启动电脑端**：运行 `WaveBridge.exe`，如 Windows 防火墙弹窗请允许**专用网络**访问（TCP `38651` / UDP `38652`）。
2. **启动手机端**：确保手机与电脑连在同一个 Wi‑Fi，打开手机端 WaveBridge，界面会自动发现并填充电脑 IP 与主机名。
3. **选择方向并开始同步**：点击主按钮开始同步；首次发送手机声音时，在系统弹窗中允许媒体音频捕获即可。
4. **长时间后台建议**：在手机端开启 **后台续航保护**（忽略电池优化），保持锁屏不中断。

---

## 项目结构

```text
WaveBridge/
├── VERSION                         # 统一版本号来源
├── CHANGELOG.md                    # 版本更新日志
├── PROTOCOL.md                     # 局域网传输与双端同步协议 v3 文档
├── desktop/                        # Windows 桌面端 (.NET 8 WinForms + NAudio)
├── installer/                      # Windows 桌面端安装程序脚本 (Inno Setup 6)
├── android/                        # Android 手机端 (原生 Java, minSdk 29 / targetSdk 35)
└── .github/workflows/
    ├── ci.yml                      # Push / PR 持续集成构建校验
    └── release.yml                 # Tag / 手动触发双端打包与 GitHub Release 发布
```

---

## 本地构建

### Windows 桌面端（需要 .NET 8 SDK）

```powershell
dotnet restore desktop/WaveBridge.Desktop.csproj
dotnet run --project desktop/WaveBridge.Desktop.csproj
```

打包独立单文件可执行程序：

```powershell
dotnet publish desktop/WaveBridge.Desktop.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true
```

### Android 手机端（需要 JDK 21 & Android SDK 35）

```powershell
cd android
.\gradlew.bat assembleDebug
# 或构建 Release APK：
.\gradlew.bat assembleRelease
```

APK 输出位置：`android/app/build/outputs/apk/debug/app-debug.apk` 或 `release/app-release.apk`。

---

## CI 与 Release 发布流程

仓库已配置完整的 GitHub Actions 自动化流水线：

1. **持续集成 (`.github/workflows/ci.yml`)**：每次推送到 `main` / `master` 或发起 Pull Request 时，自动分别在 `windows-latest` 构建桌面端并在 `ubuntu-latest` 构建 Android Debug APK 与 Lint 检查。
2. **正式版发布 (`.github/workflows/release.yml`)**：
   - **Tag 自动触发**：更新 `VERSION` 与 `CHANGELOG.md` 后推送版本标签即可自动构建并发布 GitHub Release：
     ```bash
     git tag -a v1.1.0 -m "Release v1.1.0"
     git push origin v1.1.0
     ```
   - **手动触发**：也可在 GitHub 仓库的 **Actions → Release → Run workflow** 手动触发发布。
   - 发布流程会自动生成 Windows 安装程序、独立单文件 `.exe`、独立/轻量 `.zip`、Android `.apk` 与 `SHA256SUMS.txt` 校验文件，并自动提取 `CHANGELOG.md` 生成 Release 说明。

### 可选：配置 Android 正式发布签名（GitHub Secrets）

默认情况下若未配置签名密钥，Release 流程会自动回退使用可安装的默认签名以便开箱即用。若希望长期稳定覆盖升级，建议在 GitHub 仓库 `Settings → Secrets and variables → Actions` 中添加以下 Secrets：

| Secret 名称 | 说明 |
| --- | --- |
| `ANDROID_KEYSTORE_BASE64` | `.jks` 签名文件的 Base64 编码内容 |
| `ANDROID_KEYSTORE_PASSWORD` | Keystore 密码 |
| `ANDROID_KEY_ALIAS` | 密钥别名 |
| `ANDROID_KEY_PASSWORD` | 密钥密码 |

---

## 使用注意

- Android 仅允许通过 `MediaProjection` 捕获声明允许被捕获的媒体音频；少数受 DRM 严格保护的应用可能无声，属于系统限制。
- 音频未加密直传，仅建议在可信的家庭或个人局域网中使用。
