# -*- coding: utf-8 -*-
r"""新格式自检：QMC v1/v2、EKey、尾部密钥、KGG 动态密钥、KWM、XM/X2M/X3M。
全部样本由本地合成，不依赖真实歌曲。QMC 基准值来自经官方 WASM 对拍通过的
qqmusic-decrypt（MIT），硬编码在 GOLDEN 中，见 THIRD-PARTY-NOTICES.md。
运行：build\venv\Scripts\python.exe test_formats.py
"""
import base64
import hashlib
import os
import sqlite3
import struct
import sys
import tempfile
import traceback

from Crypto.Cipher import AES

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import core
import extra_formats as ef
import qmc
from ximalaya_maps import X2M_MAP, X3M_MAP

GOLDEN = {
    "simple_key": "695646382b20150b",
    "v1_hash": "32dec91bb11070de578978912f753c486e54a865a0e41e03284261f20c912d28",
    "map_ekey": "AwoRGB8mLTRnH7n7U2vhpGp/B1pSlnxPT/YRkGN/LScBKRqxUV2e4rysb1iRx9SgCdClQH347fJBhAe8biki9ozyHSTTSP+Phk5DUpHoeHKYmb/td/VXtmLbMgRyhw9HhUPbbwuOfIbkz7nYu/+46coPPJpt8CPuyPkUcqG4uaMRqN2MeWxVkZZjQYkZ0mjvbW25DCGcdu/LJxClUvX8AlZdwXkKN6zrGDda4wOojHS/vl7tw18fXQyASDZpkLEvoKQ3TEI3Mq4RlsRZW5O9cIr3NVGefBwxFRTCxJ94DZUQQ9jNS8w1yShxX2fnD1gKP0gih3IsGopVJupX3MMME13Rk/jXtQqH1PKkOCgQGdueqgI9XF69o7cXCTDzIz5YYRv1ci6sRsU866ij2i+xfGZh0jBeoolM",
    "map_cipher_hash": "94cb332beb08d925af335586de91766c54972be7a535073fe056a2522cd719cc",
    "map_ekey_v2": "UVFNdXNpYyBFbmNWMixLZXk6dpju3r1yvAnYo6kC4IpvC8KKAgORCTTK69FRrKEK61ydI2U85p3jzPtnQAPEblzF8uOh8HqISQjxiyuGksZIGEXqqSSHUB+xUrBE/6K8bBfZ+nhIcEgO9bsHlG3GVyDqYDiAGSli1yWU5v46eNQDbW276NAU4RaYpgn3+oGoo4kguhyvSegrk6ua+zdndfAJOM0ffvulAPDViV9ROb+0T+7IrVHoZtskTbxi7+rhZSKD9eIUs0aR0FH9OAoTURV/KOP4kQ+f2rvC8quZHo+3NoCtdepe2JE74jsAjKcBSQU65F01FrakaCap0mbByBGGMU2lEzUJ2i4HFmD8jhC8vSTtmesUsROk5FI+6g8JkTnYWpgSkP9u6fxL9feSCmrQlQQbQd7mO73LYmps1VXO3ufrbjviXf8L04/eyOB28EGz6Y6RaAQHqnIEWC+yE1jZKJXYiMwcR9pnEHlj1Q0xkSKSBbmmcIooj8TOmsFTNlnxwo+Us4Yilh4oIlswskncJwkMx/+PDInhIYDYB6t4uCBgUETvUszCgpRrh1wQIWZU1WuP0jFM7vgiSI2WXrUvCj95OKJduRK9csZlycMdfVDaL3uKhSfl",
    "rc4_ekey": "AwoRGB8mLTRAryRqsylI+dG70OujeqxNHFkUMItzdu68JLPS+NvHeZiX/t8zCU48RnHKNov0rviU3HYewLcKi8FhnHr8nmQU15EFXSwFVcGePLjXk7H0YW49gemesg1m3bCow1Rt+DdREJB5xYRWJiBOP4WTn6R2WIi6WR2tvMqApwZXX2yQjqBF2g/3kCTC67ecRplcBjaFVvD3R7aWeYB9QVxqWm6Nmec3BkGBK+YvOpPs8FA0WTWGtpMf4V5JWyJVABGpTI/gt4SiO+hEaZUkZ+5qh1JUbsDrbbtNKhzF035oGzXr/Ck27UlzIPZuAMzpax1dgrsr/eqoVJK2IcdrMbkL5nEtBS+5I7yAhGC5wY+NNnIwX+KcaAkmXAkMnUrCjqMdRkqHzLQu5KEOdzqzRno5OaDQZLZicv3e9XW22QNpkGmF8FphAJ0b+QtLhvSCSQzMOrR5lvWIERzTRNHMrsfESJRi1Uq2R4khTSLxjzpyBA+fcnALIt2AdJReWiJCUR8OHKQgjIvsM5c4djz47qiKTct44TEi2DVSIOQ=",
    "rc4_cipher_hash": "7abe0d30fd1daa1b1eabf85d6377a0a26883acb79cde4af423cb0f26c6c5e326"
}
TESTS = []


