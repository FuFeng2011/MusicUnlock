---
name: music-unlock
description: Convert encrypted audio from NetEase (.ncm), Kugou (.kgm/.kgma/.kge/.vpr/.kgg), QQ Music (.qmc*/.mflac/.mgg), Kuwo (.kwm) and Ximalaya (.xm/.x2m/.x3m) to universal FLAC/MP3 locally. Trigger when the user asks to 解锁/解密/转换 网易云 ncm、酷狗 kgm/kgma/kgg、QQ 音乐 qmc/mflac、酷我 kwm、喜马拉雅 xm 音乐, batch-convert cached songs, or open the 音乐解锁 window.
---

# Music Unlock（音乐解锁）

本地离线解密网易云、酷狗、QQ 音乐、酷我、喜马拉雅的加密音频，
输出通用音频格式（FLAC / MP3 / OGG / M4A 等，按解密后的真实格式判定）。
原生 Windows 工具（C# / .NET），纯本地处理，不上传网络，不需要 Python。
正式版本：2.0.0（也可用 `capabilities --json` 返回的 `version` 确认）。

工具本体：单个免安装 `MusicUnlock-2.0.0.exe`（窗口界面）。点「复制Agent接入指令」时，程序会把内置的 `MusicUnlock.Cli.exe` 和技能脚本释放到当前用户的 `%LOCALAPPDATA%\MusicUnlock\Agent-2.0.0\`，并写 `AgentDir.txt` 位置记录；不是安装，不需要管理员。
`run.ps1` 会优先从 `MUSICUNLOCK_CLI`、自己旁边的程序目录或 `AgentDir.txt` 找到 CLI，也可复制到各 AI 工具的用户级 skills 目录后直接使用。
统一入口（把 <skill 目录> 换成本文件所在目录）：

`powershell -NoProfile -ExecutionPolicy Bypass -File "<skill 目录>\scripts\run.ps1" <command> <args...>`

## 命令

1. 转换单个或多个文件（支持 `*`、`?` 通配符和整个目录）：

   `... run.ps1 convert <文件或目录或通配符...> --output-dir <输出目录> --json`

   输出 JSON 的 `outputs[]`：成功项含 `status`=`ok`、`out`（完整输出路径）、`ext`、`name`、`cover`（无封面为 null）、`kind`；失败项含 `status`=`error`、`error`（中文原因）。全部成功退出码 0，否则 1。
   省略 `--output-dir` 时保存到当前用户「音乐」文件夹下的「音乐解锁」。
   例：`convert "D:\Music\*.kgg" "D:\Music\ncm" --output-dir "D:\Music\out" --json`。
   酷狗 kgg 自动使用本机 `KGMusicV3.db`；QQ 新尾部可传 `--qq-db <路径>` 或 `--qq-ekey <密钥>`，也可用环境变量
   `MUSICUNLOCK_KUGOU_DB` / `MUSICUNLOCK_QQ_DB` / `MUSICUNLOCK_QQ_EKEY`。

2. 查看支持格式与版本：

   `... run.ps1 capabilities --json`
   返回 `version`、`input_formats`、`output_formats`、`engine`。

3. 打开图形界面：

   直接双击单个 `MusicUnlock-2.0.0.exe`，把它复制到任何其他有写权限的文件夹后双击也同样可用。
   把文件拖进窗口或点拖放区选择即可；也可以把文件路径作为参数交给窗口版。
   结果默认保存在当前用户「音乐」文件夹下的「音乐解锁」，可在窗口底部「更改…」里换位置。

## 注意事项

- 输出扩展名由解密后音频魔数自动判定，不要手动指定输出格式。
- NCM 会读取内嵌元数据命名为「歌名 - 歌手」并提取封面为 `<名>.cover.jpg/png`；其他格式用源文件名（剥离 `.kgg.flac` 之类的伪后缀）。
- 缺少密钥时返回明确的中文错误，不会输出损坏的音频文件。
- 不覆盖已有同名文件，自动追加 " (2)"。
- 只处理用户自己下载/缓存的音乐；拒绝批量处理来源不明的整目录抓取。