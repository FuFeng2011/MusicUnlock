# 音乐解锁（Music Unlock）

本地离线解密主流音乐平台的加密音频，转换为通用音频格式（FLAC / MP3 / OGG / M4A 等，按解密后的真实音频格式自动判定）。
纯本地处理，文件不会上传到任何网络服务。

当前正式版：**2.0.0**，是使用 C# / .NET 10 / WPF 全面重做的原生 Windows 桌面程序。

项目主页：[FuFeng2011/MusicUnlock](https://github.com/FuFeng2011/MusicUnlock)
它交付为**一个自包含的 EXE**：下载或复制这一个文件，双击即用；复制到别的文件夹、U 盘或另一台 64 位 Windows 10/11 电脑也能直接用，不需要安装器、管理员、Python、WebView2 或另装 .NET 运行库。

## 下载与使用

1. 取得 `MusicUnlock-2.0.0.exe`，约 97.1 MB。它本身就是完整程序，不需要同目录的 DLL、文件夹或压缩包。
2. 放到任意有写权限的位置，双击打开即可；桌面的同名文件可以直接使用，也会随你复制走。

- 把加密音乐文件拖进窗口，或点拖放区选择文件，支持一次选多个；处理中也可继续添加，会按顺序逐首解密。
- 每行显示原格式、文件名与状态。成功会写「已保存为 …」，NCM 带封面时注明「含封面」；失败用红色中文说明原因，不影响其他歌曲。
- 默认保存在当前用户「音乐」文件夹下的「音乐解锁」，可在窗口底部「更改…」更换并记住。
- 「打开输出文件夹」会打开保存位置；「清空」只清除窗口里的列表和统计，不删除任何文件。
- 默认窗口紧凑尺寸为 900 × 600；仍可自由缩放，最小尺寸 720 × 560。
- 界面只跟随 Windows 的浅色 / 深色模式，没有手动切换选项；支持键盘操作（Tab、Enter / 空格、Esc）和高 DPI。窗口标题栏与页面共用同一片渐变背景，最小化、最大化 / 还原、关闭在右上角，没有独立的标题栏色块。
- 右下角的圆圈问号打开统一的「帮助与关于」只读页面：疑难解答、Agent 接入指令、版本号 `2.0.0`、版本号下方的 GitHub 地址和作者扶风。整页可以选中任意文字按 Ctrl+C 复制，但不能修改；底部「复制Agent接入指令」只复制 Agent 那一段。

> 普通解密不安装任何组件。程序只会读写你的保存位置配置和转换输出；只有使用 Agent 接入时才按需释放内置的配套命令行与技能脚本。

## 支持格式

| 平台 | 输入格式 | 密钥来源 |
|---|---|---|
| 网易云音乐 | `.ncm` | 文件内嵌，离线解密；自动按「歌名 - 歌手」命名并提取封面 |
| 酷狗音乐 | `.kgm`（新旧）、`.kgma`、`.kge`、`.vpr` | 文件内嵌（v2/v3 静态密钥），离线解密 |
| 酷狗音乐 | `.kgg`（最新，KGM v5 动态密钥） | 本机酷狗密钥库 `KGMusicV3.db`，自动发现（见下） |
| QQ 音乐 | `.qmc0/2/3/4/6/8`、`.qmcflac`、`.qmcogg`、`.tkm`、`.bkc*`、`.mflac`、`.mflac0`、`.mflac1`、`.mgg`、`.mgg0`、`.mgg1`、`.mggl`、`.mmp4` 及十六进制别名 `.6d7033` 等 | v1 静态密钥 / v2 内嵌 EKey（QTag、PCv1 尾部），离线解密 |
| QQ 音乐 | 新版 STag / MusicEx 尾部（部分新 `.mflac`/`.mgg`） | 文件不含密钥：需本机 QQ 密钥库或手动提供 ekey（见下） |
| 酷我音乐 | `.kwm` | 文件内嵌，离线解密 |
| 喜马拉雅 | `.xm`（PC 版）、`.x2m`、`.x3m`（手机旧版） | 文件内嵌，离线解密 |

部分客户端会在加密后缀后再追加伪音频后缀（如 `song.kgg.flac`），窗口和命令行都会自动剥离后识别。
输出扩展名按解密后的音频头部判定：flac / mp3 / ogg / aac / m4a / m4b / mp4 / wav / ape / wma / mka / dff。

### 动态密钥说明

- **酷狗 KGG**：自动读取 `%APPDATA%\KuGou8\KGMusicV3.db`（只在内存中解密，明文密钥不落盘、不修改客户端数据）。歌曲必须是在本机酷狗下载或缓存过的。也可用 `--kugou-db <路径>` 或环境变量 `MUSICUNLOCK_KUGOU_DB` 指定其他密钥库。
- **QQ 音乐 STag/MusicEx**：用 `--qq-db <player_process_db 路径>` 或 `--qq-ekey <base64 密钥>` 提供密钥；环境变量 `MUSICUNLOCK_QQ_DB` / `MUSICUNLOCK_QQ_EKEY` 对桌面版同样生效。密钥须来自你自己登录的 QQ 音乐客户端本地数据，本工具不联网取钥。
- 缺少密钥时会明确提示，不会输出损坏的音频文件。

## 命令行与 Agent 接入

Agent 所需的命令行和技能脚本也内嵌在同一个 EXE 里，平时不释放。打开帮助页或点「复制Agent接入指令」时，程序会按需把它们放到当前用户的 `%LOCALAPPDATA%\MusicUnlock\Agent-2.0.0\`：

- `MusicUnlock.Cli.exe`：与窗口版共用内核的原生命令行。
- `agent-skill\SKILL.md` 和 `agent-skill\scripts\run.ps1`：可复制到任意 AI 工具的技能目录。
- `%LOCALAPPDATA%\MusicUnlock\AgentDir.txt`：只记录上述配套目录，让复制出去的技能脚本能找到 CLI。

这些是应用数据目录里的按需缓存，不是安装，不写卸载项；EXE 所在目录保持只有它自己。把 EXE 单独复制到其他文件夹后，功能仍然完整。

```powershell
$cli = "$env:LOCALAPPDATA\MusicUnlock\Agent-2.0.0\MusicUnlock.Cli.exe"
& $cli capabilities --json
& $cli convert ".\Music\*.kgg" ".\Music\ncm" --output-dir ".\out" --json
```

- `convert` 支持单个文件、多个文件、目录（处理该目录顶层支持的格式）及 `*`、`?` 通配符；选项有 `--output-dir`、`--json`、`--kugou-db`、`--qq-db`、`--qq-ekey`。省略输出目录时保存到「音乐」文件夹下的「音乐解锁」。
- JSON 的 `outputs[]` 含 `file`、`status`（`ok` / `error`）；成功时另有 `out`、`ext`、`name`、`cover`、`kind`，失败时有 `error`。全部成功退出码为 0，否则为 1；参数错误退出码为 2。
- `capabilities --json` 返回 `version`（正式版为 `2.0.0`）、`input_formats`、`output_formats`、`engine`。

复制到 AI 技能目录后的启动方式：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "<技能目录>\scripts\run.ps1" capabilities --json
```

`run.ps1` 依次查找 `MUSICUNLOCK_CLI`、自身旁边的程序、`AgentDir.txt` 指向的配套 CLI。

## 原生工程结构

- `native\MusicUnlock.Core\`：C# 解密内核，负责格式识别、QMC/TEA/EKey、NCM、KGM/KGG/KGMA/VPR、KWM、XM/X2M/X3M、AES/SQLite 只读取钥、命名与落盘。
- `native\MusicUnlock.App\`：WPF 原生窗口，浅深主题、标题栏与主页一体、拖放与队列、后台解密、设置、只读帮助与关于页、高 DPI。`Assets\AGENT-SETUP.txt` 是指令模板；Agent 技能与命令行作为嵌入资源打进最终单文件 EXE，首次使用 Agent 时按需释放。
- `native\MusicUnlock.Cli\`：面向自动化与 Agent 的控制台程序，也以单文件方式嵌入 GUI。
- `native\MusicUnlock.Tests\`：原生回归测试与合成样本，不依赖 Python 或真实歌曲。
- `build\build_native_release.ps1`：一条命令先生成自包含单文件 CLI，再把它嵌入 GUI，发布最终唯一 EXE、校验值并复制到桌面。
- 根目录的 `core.py`、`qmc.py`、`extra_formats.py`、`ximalaya_maps.py`、`cli.py`、`app.py`、`web\` 是旧 Python 1.0.0 实现，保留用于对照与历史存档，不属于正式版的运行依赖。

## 构建、测试与打包

需要 .NET SDK 10，用户运行成品不需要安装 SDK。在仓库根目录执行：

```powershell
# 原生回归测试
dotnet run --project native\MusicUnlock.Tests\MusicUnlock.Tests.csproj -c Release

# 重新生成单文件 EXE 并更新校验值与桌面副本
& .\build\build_native_release.ps1
```

- 交付：`dist\MusicUnlock-2.0.0.exe`，101,816,010 字节，约 97.1 MB；运行时无同目录依赖，自带 .NET 运行时和 Agent 配套组件。
- 单文件压缩会让运行时在本地解包映射，空闲工作集约 215–225 MB、私有内存约 134–145 MB，仍明显低于旧 WebView 版约 459 MB；启动约 1–2 秒，空闲 CPU 接近 0。Agent 配套组件只在打开帮助页或复制接入指令时释放，首次约 0.7 秒。若以后更看重最低内存而不是单文件，可改回共享运行时目录。
- 原生回归 30 项（27 个格式/缺钥/截断样本，含经典 NCM 与新版零偏移 NCM + 版本与格式清单、重名不覆盖、损坏输入不落盘）。另做过真实酷狗 KGG 逐字节对拍、CLI 27 项端到端、把最终 EXE 单独复制到含空格的其他目录后的运行与 Agent 配套释放实测。旧 Python 自检仍保留，但原生发布不依赖它们。

## 边界

- QQ 音乐最新加密文件（STag / MusicEx 且本机无对应密钥）无法离线解密，会给出明确错误提示。
- 已停服平台及算法未公开的格式不在支持范围。
- 解密结果保留原始音质，不做转码；输出格式取决于源文件实际编码。
- 仅支持 64 位 Windows 10（1809 及以上）/ Windows 11。

## ⚠️ 使用声明

- 本工具仅用于转换**你个人合法获得或缓存的音乐文件**（例如你已购买/订阅后下载到本机的文件）。
- **请勿**将其用于破解付费限制、绕过授权，或传播、贩卖任何音乐内容。由此产生的一切后果由使用者自行承担。

## 许可证

本项目当前以 GNU Affero General Public License v3.0 或更新版本（AGPL-3.0-or-later）发布，详见 [LICENSE](LICENSE)。核心算法移植与第三方运行时依赖见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