def test(fn):
    TESTS.append(fn)
    return fn


def sha(data):
    return hashlib.sha256(data).hexdigest()


def synchsafe(n):
    return bytes(((n >> 21) & 127, (n >> 14) & 127, (n >> 7) & 127, n & 127))


def aes_encrypt(key, iv, raw):
    pad = 16 - len(raw) % 16
    return AES.new(key, AES.MODE_CBC, iv).encrypt(raw + bytes([pad]) * pad)


def qtag(ekey, rid="326454301"):
    csv = ekey.encode("ascii") + b"," + rid.encode("ascii") + b",2"
    return csv + len(csv).to_bytes(4, "big") + b"QTag"


def encrypt_for_mobile(plain, table, key):
    enc = bytearray(plain)
    for i in range(1024):
        enc[table[i]] = plain[i] ^ key[i % len(key)]
    return bytes(enc)


@test
def test_ekey_simple_key_golden():
    assert qmc.EKEY_SIMPLE_KEY.hex() == GOLDEN["simple_key"]
    assert len(qmc.V1_STATIC_KEY) == 128


@test
def test_qmc_v1_golden_and_static_file():
    plain = b"fLaC" + bytes((i * 37 + 11) & 255 for i in range(0x8200))
    enc = qmc.v1_decrypt(plain)
    assert sha(enc) == GOLDEN["v1_hash"], "QMC v1 与 WASM 对拍值不一致"
    assert len(enc) == len(plain) and enc[:4] != b"fLaC"
    audio, ext, meta, cover = core.decrypt(enc, "夜曲.qmcflac")
    assert (audio, ext, meta, cover) == (plain, "flac", {}, None)
    assert core.detect(enc, "夜曲.qmcflac.flac") == "qmc"


@test
def test_qmc_v2_map_golden_and_qtag():
    master = bytes((i * 7 + 3) & 255 for i in range(300))
    assert qmc.ekey_decrypt(GOLDEN["map_ekey"]) == master
    cipher = qmc.make_qmc2_cipher(master)
    assert isinstance(cipher, qmc._QMC2Map)
    plain = b"fLaC" + bytes((i * 13 + 5) & 255 for i in range(0x4000))
    enc = cipher.decrypt(plain)
    assert sha(enc) == GOLDEN["map_cipher_hash"], "QMC v2 Map 与参考值不一致"
    assert cipher.decrypt(enc) == plain
    data = enc + qtag(GOLDEN["map_ekey"])
    assert core.detect(data) == "qmc"
    audio, ext, meta, cover = core.decrypt(data, "夜曲.mflac")
    assert (audio, ext, meta, cover) == (plain, "flac", {}, None)


