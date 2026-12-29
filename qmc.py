# -*- coding: utf-8 -*-
# SPDX-License-Identifier: AGPL-3.0-or-later
# QMC/TEA 部分改写自 MIT 许可的 qqmusic-decrypt (qmc_decrypt.py)，见 THIRD-PARTY-NOTICES.md。
"""QQ 音乐 QMC v1/v2、mflac/mgg/mgg1/qmc* 等容器解密。"""
import base64
import math
import os
import sqlite3
import struct

from extra_formats import sniff_audio

V1_STATIC_KEY = bytes([
    0xc3, 0x4a, 0xd6, 0xca, 0x90, 0x67, 0xf7, 0x52, 0xd8, 0xa1, 0x66, 0x62, 0x9f, 0x5b, 0x09, 0x00,
    0xc3, 0x5e, 0x95, 0x23, 0x9f, 0x13, 0x11, 0x7e, 0xd8, 0x92, 0x3f, 0xbc, 0x90, 0xbb, 0x74, 0x0e,
    0xc3, 0x47, 0x74, 0x3d, 0x90, 0xaa, 0x3f, 0x51, 0xd8, 0xf4, 0x11, 0x84, 0x9f, 0xde, 0x95, 0x1d,
    0xc3, 0xc6, 0x09, 0xd5, 0x9f, 0xfa, 0x66, 0xf9, 0xd8, 0xf0, 0xf7, 0xa0, 0x90, 0xa1, 0xd6, 0xf3,
    0xc3, 0xf3, 0xd6, 0xa1, 0x90, 0xa0, 0xf7, 0xf0, 0xd8, 0xf9, 0x66, 0xfa, 0x9f, 0xd5, 0x09, 0xc6,
    0xc3, 0x1d, 0x95, 0xde, 0x9f, 0x84, 0x11, 0xf4, 0xd8, 0x51, 0x3f, 0xaa, 0x90, 0x3d, 0x74, 0x47,
    0xc3, 0x0e, 0x74, 0xbb, 0x90, 0xbc, 0x3f, 0x92, 0xd8, 0x7e, 0x11, 0x13, 0x9f, 0x23, 0x95, 0x5e,
    0xc3, 0x00, 0x09, 0x5b, 0x9f, 0x62, 0x66, 0xa1, 0xd8, 0x52, 0xf7, 0x67, 0x90, 0xca, 0xd6, 0x4a,
])
# 含 QQ 音乐安卓/PC 的旧 .qmc*、.bkc*、.tkm、.mflac*、.mgg*、.mmp4 等别名
QQ_EXTS = set('mgg mgg0 mggl mgg1 mflac mflac0 mflac1 mmp4 qmcflac qmcogg qmc0 qmc2 qmc3 qmc4 qmc6 qmc8 '
              'bkcmp3 bkcm4a bkcflac bkcwav bkcape bkcogg bkcwma tkm 666c6163 6d7033 6f6767 6d3461 776176'.split())


def _xor_stream(a, b):
    return (int.from_bytes(a, 'little') ^ int.from_bytes(b, 'little')).to_bytes(len(a), 'little')


