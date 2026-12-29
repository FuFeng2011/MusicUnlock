# -*- coding: utf-8 -*-
# SPDX-License-Identifier: AGPL-3.0-or-later
"""网易/酷狗之外的容器：酷我 KWM、喜马拉雅 XM/X2M/X3M，以及酷狗 KGG 的本机取钥。"""
import base64
import hashlib
import os
import sqlite3
import struct

from Crypto.Cipher import AES

from ximalaya_maps import X2M_MAP, X3M_MAP


def _skip_tags(data):
    off = 0
    for _ in range(5):
        b = data[off:off + 32]
        if b[:3] == b'ID3' and len(b) >= 10 and not any(x & 0x80 for x in b[6:10]):
            off += 10 + ((b[6] << 21) | (b[7] << 14) | (b[8] << 7) | b[9])
        elif b[:8] == b'APETAGEX' and len(b) >= 16:
            off += 32 + int.from_bytes(b[12:16], 'little')
        elif b[:3] == b'TAG':
            off += 128
        else:
            break
    return off


def _looks_mp3(b):
    if len(b) < 4 or b[0] != 0xFF or (b[1] & 0xE0) != 0xE0:
        return False
    version, layer = (b[1] >> 3) & 3, (b[1] >> 1) & 3
    return version != 1 and layer != 0 and (b[2] >> 4) not in (0, 15) and ((b[2] >> 2) & 3) != 3


def sniff_audio(data):
    """按明文头判断真实音频扩展名；不认识返回 None。"""
    if len(data) < 4:
        return None
    off = _skip_tags(data)
    buf = data[off:]
    ext = {b'fLaC': 'flac', b'OggS': 'ogg', b'FRM8': 'dff', b'\x30\x26\xb2\x75': 'wma',
           b'RIFF': 'wav', b'MAC ': 'ape', b'\x1a\x45\xdf\xa3': 'mka'}.get(buf[:4])
    if ext:
        return ext
    if len(buf) < 8:
        return None
    if (int.from_bytes(buf[:4], 'big') & 0xFFF60000) == 0xFFF00000:
        return 'aac'
    if _looks_mp3(buf):
        return 'mp3'
    if buf[4:8] == b'ftyp':
        major = buf[8:12]
        if major in (b'NDAS', b'M4A ') or major[:3] == b'M4A':
            return 'm4a'
        if major[:3] == b'M4B':
            return 'm4b'
        return 'mp4' if len(major) == 4 and all(32 <= c < 127 for c in major) else None
    return None


# ------------------------------------------------------------------ 酷我 KWM
KWM_MAGICS = (b'yeelion-kuwo-tme', b'yeelion-kuwo\x00\x00\x00\x00')
KWM_KEY = b'MoOtOiTvINGwd2E6n0E1i7L5t2IoOoNk'


