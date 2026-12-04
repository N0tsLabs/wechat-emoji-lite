# 微信表情导出 · 轻量版

> 从本机微信里读取商店表情合集和“我的表情”，按名字分类、一键导出。
> **整个软件只有一个 53 KB 的 exe，不联网、不安装运行库、不需要 Python / Node / 数据库。**

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?logo=windows)](https://github.com/N0tsLabs/wechat-emoji-lite)
[![Size](https://img.shields.io/badge/size-53%20KB-brightgreen)](https://github.com/N0tsLabs/wechat-emoji-lite/releases/latest)
[![.NET](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4)](https://dotnet.microsoft.com/)

<img src="docs/screenshot-main.png" width="720" alt="主界面">

## ✨ 功能

- **自动读取**当前登录微信账号里的全部表情：
  - **表情商店合集**（有名字，例如“线条小狗第29弹”）
  - **我的表情**（没有名字的自定义 / 收藏表情，自动编号）
- **默认全选**，也可以：
  - 点合集左侧方框：整包选中 / 取消
  - 点合集行：展开，逐个勾选表情
  - 顶部搜索框：按合集名字搜索
  - 全选 / 全不选 / 刷新
- **一键导出**，自动分类：
  - `合集/<合集名>/01_开心.gif`
  - `我的表情/001_xxxxxx.png`
- **重复导出直接覆盖**同名文件，不产生副本。
- 商店里的 GIF 原样导出，保留透明和动画。
- “我的表情”里的 wxgf 会自动用 ffmpeg 转成 GIF / PNG（可选，见下文）。
- 全程本地处理，**不联网、不上传**。

<img src="docs/screenshot-pack.png" width="720" alt="展开选择">

## 📦 下载

到 [Releases](https://github.com/N0tsLabs/wechat-emoji-lite/releases/latest) 下载 `WeChatEmojiLite.exe`，双击运行即可。

> Windows 10 / 11 自带 .NET Framework 4.8 和 `winsqlite3.dll`，无需安装任何东西。

## 🚀 使用

1. 保持微信已登录并运行。
2. 双击 `WeChatEmojiLite.exe`，等几秒读取完成。
3. 按需勾选合集或单个表情（默认全部选中）。
4. 选择输出目录，点右下角“导出”。
5. 导出完成后点“打开文件夹”。

### 导出结构

```text
微信表情导出/
├─ 合集/
│  ├─ 线条小狗第29弹/
│  │  ├─ 01_开心.gif
│  │  ├─ 02_扔心心.gif
│  │  └─ ...
│  └─ ...
└─ 我的表情/
   ├─ 001_47c0c2.png
   ├─ 002_9f74e6.gif
   └─ ...
```

- 合集和名字来自微信自己的表情数据库，顺序也保持一致。
- “我的表情”本来就没有名字，用三位编号命名。
- 同名文件会被新导出的内容覆盖。

## 🛠️ 从源码构建

只需要 Windows 自带的 .NET Framework 编译器：

```bat
git clone https://github.com/N0tsLabs/wechat-emoji-lite.git
cd wechat-emoji-lite
build.bat
```

或者手动执行：

```bat
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe ^
  /target:winexe /optimize+ /out:WeChatEmojiLite.exe ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  src\WeChatEmojiLite.cs
```

没有 NuGet、没有第三方 DLL、没有资源文件。

## 🔍 工作原理（微信 4.x）

1. 定位当前账号的数据目录：
   `%USERPROFILE%\Documents\xwechat_files\wxid_*\business\emoticon`
2. 从 `Weixin.exe` 进程内存中提取账号级 `seed`，派生表情文件密钥：
   `key = md5(seed + wxid + "EMOTICON")`
3. 从 `Weixin.exe` 内存中扫描 WCDB `Config.Cipher` 对象，还原并校验 `emoticon.db` 的 SQLCipher 密钥。
4. 用 Windows 自带的 `winsqlite3.dll` 读取：
   - `kStoreEmoticonPackageTable`（合集名）
   - `kStoreEmoticonFilesTable`（合集内表情与顺序）
   - `kStoreEmoticonCaptionsTable`（每个表情的名字）
   - `kFavEmoticonOrderTable` / `kNonStoreEmoticonTable`（我的表情）
5. 解密 `PersistStore` 容器，按图片结构切分，用 md5 与数据库记录匹配，按名字导出。
6. 可选：用 ffmpeg 将 `wxgf`（微信 HEVC 动图）转换为 GIF / PNG。

## ⚠️ 说明与限制

- 只读取**当前登录账号**；切换账号后点“刷新”即可。
- 只显示**本机已经缓存**的表情包。某个合集没下载过，先在微信里打开一次，再刷新。
- “我的表情”里可能包含你曾经保存过的零散商店表情；程序会自动跳过已归入合集的重复项。
- `wxgf` 转码需要 ffmpeg，程序会自动查找：
  - 程序同目录的 `ffmpeg.exe`
  - 系统 `PATH`
  - `%USERPROFILE%\.vscode\extensions\*\bin\ffmpeg.exe`
  找不到时保留 `.wxgf` 原文件，并在状态栏提示。
- 微信版本更新可能改变内存结构，导致密钥读取失败；欢迎提 Issue。
- 需要读取微信进程内存，个别安全软件可能提示，请允许或加入白名单。
- 如果微信以管理员身份运行，本程序也需要“以管理员身份运行”。

## 🧪 常见问题

**打开没有反应 / 提示缺少 .NET？**
Windows 10/11 默认自带 .NET Framework 4.8。极少数精简系统需要手动安装。

**读取失败：未能提取密钥**
- 确认微信已登录，且不是刚启动（等几秒再点“刷新”）。
- 如果微信是管理员启动的，右键程序 → 以管理员身份运行。

**为什么只有部分合集？**
微信只把打开过/使用过的表情包缓存到本机。在微信表情面板里点开对应合集，再刷新。

**动图导出后是 `.wxgf`？**
安装 ffmpeg 并加入 PATH，或把 `ffmpeg.exe` 放到程序旁边再导出。

**导出的表情有重复？**
合集和“我的表情”是两个独立分类；如果你在两边都选，会出现同一张图。再导出会直接覆盖同名文件。

## 🔒 隐私

- 不包含任何网络请求，不上传任何数据。
- 只读取本机微信数据目录和微信进程内存。
- 导出的文件只写入你选择的本地目录。
- 本工具与腾讯 / 微信官方无关。

## 📁 项目结构

```text
.
├─ src/
│  └─ WeChatEmojiLite.cs      # 全部源码（单文件 WinForms）
├─ docs/                      # 截图
├─ build.bat
├─ LICENSE
└─ README.md
```

## 🤝 贡献

欢迎 Issue 和 PR：

- 反馈无法读取的微信版本
- 改进 wxgf 转码 / 兼容性
- 优化界面细节

提交前请确认 `build.bat` 能正常编译。

## 📄 License

[MIT](LICENSE) © 2026 N0tsLabs

## 🙏 致谢

密钥提取与容器格式的思路参考了微信数据解密社区的研究，包括
[TANGandXue/wcdb-key-tool](https://github.com/TANGandXue/wcdb-key-tool)
以及微信表情解析相关开源项目。本项目的实现为独立的 C# 单文件程序。

---

> 仅用于个人表情备份与整理。请遵守微信用户协议和当地法律法规，不要传播他人付费表情包或用于商业用途。