@test
def test_qmc_v2_rc4_golden_and_pcv1_footer():
    master = bytes((i * 7 + 3) & 255 for i in range(400))
    assert qmc.ekey_decrypt(GOLDEN["rc4_ekey"]) == master
    cipher = qmc.make_qmc2_cipher(master)
    assert isinstance(cipher, qmc._QMC2RC4)
    plain = b"fLaC" + bytes((i * 29 + 7) & 255 for i in range(0x4000))
    enc = cipher.decrypt(plain)
    assert sha(enc) == GOLDEN["rc4_cipher_hash"], "QMC v2 RC4 与参考值不一致"
    assert cipher.decrypt(enc) == plain
    ek = GOLDEN["rc4_ekey"].encode("ascii")
    data = enc + ek + struct.pack("<I", len(ek))
    footer = qmc.parse_footer(data[-1024:])
    assert (footer.ftype, footer.ekey, footer.size) == ("PcV1Legacy", ek.decode(), len(ek) + 4)
    assert core.detect(data) == "qmc"
    audio, ext, meta, cover = core.decrypt(data)
    assert (audio, ext, meta, cover) == (plain, "flac", {}, None)


@test
def test_qmc_ekey_v2():
    master = bytes((i * 7 + 3) & 255 for i in range(300))
    ekey = GOLDEN["map_ekey_v2"]
    assert ekey.startswith(qmc.EKEY_V2_PREFIX.decode())
    assert qmc.ekey_decrypt(ekey) == master


@test
def test_qmc_stag_musicex_and_key_db():
    master = bytes((i * 7 + 3) & 255 for i in range(300))
    cipher = qmc.make_qmc2_cipher(master)
    plain = b"fLaC" + bytes((i * 19 + 13) & 255 for i in range(0x1200))
    enc = cipher.decrypt(plain)
    ekey = GOLDEN["map_ekey"]

    csv = b"326454301,2,001y7CaR29k6YP"
    stag = csv + len(csv).to_bytes(4, "big") + b"STag"
    meta = qmc.parse_footer(stag[-1024:])
    assert (meta.ftype, meta.ekey, meta.size) == ("STag", None, len(csv) + 8)
    assert meta.extra["media_mid"] == "001y7CaR29k6YP"
    data = enc + stag
    try:
        core.decrypt(data, "unknown.mgg")
        raise AssertionError("STag 缺钥时应报错")
    except qmc.QQKeyMissing as ex:
        assert "没有自带密钥" in str(ex)
    assert core.decrypt(data, "unknown.mgg", qq_ekey=ekey)[0] == plain

    inner = bytearray(0xB0)
    inner[12:12 + 30] = "001y7CaR29k6YP".encode("utf-16le")
    inner[72:72 + 36] = "YeQu-Original.mflac".encode("utf-16le")
    music_tail = bytes(inner) + struct.pack("<II", 0xC0, 1) + b"musicex\x00"
    meta = qmc.parse_footer(music_tail[-1024:])
    assert (meta.ftype, meta.size) == ("PcV2MusicEx", 0xC0)
    assert meta.extra == {"media_mid": "001y7CaR29k6YP", "media_filename": "YeQu-Original.mflac"}
    music = enc + music_tail
    try:
        core.decrypt(music)
        raise AssertionError("MusicEx 缺钥时应报错")
    except qmc.QQKeyMissing:
        pass

    with tempfile.TemporaryDirectory(prefix="mu-qqdb-") as td:
        db = os.path.join(td, "player_process_db")
        conn = sqlite3.connect(db)
        conn.execute("CREATE TABLE audio_file_ekey_table (file_path TEXT, ekey TEXT)")
        conn.execute("CREATE TABLE p2p_cache_info_table (file_id TEXT, ekey TEXT)")
        conn.execute("INSERT INTO audio_file_ekey_table VALUES (?, ?)", ("D:/QQMusicCache/unknown.mgg", ekey))
        conn.execute("INSERT INTO p2p_cache_info_table VALUES (?, ?)", ("001y7CaR29k6YP", ekey))
        conn.commit()
        conn.close()
        assert qmc.lookup_ekey(db, "unknown.mgg") == ekey
        assert core.decrypt(data, "unknown.mgg", qq_db=db)[0] == plain
        assert core.decrypt(music, "", qq_db=db)[0] == plain


