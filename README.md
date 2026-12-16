# 微信表情导出 · 轻量版

> 从本机微信里读取商店表情合集和“我的表情”，按名字分类、一键导出。
> **整个软件只有一个约 70 KB 的 exe，不联网、不安装运行库、不需要 Python / Node / 数据库。**

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?logo=windows)](https://github.com/N0tsLabs/wechat-emoji-lite)
[![Size](https://img.shields.io/badge/size-70%20KB-brightgreen)](https://github.com/N0tsLabs/wechat-emoji-lite/releases/latest)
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
- **找不到数据目录时有三重兜底**：内存路径 → 默认文档目录 → 全盘兜底搜索；也可以点右上角「数据目录」手动指定（会记住）。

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

1. 检测 `Weixin.exe` 进程（微信 3.x 不支持，会给出明确提示）。
2. 读取微信进程内存，收集：
   - 当前登录账号的数据路径（支持 `xwechat_files` 在自定义位置，也支持不叫 `xwechat_files` 的目录名：按 `wxid_xxx\db_storage`、`wxid_xxx\business\emoticon` 这类路径特征反推）；
   - 账号级 `seed`。
   同时结合默认目录 `%USERPROFILE%\Documents\xwechat_files` 枚举所有候选账号。
3. **锁定当前登录账号**：用每个候选账号的表情文件去验证内存里的 `seed`。
   能通过验证的才是当前登录账号；不再依赖目录修改时间或文件大小去猜，也不会被同机其它账号干扰。
4. **找不到时的兜底**：
   - 内存路径和默认目录都没有定位到当前账号时，自动枚举本机所有固定盘/移动盘查找 `xwechat_files`（系统盘只扫浅层，其他盘更深，带时间预算，一般 10～25 秒）；
   - 仍然找不到，可点右上角 **「数据目录」** 手动选择 `xwechat_files` 文件夹、`wxid_...` 账号文件夹或它们的上级目录，选择结果会保存到 `%APPDATA%\wechat-emoji-lite\datadir.txt`，下次自动使用。
5. 派生表情文件密钥：`key = md5(seed + wxid + "EMOTICON")`。
6. 从 `Weixin.exe` 内存中扫描 WCDB `Config.Cipher` 对象，还原并校验 `emoticon.db` 的 SQLCipher 密钥。
7. 用 Windows 自带的 `winsqlite3.dll` 读取：
   - `kStoreEmoticonPackageTable`（合集名）
   - `kStoreEmoticonFilesTable`（合集内表情与顺序）
   - `kStoreEmoticonCaptionsTable`（每个表情的名字）
   - `kFavEmoticonOrderTable` / `kNonStoreEmoticonTable`（我的表情）
8. 解密 `PersistStore` 容器，按图片结构切分，用 md5 与数据库记录匹配，按名字导出。
9. 可选：用 ffmpeg 将 `wxgf`（微信 HEVC 动图）转换为 GIF / PNG。

## ⚠️ 说明与限制

- 只读取**当前登录账号**；切换账号后点“刷新”即可。同机其它账号不会被误选。需要导出其它账号时，可退出当前微信、登录目标账号后再刷新（或点「数据目录」手动指向对应账号目录）。
- 只显示**本机已经缓存**的表情包。某个合集没下载过，先在微信里打开一次，再刷新。
- **自定义数据目录**：登录状态下微信会打开数据文件，完整路径会出现在进程内存里，一般都能自动找到；找不到时还有全盘兜底搜索和「数据目录」手动选择。
- 全盘兜底搜索是**有预算的**（系统盘浅层 + 其他盘更深，约 10～25 秒）；数据放在系统盘很深的自定义目录时可能搜不到，此时用「数据目录」手动选择即可。
- 新登录、还没用过表情的账号：会显示“已检测到账号，但还没有可导出的表情缓存”，而不是误报“检测不到”。
- “我的表情”里可能包含你曾经保存过的零散商店表情；程序会自动跳过已归入合集的重复项。
- 仅支持微信 4.x（`Weixin.exe`）。微信 3.x（`WeChat.exe`）会明确提示不支持。
- `wxgf` 转码需要 ffmpeg，程序会自动查找：
  - 程序同目录的 `ffmpeg.exe`
  - 系统 `PATH`
  - `%USERPROFILE%\.vscode\extensions\*\bin\ffmpeg.exe`
  找不到时保留 `.wxgf` 原文件，并在状态栏提示。
- 微信版本更新可能改变内存结构，导致密钥读取失败；错误信息会带上微信版本号，欢迎提 Issue。
- 需要读取微信进程内存，个别安全软件可能提示，请允许或加入白名单。
- 如果微信以管理员身份运行，本程序也需要“以管理员身份运行”。

## 🧪 常见问题

**打开没有反应 / 提示缺少 .NET？**
Windows 10/11 默认自带 .NET Framework 4.8。极少数精简系统需要手动安装。

**提示“没有检测到正在运行的微信”**
确认微信已经打开，并且任务管理器里是 `Weixin.exe`（微信 4.x）。
如果只看到 `WeChat.exe`，那是微信 3.x，本工具暂不支持。

**提示“检测到旧版微信 3.x”**
本工具只支持微信 4.x。请升级微信后再使用。

**提示“已检测到微信正在运行，但没有找到账号数据目录” / 检测不到登录**
- 确认已经完成登录，不是停在扫码/登录界面。
- 登录后至少打开一次聊天窗口，再点“刷新”。
- 程序会依次尝试：微信进程内存中的账号路径 → 默认 `文档\xwechat_files` → 全盘兜底搜索（固定盘/移动盘）。
- 仍然找不到时，点右上角 **「数据目录」**，手动选择 `xwechat_files` 文件夹或里面的 `wxid_...` 账号文件夹；选好后会自动记住并重新读取。
- 首次登录、还没打开过任何聊天时，可能暂时读不到路径，稍等几秒重新“刷新”或手动选择目录。

**提示“已检测到微信账号，但本机还没有可导出的表情缓存”**
说明登录检测成功，只是还没有本地表情。在微信里打开一次表情面板或用一下表情，再点“刷新”。

**提示“未能提取表情密钥” / “未能解密表情数据库”**
- 确认微信已登录，且不是刚启动（等几秒再点“刷新”）。
- 如果微信是管理员启动的，右键程序 → 以管理员身份运行。
- 错误弹窗里会显示微信版本号；如果刚升级过微信，可能是新版本暂不兼容，欢迎带版本号反馈。
- 详细诊断会写入 `%TEMP%\wechat-emoji-lite.log`，反馈问题时可以一起附上。

**为什么只有部分合集？**
微信只把打开过/使用过的表情包缓存到本机。在微信表情面板里点开对应合集，再刷新。

**动图导出后是 `.wxgf`？**
安装 ffmpeg 并加入 PATH，或把 `ffmpeg.exe` 放到程序旁边再导出。

**导出的表情有重复？**
合集和“我的表情”是两个独立分类；如果你在两边都选，会出现同一张图。再导出会直接覆盖同名文件。

## 📝 更新日志

### v1.0.2
- **全盘兜底搜索**：内存路径和默认目录都找不到当前账号时，自动枚举本机固定盘/移动盘查找 `xwechat_files`（系统盘浅层、其它盘更深，带时间预算，约 10～25 秒）。
- **「数据目录」按钮**：右上角新增手动选择入口，可选择 `xwechat_files`、`wxid_...` 账号目录或上级目录；选择结果保存到 `%APPDATA%\wechat-emoji-lite\datadir.txt`，下次自动使用。
- **不再依赖 `xwechat_files` 目录名**：从进程内存里的 `wxid_...\db_storage`、`wxid_...\business\emoticon` 路径特征反推账号目录，自定义目录改名也能识别。
- 手动选择的目录优先级最高；手动目录无效时会回退到自动检测。
- 程序体积约 70 KB。

### v1.0.1
- **重写账号识别与登录检测**：不再按目录修改时间猜账号，而是从微信进程内存获取当前登录账号路径，并用 `seed` 验证候选账号。
- **支持自定义数据目录**：微信文件不在 `文档\xwechat_files`（例如放在 D 盘）也能从进程内存路径发现。
- **多账号不再误锁**：同一台电脑登录过多个账号时，自动锁定当前登录的那个。
- 新登录、尚无表情缓存的账号会显示明确提示，不再报“未检测到”。
- 错误提示区分：未运行微信 / 微信 3.x / 权限不足 / 未登录 / 没有表情缓存 / 版本不兼容。
- 错误信息附带微信版本号，并写入 `%TEMP%\wechat-emoji-lite.log` 方便反馈。
- 优化内存扫描速度，启动读取约 5～10 秒。

### v1.0.0
- 首个版本：商店合集与“我的表情”读取、搜索、勾选、分类导出、重复覆盖。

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