def kwm_decrypt(data):
    if len(data) < 0x400 or data[:16] not in KWM_MAGICS:
        raise ValueError('不是有效的酷我 KWM 文件')
    digits = str(struct.unpack_from('<Q', data, 0x18)[0]).encode('ascii')
    mask = bytes(a ^ b for a, b in zip(KWM_KEY, (digits * ((32 + len(digits) - 1) // len(digits)))[:32]))
    audio = bytes(v ^ mask[i & 31] for i, v in enumerate(data[0x400:]))
    ext = sniff_audio(audio)
    if not ext:
        raise ValueError('酷我 KWM 解密结果不是可识别的音频')
    return audio, ext


# ---------------------------------------------------- 酷狗 KGG (KGM v5 动态密钥)
KGG_MASTER = bytes([0x1D, 0x61, 0x31, 0x45, 0xB2, 0x47, 0xBF, 0x7F, 0x3D, 0x18, 0x96, 0x72, 0x14, 0x4F, 0xE4, 0xBF,
                    0, 0, 0, 0, 0x73, 0x41, 0x6C, 0x54])
SQLITE_HEADER = b'SQLite format 3\x00'
_KG_CACHE = {}


def _u32(x):
    return x & 0xFFFFFFFF


def _iv_seed(seed):
    v = _u32(_u32(seed * 0x9EF4) - _u32((seed // 0xCE26) * 0x7FFFFF07))
    return _u32(v + 0x7FFFFF07) if v & 0x80000000 else v


def _page_iv(page):
    p, buf = page + 1, bytearray(16)
    for i in range(0, 16, 4):
        p = _iv_seed(p)
        buf[i:i + 4] = p.to_bytes(4, 'little')
    return hashlib.md5(bytes(buf)).digest()


def _page_key(page):
    mk = bytearray(KGG_MASTER)
    mk[0x10:0x14] = page.to_bytes(4, 'little')
    return hashlib.md5(bytes(mk)).digest()


def _decrypt_kugou_db(data):
    """在内存中解开酷狗桌面端 KGMusicV3.db；明文密钥不落盘。"""
    if data.startswith(SQLITE_HEADER):
        return data
    if len(data) < 0x400 or len(data) % 0x400:
        raise ValueError('酷狗密钥库长度异常')
    buf = bytearray(data)
    o10 = int.from_bytes(buf[0x10:0x14], 'little')
    o14 = int.from_bytes(buf[0x14:0x18], 'little')
    v6 = (((o10 & 0xFF) << 8) | ((o10 & 0xFF00) << 16)) & 0xFFFFFFFF
    if not (o14 == 0x20204000 and _u32(v6 - 0x200) <= 0xFE00 and (_u32(v6 - 1) & v6) == 0):
        raise ValueError('酷狗密钥库格式不符，客户端可能已更换加密方案')
    buf[0x10:0x18] = buf[0x08:0x10]
    buf[0x10:0x400] = AES.new(_page_key(1), AES.MODE_CBC, _page_iv(1)).decrypt(bytes(buf[0x10:0x400]))
    buf[:16] = SQLITE_HEADER
    for pg in range(2, len(buf) // 0x400 + 1):
        off = (pg - 1) * 0x400
        buf[off:off + 0x400] = AES.new(_page_key(pg), AES.MODE_CBC, _page_iv(pg)).decrypt(bytes(buf[off:off + 0x400]))
    if not buf.startswith(SQLITE_HEADER):
        raise ValueError('酷狗密钥库解密失败')
    return bytes(buf)


def kugou_key_map(db_path=None):
    paths = [db_path] if db_path else [os.environ.get('MUSICUNLOCK_KUGOU_DB'),
        os.path.expandvars(r'%APPDATA%\KuGou8\KGMusicV3.db'), os.path.expandvars(r'%APPDATA%\Kugou\KGMusicV3.db'),
        os.path.expandvars(r'%LOCALAPPDATA%\KuGou8\KGMusicV3.db'), os.path.expandvars(r'%APPDATA%\KuGou\KGMusicV3.db')]
    path = next((p for p in paths if p and os.path.isfile(p)), None)
    if not path:
        raise ValueError('这台电脑上没有找到酷狗的密钥库。请先用酷狗把这首歌下载一次，再回来重试。')
    st = os.stat(path)
    sig = (st.st_mtime_ns, st.st_size)
    hit = _KG_CACHE.get(path)
    if hit and hit[0] == sig:
        return hit[1]
    with open(path, 'rb') as f:
        plain = _decrypt_kugou_db(f.read())
    conn = sqlite3.connect(':memory:')
    try:
        conn.deserialize(plain)
        keys = {}
        for query in ("SELECT EnHash, EnKey FROM DownloadItem WHERE EnKey IS NOT NULL AND EnKey != ''",
                      "SELECT EncryptionKeyId, EncryptionKey FROM ShareFileItems WHERE EncryptionKey IS NOT NULL AND EncryptionKey != ''"):
            try:
                rows = conn.execute(query).fetchall()
            except sqlite3.Error:
                continue  # 客户端版本不同，可能只有其中一张密钥表
            for k, v in rows:
                if k and v and k != '0' * 32:
                    keys[k] = v
    except sqlite3.Error as ex:
        raise ValueError('酷狗密钥库读取失败：%s' % ex)
    finally:
        conn.close()
    _KG_CACHE[path] = (sig, keys)
    return keys


def kgg_decrypt(data, db_path=None):
    """KGM v5/KGG：头部 audio_hash 对应本机密钥库里的 ekey；主密钥为 QMC v2 密钥。"""
    if len(data) < 0x48 or data[:16] not in (bytes.fromhex('7cd532eb86027f4ba8afa68e0fff9914'), bytes.fromhex('0528bc96e9e45a4391aabdd07af53631')):
        raise ValueError('不是有效的酷狗 KGG/KGM v5 文件')
    off, version = struct.unpack_from('<II', data, 0x10)
    if version != 5:
        raise ValueError('不是酷狗 KGM v5 文件')
    hlen = struct.unpack_from('<I', data, 0x44)[0]
    if not hlen or hlen > len(data) - 0x48:
        raise ValueError('KGG 音频哈希长度异常')
    audio_hash = data[0x48:0x48 + hlen].decode('utf-8', 'replace').rstrip('\x00')
    keys = kugou_key_map(db_path)
    ekey = keys.get(audio_hash)
    if not ekey:
        raise ValueError('酷狗里没有这首歌的密钥。请先用酷狗把这首歌下载一次，再回来重试。')
    if off < 0x48 + hlen or off >= len(data):
        raise ValueError('KGG 音频偏移异常')
    from qmc import ekey_decrypt, make_qmc2_cipher
    try:
        master = ekey_decrypt(str(ekey).strip())
    except Exception as ex:
        raise ValueError('酷狗动态密钥解析失败：%s' % ex)
    audio = make_qmc2_cipher(master).decrypt(data[off:], 0)
    ext = sniff_audio(audio)
    if not ext:
        raise ValueError('KGG 解密结果不是可识别的音频，可能密钥不匹配或文件损坏')
    return audio, ext


# ----------------------------------------------------------- 喜马拉雅 .xm (PC)
def _unsyncsafe(b):
    if len(b) != 4 or any(x & 0x80 for x in b):
        return 0
    return (b[0] << 21) | (b[1] << 14) | (b[2] << 7) | b[3]


def _id3_text(span):
    if not span:
        return ''
    enc, body = span[0], span[1:]
    if enc == 0:
        s = body.decode('latin-1')
    elif enc == 1:
        s = body.decode('utf-16')
    elif enc == 2:
        s = body.decode('utf-16-be')
    elif enc == 3:
        s = body.decode('utf-8')
    else:
        raise ValueError('XM ID3 文本编码不受支持')
    return s.rstrip('\x00')


def _xm_frames(data, tag_size, major, extended, synch):
    start = 10 + ((4 + extended) if extended else 0)
    end, pos, frames = 10 + tag_size, start, {}
    while pos + 10 <= end:
        fid = data[pos:pos + 4]
        if fid == b'\x00\x00\x00\x00':
            break
        size = _unsyncsafe(data[pos + 4:pos + 8]) if synch else int.from_bytes(data[pos + 4:pos + 8], 'big')
        if size <= 0 or pos + 10 + size > end:
            raise ValueError('XM ID3 帧长度异常')
        frames[fid] = data[pos + 10:pos + 10 + size]
        pos += 10 + size
    return frames


def _pkcs7_unpad(raw):
    if not raw or not 1 <= raw[-1] <= 16 or raw[-raw[-1]:] != bytes([raw[-1]]) * raw[-1]:
        raise ValueError('喜马拉雅 XM 解密：PKCS7 填充无效')
    return raw[:-raw[-1]]


def xm_decrypt(data):
    if len(data) < 10 or data[:3] != b'ID3':
        raise ValueError('不是有效的喜马拉雅 XM（缺少 ID3 头）')
    major, flags = data[3], data[5]
    if major not in (3, 4) or flags & 0x80:
        raise ValueError('不支持的 XM ID3 版本或标志')
    tag_size = _unsyncsafe(data[6:10])
    origin = 10 + tag_size + (10 if flags & 0x10 else 0)
    if not tag_size or origin > len(data):
        raise ValueError('XM ID3 头长度异常')
    extended = 0
    if flags & 0x40:
        extended = _unsyncsafe(data[10:14])
        if not 6 <= extended <= 10:
            raise ValueError('XM ID3 扩展头异常')
    # v2.4 帧长为 synchsafe；v2.3 标准为普通大端。参考实现一律按 synchsafe 读，故两种都试。
    tries = (True, False) if major == 3 else (True,)
    frames = None
    for synch in tries:
        try:
            cand = _xm_frames(data, tag_size, major, extended, synch)
            if all(k in cand for k in (b'TSIZ', b'TSSE', b'TRCK')) and (b'TSRC' in cand or b'TENC' in cand):
                frames = cand
                break
        except (ValueError, UnicodeError):
            pass
    if frames is None:
        raise ValueError('XM 缺少必要的 ID3 密钥帧，或帧格式不受支持')
    try:
        text = lambda k: _id3_text(frames[k])
        size, header = int(text(b'TSIZ')), base64.b64decode(text(b'TSSE'))
        iv = bytes.fromhex(text(b'TENC' if b'TENC' in frames else b'TSRC'))
        key_text = text(b'TRCK').encode('latin-1', 'replace')
    except Exception as ex:
        raise ValueError('XM ID3 密钥帧无效：%s' % ex)
    if len(iv) != 16 or origin + size > len(data):
        raise ValueError('XM IV 或密文长度异常')
    key2 = bytearray(b'123456781234567812345678')
    key_text = key_text[:24]
    if key_text:
        key2[len(key2) - len(key_text):] = key_text
    key1 = b'ximalayaximalayaximalayaximalaya'
    try:
        pwd = _pkcs7_unpad(AES.new(key1, AES.MODE_CBC, iv).decrypt(data[origin:origin + size]))
        pwd = _pkcs7_unpad(AES.new(bytes(key2), AES.MODE_CBC, bytes(key2[:16])).decrypt(base64.b64decode(pwd)))
        out = header + base64.b64decode(pwd)
    except Exception as ex:
        raise ValueError('喜马拉雅 XM 解密失败：%s' % ex)
    return out, sniff_audio(out)


def looks_like_xm(data):
    if data[:3] != b'ID3' or len(data) < 20:
        return False
    # 只读帧头判断存在专属密钥帧即可，不在探测阶段做 AES。
    major, flags = data[3], data[5]
    if major not in (3, 4):
        return False
    tag_size = _unsyncsafe(data[6:10])
    if not tag_size or 10 + tag_size > len(data) + 65536:
        return False
    for synch in (True, False):
        try:
            frames = _xm_frames(data[:10 + tag_size], tag_size, major, 0, synch)
            if all(k in frames for k in (b'TSIZ', b'TSSE', b'TRCK')) and any(k in frames for k in (b'TSRC', b'TENC')):
                return True
        except Exception:
            pass
    return False


# ------------------------------------------- 喜马拉雅手机 .x2m / .x3m (旧版映射)
def ximalaya_mobile_decrypt(data, ext):
    ext = ext.lower().lstrip('.')
    if ext not in ('x2m', 'x3m') or len(data) < 1024:
        raise ValueError('不是有效的喜马拉雅 X2M/X3M 文件')
    table = X2M_MAP if ext == 'x2m' else X3M_MAP
    key = b'xmly' if ext == 'x2m' else b'3989d111aad5613940f4fc44b639b292'
    out = bytearray(data)
    for i in range(1024):
        out[i] = data[table[i]] ^ key[i % len(key)]
    audio = bytes(out)
    return audio, sniff_audio(audio)