@test
def test_kgg_dynamic_key_from_db():
    # 与真实 KGMusicV3.db 同构的最小密钥表；真实加密库的内存解密另行用本机样本验证。
    ekey = GOLDEN["map_ekey"]
    master = bytes((i * 7 + 3) & 255 for i in range(300))
    audio_hash = "0123456789abcdef0123456789abcdef"
    plain = b"fLaC" + bytes((i * 17 + 1) & 255 for i in range(0x9000))
    enc = qmc.make_qmc2_cipher(master).decrypt(plain)
    with tempfile.TemporaryDirectory(prefix="mu-kgg-") as td:
        db = os.path.join(td, "KGMusicV3.db")
        conn = sqlite3.connect(db)
        conn.execute("CREATE TABLE DownloadItem (EnHash TEXT, EnKey TEXT)")
        conn.execute("INSERT INTO DownloadItem VALUES (?, ?)", (audio_hash, ekey))
        conn.commit()
        conn.close()
        assert ef.kugou_key_map(db) == {audio_hash: ekey}
        off = 0x100
        header = bytearray(off)
        header[:16] = core.KGM_MAGIC
        struct.pack_into("<I", header, 0x10, off)
        struct.pack_into("<I", header, 0x14, 5)
        struct.pack_into("<I", header, 0x44, len(audio_hash))
        header[0x48:0x48 + len(audio_hash)] = audio_hash.encode("ascii")
        data = bytes(header) + enc
        assert core.detect(data, "track.kgg") == "kgg"
        audio, ext, meta, cover = core.decrypt(data, "track.kgg", kugou_db=db)
        assert (audio, ext, meta, cover) == (plain, "flac", {}, None)
        out = os.path.join(td, "out")
        os.makedirs(out)
        info = core.convert_bytes(data, "track.kgg.flac", out, kugou_db=db)
        assert (info["name"], info["ext"], info["kind"]) == ("track.flac", "flac", "kgg")
        assert open(info["out"], "rb").read() == plain
        # 同长度哈希但库里没有：必须报缺钥而不是输出噪声
        header[0x48:0x48 + 32] = b"f" * 32
        try:
            core.decrypt(bytes(header) + enc, "other.kgg", kugou_db=db)
            raise AssertionError("缺钥 KGG 应报错")
        except ValueError as ex:
            assert "没有这首歌的密钥" in str(ex)


@test
def test_kwm_both_magics():
    plain = b"fLaC" + bytes((i * 23 + 9) & 255 for i in range(2048))
    key_int = 12345678901234567890
    digits = str(key_int).encode("ascii")
    mask = bytes(a ^ (digits * 3)[i] for i, a in enumerate(ef.KWM_KEY))
    enc = bytes(v ^ mask[i & 31] for i, v in enumerate(plain))
    for magic in ef.KWM_MAGICS:
        header = bytearray(0x400)
        header[:16] = magic
        struct.pack_into("<Q", header, 0x18, key_int)
        data = bytes(header) + enc
        assert core.detect(data, "song.kwm") == "kwm"
        audio, ext, meta, cover = core.decrypt(data, "song.kwm")
        assert (audio, ext, meta, cover) == (plain, "flac", {}, None)


def build_xm(plain, header, suffix, version=4, use_tenc=False, encoding=0, synch_frames=True):
    default = bytearray(b"123456781234567812345678")
    tail = suffix.encode("latin-1")
    default[len(default) - len(tail):] = tail
    key2 = bytes(default)
    iv = bytes(range(0x20, 0x30))
    c2 = aes_encrypt(key2, key2[:16], base64.b64encode(plain))
    cipher = aes_encrypt(b"ximalayaximalayaximalayaximalaya", iv, base64.b64encode(c2))
    pairs = [(b"TSIZ", str(len(cipher))), (b"TSSE", base64.b64encode(header).decode("ascii")),
             (b"TENC" if use_tenc else b"TSRC", iv.hex().upper()), (b"TRCK", suffix)]
    tag = bytearray()
    for fid, text in pairs:
        body = bytes([encoding]) + text.encode("utf-8" if encoding == 3 else "latin-1")
        size = synchsafe(len(body)) if synch_frames else len(body).to_bytes(4, "big")
        tag += fid + size + b"\x00\x00" + body
    return b"ID3" + bytes([version, 0, 0]) + synchsafe(len(tag)) + bytes(tag) + cipher, len(cipher)