def _transform(data, offset, key):
    out = bytearray(data)
    pos, i, total = offset, 0, len(data)
    while i < total:
        if pos <= 0x7FFF:
            take, phase = min(0x8000 - pos, total - i), pos % 128
        else:
            r = pos % 0x7FFF
            take, phase = min(0x7FFF - r, total - i), r % 128
        base = key[phase:] + key[:phase]
        stream = (base * ((take + 127) // 128))[:take]
        out[i:i + take] = _xor_stream(bytes(out[i:i + take]), stream)
        i += take
        pos += take
    return bytes(out)


def v1_decrypt(data):
    return _transform(data, 0, V1_STATIC_KEY)


TEA_DELTA = 0x9E3779B9


def _tea_ecb_decrypt(block, k):
    y, z = (block >> 32) & 0xFFFFFFFF, block & 0xFFFFFFFF
    s = (TEA_DELTA * 16) & 0xFFFFFFFF
    for _ in range(16):
        z = (z - ((((y << 4) & 0xFFFFFFFF) + k[2]) ^ ((s + y) & 0xFFFFFFFF) ^ ((y >> 5) + k[3]))) & 0xFFFFFFFF
        y = (y - ((((z << 4) & 0xFFFFFFFF) + k[0]) ^ ((s + z) & 0xFFFFFFFF) ^ ((z >> 5) + k[1]))) & 0xFFFFFFFF
        s = (s - TEA_DELTA) & 0xFFFFFFFF
    return (y << 32) | z


def tea_cbc_decrypt(ciphertext, key16):
    k = struct.unpack('>IIII', key16)
    if len(ciphertext) % 8 != 0 or len(ciphertext) < 10:
        raise ValueError('TEA: invalid cipher length %d' % len(ciphertext))
    iv1 = iv2 = 0
    out = bytearray()
    for i in range(0, len(ciphertext), 8):
        block = int.from_bytes(ciphertext[i:i + 8], 'big')
        next_iv2 = _tea_ecb_decrypt(block ^ iv2, k)
        out += (next_iv2 ^ iv1).to_bytes(8, 'big')
        iv1, iv2 = block, next_iv2
    start, end = 1 + (out[0] & 7) + 2, len(ciphertext) - 7
    if start > end or any(out[end:]):
        raise ValueError('TEA: invalid padding')
    return bytes(out[start:end])


EKEY_V2_PREFIX = b'UVFNdXNpYyBFbmNWMixLZXk6'  # base64('QQMusic EncV2,Key:')
EKEY_V2_KEY1 = bytes.fromhex('3338365A4A592140232A24255E262928')
EKEY_V2_KEY2 = bytes.fromhex('2A2A232128232425265E6131635A2C54')


def _f32(x):
    return struct.unpack('f', struct.pack('f', x))[0]


def _simple_key():
    f01 = _f32(0.1)
    out = []
    for i in range(8):
        v = _f32(abs(math.tan(_f32(106.0 + _f32(i * f01)))))
        v = _f32(v * 100.0)
        out.append(max(0, min(int(v), 255)))
    return bytes(out)


EKEY_SIMPLE_KEY = _simple_key()


def _ekey_v1(ekey):
    raw = base64.b64decode(ekey)
    if len(raw) < 16:
        raise ValueError('EKey 太短或已损坏')
    header, cipher = raw[:8], raw[8:]
    key = bytearray()
    for sk, hk in zip(EKEY_SIMPLE_KEY, header):
        key += bytes((sk, hk))
    return header + tea_cbc_decrypt(cipher, bytes(key))


def ekey_decrypt(ekey):
    ekey = ekey.encode('latin-1') if isinstance(ekey, str) else bytes(ekey)
    if ekey.startswith(EKEY_V2_PREFIX):
        payload = base64.b64decode(ekey[len(EKEY_V2_PREFIX):])
        payload = tea_cbc_decrypt(tea_cbc_decrypt(payload, EKEY_V2_KEY1), EKEY_V2_KEY2)
        payload = payload.split(b'\x00', 1)[0]
        return _ekey_v1(payload)
    return _ekey_v1(ekey)


def _key_compress(key):
    n, out = len(key), bytearray()
    for i in range(128):
        idx = (i * i + 71214) % n
        k, shift = key[idx], (idx + 4) % 8
        out.append(((k << shift) | (k >> shift)) & 0xFF)
    return bytes(out)


def _qmc2_hash(key):
    h = 1
    for v in key:
        if not v:
            continue
        nxt = (h * v) & 0xFFFFFFFF
        if nxt == 0 or nxt <= h:
            break
        h = nxt
    return float(h)


def _segment_key(i, seed, h):
    if not seed:
        return 0
    return int(h / float(((i + 1) * seed) & 0xFFFFFFFFFFFFFFFF) * 100.0)


class _RC4:
    def __init__(self, key):
        n = len(key)
        self.state, self.n, self.i, self.j = [i & 255 for i in range(n)], n, 0, 0
        j = 0
        for i in range(n):
            j = (j + self.state[i] + key[i % n]) % n
            self.state[i], self.state[j] = self.state[j], self.state[i]

    def byte(self):
        n = self.n
        self.i = (self.i + 1) % n
        self.j = (self.j + self.state[self.i]) % n
        self.state[self.i], self.state[self.j] = self.state[self.j], self.state[self.i]
        return self.state[(self.state[self.i] + self.state[self.j]) % n]


class _QMC2RC4:
    SEG, FIRST = 0x1400, 0x80

    def __init__(self, key):
        rc4 = _RC4(key)
        self.key, self.hash = key, _qmc2_hash(key)
        self.stream = bytes(rc4.byte() for _ in range(0x1600))

    def _first(self, buf, start, length, offset):
        n = len(self.key)
        for j in range(length):
            o = offset + j
            buf[start + j] ^= self.key[_segment_key(o, self.key[o % n], self.hash) % n]

    def _other(self, buf, start, length, offset):
        n = len(self.key)
        seg, block = offset // self.SEG, offset % self.SEG
        skip = _segment_key(seg, self.key[seg % n], self.hash) & 0x1FF
        buf[start:start + length] = _xor_stream(bytes(buf[start:start + length]), self.stream[skip + block:skip + block + length])

    def decrypt(self, data, offset=0):
        out, n, pos, start = bytearray(data), len(data), offset, 0
        if pos < self.FIRST:
            take = min(self.FIRST - pos, n - start)
            self._first(out, start, take, pos)
            start, pos = start + take, pos + take
        if pos % self.SEG:
            take = min(self.SEG - (pos % self.SEG), n - start)
            self._other(out, start, take, pos)
            start, pos = start + take, pos + take
        while start < n:
            take = min(self.SEG, n - start)
            self._other(out, start, take, pos)
            start, pos = start + take, pos + take
        return bytes(out)


class _QMC2Map:
    def __init__(self, key):
        self.key = _key_compress(key)

    def decrypt(self, data, offset=0):
        return _transform(data, offset, self.key)


def make_qmc2_cipher(key):
    if not key:
        raise ValueError('QQ 音乐主密钥为空')
    return _QMC2Map(key) if len(key) <= 300 else _QMC2RC4(key)


class Footer:
    def __init__(self, size, ekey, ftype, **extra):
        self.size, self.ekey, self.ftype, self.extra = size, ekey, ftype, extra


class FooterParseError(ValueError):
    pass


class QQKeyMissing(ValueError):
    pass


def _b64text(s):
    return all(c in b'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/=' for c in s)


def _read_utf16le(data):
    out = []
    for i in range(0, len(data) - 1, 2):
        if data[i] == 0 and data[i + 1] == 0:
            break
        if data[i + 1] == 0 and 0 < data[i] < 128:
            out.append(chr(data[i]))
        else:
            break
    return ''.join(out)


def parse_footer(tail):
    """解析末尾 1024 字节。返回 Footer 或 None；疑似 QQ 尾部但损坏时抛 FooterParseError。"""
    if len(tail) < 8:
        return None
    if tail.endswith(b'STag') or tail.endswith(b'QTag'):
        ftype = 'STag' if tail.endswith(b'STag') else 'QTag'
        footer = tail[:-4]
        payload, size_bytes = footer[:-4], footer[-4:]
        n = int.from_bytes(size_bytes, 'big')
        if len(payload) < n:
            raise FooterParseError(ftype + ' 长度不一致')
        parts = payload[len(payload) - n:].decode('utf-8', 'replace').split(',')
        if len(parts) != 3:
            raise FooterParseError(ftype + ' CSV 格式错误')
        if ftype == 'STag':
            rid, ver, mid = parts
            if ver != '2' or not rid.isdigit():
                raise FooterParseError('STag 字段非法')
            return Footer(n + 8, None, ftype, resource_id=int(rid), media_mid=mid)
        ekey, rid, ver = parts
        if ver != '2' or not rid.isdigit() or not _b64text(ekey.encode('latin-1')):
            raise FooterParseError('QTag 字段非法')
        return Footer(n + 8, ekey, ftype, resource_id=int(rid))
    if tail.endswith(b'musicex\x00'):
        payload = tail[:-8]
        if len(payload) < 8 or int.from_bytes(payload[-4:], 'little') != 1:
            raise FooterParseError('MusicEx 版本不支持')
        data = payload[:-4]
        n = int.from_bytes(data[-4:], 'little')
        if n != 0xC0:
            raise FooterParseError('MusicEx 长度非法')
        inner = data[:-4][-(n - 0x10):]
        return Footer(n, None, 'PcV2MusicEx', media_mid=_read_utf16le(inner[12:72]),
                      media_filename=_read_utf16le(inner[72:172]))
    payload, size_bytes = tail[:-4], tail[-4:]
    n = int.from_bytes(size_bytes, 'little')
    if n > 0x500:
        return None
    if len(payload) < n:
        raise FooterParseError('PCv1 长度不一致')
    ekey = payload[len(payload) - n:].split(b'\x00', 1)[0]
    if not ekey or not _b64text(ekey):
        raise FooterParseError('PCv1 EKey 非法')
    return Footer(n + 4, ekey.decode('latin-1'), 'PcV1Legacy')


def lookup_ekey(key_db, *names):
    """QQ 音乐的本地密钥库是明文 SQLite；只读打开，不修改客户端数据。"""
    cands = []
    for n in names:
        if n:
            for x in (str(n).strip(), os.path.basename(str(n).strip())):
                if x and x not in cands:
                    cands.append(x)
    if not cands:
        return None
    try:
        conn = sqlite3.connect('file:%s?mode=ro' % os.path.abspath(key_db), uri=True)
    except sqlite3.Error:
        return None
    try:
        tables = {r[0] for r in conn.execute("SELECT name FROM sqlite_master WHERE type='table'")}
        for table, path_col, key_col in (('audio_file_ekey_table', 'file_path', 'ekey'),
                                         ('EKeyFileInfo', 'filePath', 'eKey'),
                                         ('p2p_cache_info_table', 'file_id', 'ekey')):
            if table not in tables:
                continue
            for path, ekey in conn.execute('SELECT %s, %s FROM %s' % (path_col, key_col, table)):
                if not path or not ekey:
                    continue
                path = str(path)
                if os.path.basename(path) in cands or any(len(c) >= 8 and c in path for c in cands):
                    return str(ekey).strip()
    except sqlite3.Error:
        return None
    finally:
        conn.close()
    return None


def decrypt_qmc(data, name="", ekey=None, key_db=None):
    """返回 (音频 bytes, 扩展名)。QTag/PCv1 内嵌密钥；STag/MusicEx 用 key_db 或 ekey。"""
    try:
        footer = parse_footer(data[-1024:])
    except FooterParseError:
        footer = None
    if footer is not None:
        k = footer.ekey or ekey
        if not k and key_db:
            k = lookup_ekey(key_db, name, footer.extra.get('media_filename'), footer.extra.get('media_mid'))
        if k:
            try:
                out = make_qmc2_cipher(ekey_decrypt(k)).decrypt(data[:len(data) - footer.size], 0)
            except Exception as ex:
                raise ValueError('QQ 音乐密钥或密文无效：%s' % ex)
            ext = sniff_audio(out)
            if not ext:
                raise ValueError('QQ 音乐解密结果不是可识别的音频，可能密钥不匹配或文件损坏')
            return out, ext
        # 极少数旧文件带伪 footer；先验证静态 QMC 是否成立
        out = v1_decrypt(data)
        ext = sniff_audio(out)
        if ext:
            return out, ext
        raise QQKeyMissing('这个 QQ 音乐文件里没有自带密钥。请用 QQ 音乐把这首歌下载一次，再回来重试。')
    out = v1_decrypt(data)
    ext = sniff_audio(out)
    if not ext:
        raise ValueError('不是有效的 QMC 文件，或文件已损坏')
    return out, ext
