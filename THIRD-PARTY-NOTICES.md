# Third-Party Notices

本项目的核心解密算法最初由旧 Python 实现移植/改写自以下开源项目，现已重写为原生 C# 内核（`native\MusicUnlock.Core`）。原生文件名与旧 Python 参考文件并列注明。下列项目各自保留其版权与许可证；本项目以 AGPL-3.0-or-later 发布（见 LICENSE）。

## davidxuang/MusicDecrypto

- 用途：酷狗新格式（.kgm / .kgma / .vpr）T2 / T3 加密算法的参考实现（旧 `core.py` 的 `_t2_decrypt` / `_t3_decrypt` / `_md5_swapped` 与头部布局；原生 `Kugou.cs`、`KugouTables.cs` 对应移植）；喜马拉雅 XM 桌面版 ID3 密钥帧与双层 AES 流程、X2M/X3M 映射表资源（旧 `extra_formats.py`、`ximalaya_maps.py` 由其 `MusicDecrypto.Library/Vendor/Ximalaya/x2m_map.bin`、`x3m_map.bin` 转换；原生 `Ximalaya.cs`、`XimalayaMaps.cs` 对应移植）；KWM/QMC 算法交叉参照。
- 许可证：仓库整体 AGPL-3.0；核心库 MusicDecrypto.Library 为 LGPL-2.1-or-later（见其 csproj），均与本项目 AGPL-3.0-or-later 兼容。
- 仓库：https://github.com/davidxuang/MusicDecrypto

## 0x77fe/AudioDecrypt

- 用途：酷狗旧版 .kgm（MaskV2PreDef 方案）解密算法及常量表的参考实现（旧 `core.py` 的 `kgm_legacy_decrypt` 与 TABLE1 / TABLE2 / MASK_V2_PREDEF；原生 `KugouTables.cs`、`Kugou.cs` 对应移植）。
- 许可证：GNU General Public License v3.0 (GPL-3.0)。
- 仓库：https://github.com/0x77fe/AudioDecrypt

## Aaron-gx/KGG-Decryptor

- 用途：酷狗 KGG（KGM v5）头部布局、audio_hash → 本机密钥库取钥流程、酷我 KWM 解密算法的参考实现（旧 `extra_formats.py` 中 `kgg_decrypt` / `kwm_decrypt`；原生 `Kugou.cs`、`Kuwo.cs` 对应移植）。
- 许可证：MIT。
- 仓库：https://github.com/Aaron-gx/KGG-Decryptor

## rallait/kugou-kgg-decryptor

- 用途：酷狗桌面端 KGMusicV3.db 魔改 SQLCipher 的逐页 AES-128-CBC 解密算法（页密钥 / 页 IV 派生、首页头修复）的参考（旧 `extra_formats.py` 中 `_decrypt_kugou_db` / `_page_key` / `_page_iv`；原生 `Kugou.cs` 的 `DecryptKeyDb` 等对应移植）。
- 许可证：GPL-3.0（与本项目 AGPL-3.0-or-later 兼容）。
- 仓库：https://github.com/rallait/kugou-kgg-decryptor

## mzj3920/qqmusic-decrypt

- 用途：QQ 音乐 QMC v1/v2、腾讯 TEA（16 轮 + 变体 CBC）、EKey v1/v2 双层解密、Map/RC4 流密码、QTag/STag/MusicEx/PCv1 尾部解析与本地密钥库查询的 Python 参考实现（旧 `qmc.py` 及原生 `Qmc.cs` 据此改写）；`test_formats.py` 的黄金向量经其 `tests/check_wasm.py` 与 unlock-music 官方 WASM 对拍生成，原生回归样本继承这些合成向量。
- 许可证：该仓库未附许可证文件；其自述算法以 unlock-music 项目官方 Rust 实现（lib_um_crypto_rust，MIT）为参照移植。本模块为独立改写，按本项目 AGPL-3.0-or-later 发布。
- 仓库：https://github.com/mzj3920/qqmusic-decrypt

## 网易云 NCM 文件结构（经典 ncmdump 布局）

- 用途：NCM 文件头布局、keybox 掩码构建与封面区解析的参照（旧 `core.py` 中 `ncm_decrypt`；原生 `Ncm.cs`）。
- 该文件结构为多年公开流传的社区知识，最早的公开实现来自 unlock-music 项目及 ncmdump 系列工具；本项目实现独立编写，未直接复制其代码。

## 原生运行时与依赖（随自带运行时发布）

- **.NET 10 Runtime / Windows Desktop Runtime（WPF）**：原生窗口与命令行自包含发布内嵌微软 .NET Runtime，许可证 MIT；版权归 .NET Foundation and Contributors。https://github.com/dotnet/runtime
- **Microsoft.Data.Sqlite**：原生内核读取酷狗 / QQ 本地 SQLite 密钥库的 ADO.NET 提供程序，许可证 MIT。https://github.com/dotnet/efcore
- **SQLitePCLRaw**（core / provider.e_sqlite3 / batteries_v2）：Microsoft.Data.Sqlite 的传递依赖，许可证 Apache-2.0。https://github.com/ericsink/SQLitePCL.raw
- **SQLite**（`e_sqlite3.dll`）：SQLite 核心为 Public Domain。https://www.sqlite.org/copyright.html
- .NET 运行时与 SQLite 的许可证全文随各自包发布；本机 NuGet 缓存 `%USERPROFILE%\.nuget\packages` 中可查。

## 旧 Python 实现的运行时依赖（仅旧版 / 对照测试使用）

### PyCryptodome

- 用途：旧 Python 版运行时依赖，NCM 元数据与密钥、酷狗密钥库页解密、喜马拉雅 XM 的 AES 解密。原生 `MusicUnlock.Core` 改用 .NET 内置密码学 API，不再依赖 PyCryptodome。
- 许可证：BSD 2-Clause License 及 Public Domain（详见其项目）。
- 仓库：https://github.com/Legrandin/pycryptodome