@test
def test_xm_desktop_v23_v24_and_tenc():
    plain = b"fLaC" + bytes((i * 41 + 5) & 255 for i in range(2048))
    header = b"fLaC" + bytes((i * 11 + 3) & 255 for i in range(116))
    cases = [(4, False, 0, True), (3, True, 3, True), (3, False, 0, False)]
    for version, use_tenc, encoding, synch_frames in cases:
        data, size = build_xm(plain, header, "K9!x", version, use_tenc, encoding, synch_frames)
        assert core.detect(data, "memory.xm") == "xm"
        assert core.detect(data) == "xm", "无扩展名时也应从 ID3 专用帧识别 XM"
        audio, ext, meta, cover = core.decrypt(data, "memory.xm")
        assert (audio, ext, meta, cover) == (header + plain, "flac", {}, None)
        # 密文或帧被截断时应明确失败
        try:
            core.decrypt(data[:10 + size], "broken.xm")
            raise AssertionError("截断的 XM 应报错")
        except ValueError:
            pass


@test
def test_ximalaya_mobile_maps():
    plain = b"fLaC" + bytes((i * 31 + 9) & 255 for i in range(1990))
    for ext, table, key in (("x2m", X2M_MAP, b"xmly"),
                            ("x3m", X3M_MAP, b"3989d111aad5613940f4fc44b639b292")):
        assert len(table) == 1024 and set(table) == set(range(1024))
        enc = encrypt_for_mobile(plain, table, key)
        assert core.detect(enc, "track." + ext) == ext
        assert core.detect(enc, "track." + ext + ".flac") == ext
        audio, ext_out, meta, cover = core.decrypt(enc, "track." + ext)
        assert (audio, ext_out, meta, cover) == (plain, "flac", {}, None)
        with tempfile.TemporaryDirectory(prefix="mu-xm-") as td:
            info = core.convert_bytes(enc, "track." + ext + ".flac", td)
            assert (info["name"], info["kind"]) == ("track.flac", ext)


@test
def test_audio_sniff_for_outputs():
    mp3 = b"\xff\xfb\x90\x00" + b"\x00" * 32
    cases = {
        b"fLaC" + b"\x00" * 16: "flac", b"OggS" + b"\x00" * 16: "ogg", b"RIFF\x00\x00\x00\x00WAVE": "wav",
        b"MAC " + b"\x00" * 16: "ape", b"FRM8" + b"\x00" * 16: "dff", b"\x1a\x45\xdf\xa3" + b"\x00" * 16: "mka",
        b"\x30\x26\xb2\x75" + b"\x00" * 16: "wma", b"\x00\x00\x00\x18ftypM4A \x00\x00\x00\x00": "m4a",
        b"\x00\x00\x00\x18ftypisom\x00\x00\x00\x00": "mp4", mp3: "mp3", b"\xff\xf1\x50\x80\x00\x00\x00\x00": "aac",
        b"ID3\x03\x00\x00\x00\x00\x00\x00" + mp3: "mp3",
    }
    for raw, expected in cases.items():
        assert ef.sniff_audio(raw) == expected, (raw[:12], expected, ef.sniff_audio(raw))
    assert ef.sniff_audio(b"not music at all") is None
    assert ef.sniff_audio(b"") is None


def main():
    failed = 0
    for fn in TESTS:
        try:
            fn()
            print("[PASS]", fn.__name__)
        except Exception:
            failed += 1
            print("[FAIL]", fn.__name__)
            traceback.print_exc()
    print("---- %d/%d passed ----" % (len(TESTS) - failed, len(TESTS)))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
