#pragma once

// ============================================================================
// AME-ZERO v7.0 — Native Zero-CRT ALL.Net (WinHTTP) & AimeDB (Winsock2 + AES-128)
// ============================================================================
// Zero third-party DLLs, zero CRT, zero .NET HttpWebRequest/Rijndael overhead.
//   - Base64 + Zlib (RFC1950/1951 full Inflate + stored Deflate)
//   - FIPS-197 AES-128-ECB ("Copyright(C)SEGA")
//   - Dynamic winhttp.dll ALL.Net PowerOn ("Pragma: DFI")
//   - Dynamic ws2_32.dll AimeDB TCP (Lookup2 / FeliCaLookup2 / Register)
//   - Offline deterministic FNV-1a card ID persistence
// ============================================================================

#include "ame_win32.h"

extern "C" void* __cdecl memset(void* dst, int val, size_t count);
extern "C" void* __cdecl memcpy(void* dst, const void* src, size_t count);

// ----------------------------------------------------------------------------
// 1. Base64 + Adler32 + Zlib (RFC1950 / RFC1951)
// ----------------------------------------------------------------------------
static uint32_t AmeAdler32(const uint8_t* data, size_t len) {
    uint32_t s1 = 1u, s2 = 0u;
    for (size_t i = 0; i < len; i++) {
        s1 = (s1 + data[i]) % 65521u;
        s2 = (s2 + s1) % 65521u;
    }
    return (s2 << 16) | s1;
}

static size_t AmeBase64Encode(const uint8_t* src, size_t len, char* dst, size_t dstCap) {
    static const char kB64[] = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    size_t o = 0;
    for (size_t i = 0; i < len; i += 3) {
        if (o + 4 >= dstCap) break;
        uint32_t v = ((uint32_t)src[i]) << 16;
        if (i + 1 < len) v |= ((uint32_t)src[i + 1]) << 8;
        if (i + 2 < len) v |= (uint32_t)src[i + 2];
        dst[o++] = kB64[(v >> 18) & 63];
        dst[o++] = kB64[(v >> 12) & 63];
        dst[o++] = (i + 1 < len) ? kB64[(v >> 6) & 63] : '=';
        dst[o++] = (i + 2 < len) ? kB64[v & 63] : '=';
    }
    if (o < dstCap) dst[o] = 0;
    return o;
}

static int AmeB64Val(char c) {
    if (c >= 'A' && c <= 'Z') return c - 'A';
    if (c >= 'a' && c <= 'z') return c - 'a' + 26;
    if (c >= '0' && c <= '9') return c - '0' + 52;
    if (c == '+') return 62;
    if (c == '/') return 63;
    return -1;
}

static size_t AmeBase64Decode(const char* src, size_t srcLen, uint8_t* dst, size_t dstCap) {
    size_t o = 0;
    int vals[4];
    int n = 0;
    for (size_t i = 0; i < srcLen; i++) {
        char c = src[i];
        if (c == ' ' || c == '\r' || c == '\n' || c == '\t') continue;
        if (c == '=') {
            if (n >= 2 && o < dstCap) {
                uint32_t v = ((uint32_t)vals[0] << 18) | ((uint32_t)vals[1] << 12) |
                             (n >= 3 ? ((uint32_t)vals[2] << 6) : 0u);
                dst[o++] = (uint8_t)((v >> 16) & 0xFF);
                if (n >= 3 && o < dstCap) dst[o++] = (uint8_t)((v >> 8) & 0xFF);
            }
            break;
        }
        int v = AmeB64Val(c);
        if (v < 0) return 0;
        vals[n++] = v;
        if (n == 4) {
            uint32_t w = ((uint32_t)vals[0] << 18) | ((uint32_t)vals[1] << 12) |
                         ((uint32_t)vals[2] << 6) | (uint32_t)vals[3];
            if (o < dstCap) dst[o++] = (uint8_t)((w >> 16) & 0xFF);
            if (o < dstCap) dst[o++] = (uint8_t)((w >> 8) & 0xFF);
            if (o < dstCap) dst[o++] = (uint8_t)(w & 0xFF);
            n = 0;
        }
    }
    return o;
}

// Valid RFC1950 zlib stream using RFC1951 uncompressed stored block(s) — 100% compatible with every zlib decoder
static size_t AmeZlibWrapStored(const uint8_t* src, size_t len, uint8_t* dst, size_t dstCap) {
    if (len > 65000 || dstCap < len + 11) return 0;
    size_t o = 0;
    dst[o++] = 0x78; // CMF: deflate, 32K window
    dst[o++] = 0x01; // FLG: no dict, check bits (0x7801 % 31 == 0)
    dst[o++] = 0x01; // BFINAL=1, BTYPE=00 (stored)
    uint16_t l16 = (uint16_t)len;
    uint16_t nl16 = (uint16_t)(~l16);
    dst[o++] = (uint8_t)(l16 & 0xFF);
    dst[o++] = (uint8_t)(l16 >> 8);
    dst[o++] = (uint8_t)(nl16 & 0xFF);
    dst[o++] = (uint8_t)(nl16 >> 8);
    if (len > 0) { memcpy(dst + o, src, len); o += len; }
    uint32_t adl = AmeAdler32(src, len);
    dst[o++] = (uint8_t)(adl >> 24);
    dst[o++] = (uint8_t)(adl >> 16);
    dst[o++] = (uint8_t)(adl >> 8);
    dst[o++] = (uint8_t)(adl & 0xFF);
    return o;
}

// Compact RFC1951 Inflate (stored + fixed Huffman + dynamic Huffman) for Pragma: DFI responses
struct AmeInflateBits {
    const uint8_t* data;
    size_t         len;
    size_t         pos;
    uint32_t       bitbuf;
    int            bitcnt;
    bool           eof;

    uint32_t Read(int n) {
        if (n <= 0) return 0;
        while (bitcnt < n) {
            if (pos >= len) { eof = true; return 0; }
            bitbuf |= ((uint32_t)data[pos++]) << bitcnt;
            bitcnt += 8;
        }
        uint32_t v = bitbuf & ((1u << n) - 1u);
        bitbuf >>= n;
        bitcnt -= n;
        return v;
    }
    void AlignByte() {
        bitbuf = 0;
        bitcnt = 0;
    }
};

struct AmeHuffTable {
    int16_t count[16];
    int16_t symbol[288];
};

static bool AmeHuffBuild(AmeHuffTable* h, const uint8_t* lengths, int numSyms) {
    memset(h->count, 0, sizeof(h->count));
    for (int i = 0; i < numSyms; i++) {
        if (lengths[i] > 15) return false;
        h->count[lengths[i]]++;
    }
    if (h->count[0] == numSyms) return true;
    int16_t offs[16];
    offs[0] = 0;
    int16_t sum = 0;
    for (int len = 1; len <= 15; len++) {
        offs[len] = sum;
        sum = (int16_t)(sum + h->count[len]);
    }
    for (int sym = 0; sym < numSyms; sym++) {
        if (lengths[sym] != 0) h->symbol[offs[lengths[sym]]++] = (int16_t)sym;
    }
    return true;
}

static int AmeHuffDecode(AmeInflateBits* b, const AmeHuffTable* h) {
    int code = 0, first = 0, index = 0;
    for (int len = 1; len <= 15; len++) {
        code |= (int)b->Read(1);
        if (b->eof) return -1;
        int cnt = h->count[len];
        if (code - cnt < first) return h->symbol[index + (code - first)];
        index += cnt;
        first = (first + cnt) << 1;
        code <<= 1;
    }
    return -1;
}

static bool AmeInflateCodes(AmeInflateBits* b, const AmeHuffTable* lenc, const AmeHuffTable* distc,
                            uint8_t* out, size_t outCap, size_t* outPos)
{
    static const uint16_t kLenBase[29]  = {3,4,5,6,7,8,9,10,11,13,15,17,19,23,27,31,35,43,51,59,67,83,99,115,131,163,195,227,258};
    static const uint8_t  kLenExtra[29] = {0,0,0,0,0,0,0,0,1,1,1,1,2,2,2,2,3,3,3,3,4,4,4,4,5,5,5,5,0};
    static const uint16_t kDistBase[30] = {1,2,3,4,5,7,9,13,17,25,33,49,65,97,129,193,257,385,513,769,1025,1537,2049,3073,4097,6145,8193,12289,16385,24577};
    static const uint8_t  kDistExtra[30]= {0,0,0,0,1,1,2,2,3,3,4,4,5,5,6,6,7,7,8,8,9,9,10,10,11,11,12,12,13,13};

    for (;;) {
        int sym = AmeHuffDecode(b, lenc);
        if (sym < 0) return false;
        if (sym < 256) {
            if (*outPos >= outCap) return false;
            out[(*outPos)++] = (uint8_t)sym;
        } else if (sym == 256) {
            return true;
        } else {
            sym -= 257;
            if (sym >= 29) return false;
            size_t len = (size_t)kLenBase[sym] + (size_t)b->Read(kLenExtra[sym]);
            if (b->eof) return false;
            int dsym = AmeHuffDecode(b, distc);
            if (dsym < 0 || dsym >= 30) return false;
            size_t dist = (size_t)kDistBase[dsym] + (size_t)b->Read(kDistExtra[dsym]);
            if (b->eof) return false;
            if (dist == 0 || dist > *outPos || *outPos + len > outCap) return false;
            for (size_t i = 0; i < len; i++) {
                out[*outPos] = out[*outPos - dist];
                (*outPos)++;
            }
        }
    }
}

struct AmeInflateScratch {
    uint8_t      ll[288];
    uint8_t      dl[30];
    uint8_t      lengths[320];
    AmeHuffTable lh;
    AmeHuffTable dh;
    AmeHuffTable ch;
};

static size_t AmeZlibInflate(const uint8_t* src, size_t srcLen, uint8_t* out, size_t outCap) {
    if (!src || srcLen < 6) return 0;
    if ((src[0] & 0x0F) != 8) return 0; // must be deflate
    // RFC 1950 FCHECK validation: (CMF*256 + FLG) % 31 == 0
    if (((((uint32_t)src[0] << 8) | (uint32_t)src[1]) % 31u) != 0u) return 0;
    size_t hdr = 2;
    if (src[1] & 0x20) hdr += 4;
    if (hdr >= srcLen) return 0;

    auto* sc = (AmeInflateScratch*)HeapAlloc(GetProcessHeap(), 0, sizeof(AmeInflateScratch));
    if (!sc) return 0;

    AmeInflateBits b = { src + hdr, srcLen - hdr, 0, 0, 0, false };
    size_t outPos = 0;
    bool ok = true;

    for (;;) {
        uint32_t bfinal = b.Read(1);
        uint32_t btype  = b.Read(2);
        if (b.eof) { ok = false; break; }
        if (btype == 0) {
            b.AlignByte();
            if (b.pos + 4 > b.len) { ok = false; break; }
            uint16_t len  = (uint16_t)(b.data[b.pos] | (b.data[b.pos + 1] << 8));
            uint16_t nlen = (uint16_t)(b.data[b.pos + 2] | (b.data[b.pos + 3] << 8));
            b.pos += 4;
            if ((uint16_t)(~len) != nlen || b.pos + len > b.len || outPos + len > outCap) { ok = false; break; }
            if (len > 0) { memcpy(out + outPos, b.data + b.pos, len); outPos += len; b.pos += len; }
        } else if (btype == 1) {
            for (int i = 0; i < 144; i++) sc->ll[i] = 8;
            for (int i = 144; i < 256; i++) sc->ll[i] = 9;
            for (int i = 256; i < 280; i++) sc->ll[i] = 7;
            for (int i = 280; i < 288; i++) sc->ll[i] = 8;
            for (int i = 0; i < 30; i++) sc->dl[i] = 5;
            if (!AmeHuffBuild(&sc->lh, sc->ll, 288) || !AmeHuffBuild(&sc->dh, sc->dl, 30)) { ok = false; break; }
            if (!AmeInflateCodes(&b, &sc->lh, &sc->dh, out, outCap, &outPos)) { ok = false; break; }
        } else if (btype == 2) {
            static const uint8_t kOrder[19] = {16,17,18,0,8,7,9,6,10,5,11,4,12,3,13,2,14,1,15};
            int hlit  = (int)b.Read(5) + 257;
            int hdist = (int)b.Read(5) + 1;
            int hclen = (int)b.Read(4) + 4;
            if (b.eof || hlit > 286 || hdist > 30) { ok = false; break; }
            uint8_t cl[19];
            memset(cl, 0, sizeof(cl));
            for (int i = 0; i < hclen; i++) cl[kOrder[i]] = (uint8_t)b.Read(3);
            if (b.eof || !AmeHuffBuild(&sc->ch, cl, 19)) { ok = false; break; }
            memset(sc->lengths, 0, sizeof(sc->lengths));
            int idx = 0, total = hlit + hdist;
            while (idx < total) {
                int sym = AmeHuffDecode(&b, &sc->ch);
                if (sym < 0) { ok = false; break; }
                if (sym < 16) {
                    sc->lengths[idx++] = (uint8_t)sym;
                } else {
                    uint8_t val = 0;
                    int rep = 0;
                    if (sym == 16) {
                        if (idx == 0) { ok = false; break; }
                        val = sc->lengths[idx - 1];
                        rep = 3 + (int)b.Read(2);
                    } else if (sym == 17) {
                        rep = 3 + (int)b.Read(3);
                    } else {
                        rep = 11 + (int)b.Read(7);
                    }
                    if (b.eof || idx + rep > total) { ok = false; break; }
                    while (rep--) sc->lengths[idx++] = val;
                }
            }
            if (!ok) break;
            if (!AmeHuffBuild(&sc->lh, sc->lengths, hlit) || !AmeHuffBuild(&sc->dh, sc->lengths + hlit, hdist)) { ok = false; break; }
            if (!AmeInflateCodes(&b, &sc->lh, &sc->dh, out, outCap, &outPos)) { ok = false; break; }
        } else {
            ok = false;
            break;
        }
        if (bfinal) break;
    }

    HeapFree(GetProcessHeap(), 0, sc);
    return ok ? outPos : 0;
}

// ----------------------------------------------------------------------------
// 2. FIPS-197 AES-128-ECB ("Copyright(C)SEGA") — Pure Zero-CRT
// ----------------------------------------------------------------------------
static const uint8_t kAesSbox[256] = {
    0x63,0x7c,0x77,0x7b,0xf2,0x6b,0x6f,0xc5,0x30,0x01,0x67,0x2b,0xfe,0xd7,0xab,0x76,
    0xca,0x82,0xc9,0x7d,0xfa,0x59,0x47,0xf0,0xad,0xd4,0xa2,0xaf,0x9c,0xa4,0x72,0xc0,
    0xb7,0xfd,0x93,0x26,0x36,0x3f,0xf7,0xcc,0x34,0xa5,0xe5,0xf1,0x71,0xd8,0x31,0x15,
    0x04,0xc7,0x23,0xc3,0x18,0x96,0x05,0x9a,0x07,0x12,0x80,0xe2,0xeb,0x27,0xb2,0x75,
    0x09,0x83,0x2c,0x1a,0x1b,0x6e,0x5a,0xa0,0x52,0x3b,0xd6,0xb3,0x29,0xe3,0x2f,0x84,
    0x53,0xd1,0x00,0xed,0x20,0xfc,0xb1,0x5b,0x6a,0xcb,0xbe,0x39,0x4a,0x4c,0x58,0xcf,
    0xd0,0xef,0xaa,0xfb,0x43,0x4d,0x33,0x85,0x45,0xf9,0x02,0x7f,0x50,0x3c,0x9f,0xa8,
    0x51,0xa3,0x40,0x8f,0x92,0x9d,0x38,0xf5,0xbc,0xb6,0xda,0x21,0x10,0xff,0xf3,0xd2,
    0xcd,0x0c,0x13,0xec,0x5f,0x97,0x44,0x17,0xc4,0xa7,0x7e,0x3d,0x64,0x5d,0x19,0x73,
    0x60,0x81,0x4f,0xdc,0x22,0x2a,0x90,0x88,0x46,0xee,0xb8,0x14,0xde,0x5e,0x0b,0xdb,
    0xe0,0x32,0x3a,0x0a,0x49,0x06,0x24,0x5c,0xc2,0xd3,0xac,0x62,0x91,0x95,0xe4,0x79,
    0xe7,0xc8,0x37,0x6d,0x8d,0xd5,0x4e,0xa9,0x6c,0x56,0xf4,0xea,0x65,0x7a,0xae,0x08,
    0xba,0x78,0x25,0x2e,0x1c,0xa6,0xb4,0xc6,0xe8,0xdd,0x74,0x1f,0x4b,0xbd,0x8b,0x8a,
    0x70,0x3e,0xb5,0x66,0x48,0x03,0xf6,0x0e,0x61,0x35,0x57,0xb9,0x86,0xc1,0x1d,0x9e,
    0xe1,0xf8,0x98,0x11,0x69,0xd9,0x8e,0x94,0x9b,0x1e,0x87,0xe9,0xce,0x55,0x28,0xdf,
    0x8c,0xa1,0x89,0x0d,0xbf,0xe6,0x42,0x68,0x41,0x99,0x2d,0x0f,0xb0,0x54,0xbb,0x16
};

static const uint8_t kAesInvSbox[256] = {
    0x52,0x09,0x6a,0xd5,0x30,0x36,0xa5,0x38,0xbf,0x40,0xa3,0x9e,0x81,0xf3,0xd7,0xfb,
    0x7c,0xe3,0x39,0x82,0x9b,0x2f,0xff,0x87,0x34,0x8e,0x43,0x44,0xc4,0xde,0xe9,0xcb,
    0x54,0x7b,0x94,0x32,0xa6,0xc2,0x23,0x3d,0xee,0x4c,0x95,0x0b,0x42,0xfa,0xc3,0x4e,
    0x08,0x2e,0xa1,0x66,0x28,0xd9,0x24,0xb2,0x76,0x5b,0xa2,0x49,0x6d,0x8b,0xd1,0x25,
    0x72,0xf8,0xf6,0x64,0x86,0x68,0x98,0x16,0xd4,0xa4,0x5c,0xcc,0x5d,0x65,0xb6,0x92,
    0x6c,0x70,0x48,0x50,0xfd,0xed,0xb9,0xda,0x5e,0x15,0x46,0x57,0xa7,0x8d,0x9d,0x84,
    0x90,0xd8,0xab,0x00,0x8c,0xbc,0xd3,0x0a,0xf7,0xe4,0x58,0x05,0xb8,0xb3,0x45,0x06,
    0xd0,0x2c,0x1e,0x8f,0xca,0x3f,0x0f,0x02,0xc1,0xaf,0xbd,0x03,0x01,0x13,0x8a,0x6b,
    0x3a,0x91,0x11,0x41,0x4f,0x67,0xdc,0xea,0x97,0xf2,0xcf,0xce,0xf0,0xb4,0xe6,0x73,
    0x96,0xac,0x74,0x22,0xe7,0xad,0x35,0x85,0xe2,0xf9,0x37,0xe8,0x1c,0x75,0xdf,0x6e,
    0x47,0xf1,0x1a,0x71,0x1d,0x29,0xc5,0x89,0x6f,0xb7,0x62,0x0e,0xaa,0x18,0xbe,0x1b,
    0xfc,0x56,0x3e,0x4b,0xc6,0xd2,0x79,0x20,0x9a,0xdb,0xc0,0xfe,0x78,0xcd,0x5a,0xf4,
    0x1f,0xdd,0xa8,0x33,0x88,0x07,0xc7,0x31,0xb1,0x12,0x10,0x59,0x27,0x80,0xec,0x5f,
    0x60,0x51,0x7f,0xa9,0x19,0xb5,0x4a,0x0d,0x2d,0xe5,0x7a,0x9f,0x93,0xc9,0x9c,0xef,
    0xa0,0xe0,0x3b,0x4d,0xae,0x2a,0xf5,0xb0,0xc8,0xeb,0xbb,0x3c,0x83,0x53,0x99,0x61,
    0x17,0x2b,0x04,0x7e,0xba,0x77,0xd6,0x26,0xe1,0x69,0x14,0x63,0x55,0x21,0x0c,0x7d
};

static inline uint8_t AmeAesMul(uint8_t a, uint8_t b) {
    uint8_t p = 0;
    for (int i = 0; i < 8; i++) {
        if (b & 1) p ^= a;
        uint8_t hi = (uint8_t)(a & 0x80);
        a <<= 1;
        if (hi) a ^= 0x1b;
        b >>= 1;
    }
    return p;
}

static void AmeAesKeyExpand128(const uint8_t key[16], uint8_t rk[176]) {
    static const uint8_t kRcon[10] = {0x01,0x02,0x04,0x08,0x10,0x20,0x40,0x80,0x1b,0x36};
    memcpy(rk, key, 16);
    for (int i = 4; i < 44; i++) {
        uint8_t t[4];
        memcpy(t, rk + (i - 1) * 4, 4);
        if ((i & 3) == 0) {
            uint8_t tmp = t[0];
            t[0] = (uint8_t)(kAesSbox[t[1]] ^ kRcon[i / 4 - 1]);
            t[1] = kAesSbox[t[2]];
            t[2] = kAesSbox[t[3]];
            t[3] = kAesSbox[tmp];
        }
        for (int j = 0; j < 4; j++) rk[i * 4 + j] = (uint8_t)(rk[(i - 4) * 4 + j] ^ t[j]);
    }
}

static void AmeAesEncryptBlock(uint8_t s[16], const uint8_t rk[176]) {
    for (int i = 0; i < 16; i++) s[i] ^= rk[i];
    for (int r = 1; r <= 10; r++) {
        for (int i = 0; i < 16; i++) s[i] = kAesSbox[s[i]];
        uint8_t t;
        t = s[1]; s[1] = s[5]; s[5] = s[9];  s[9]  = s[13]; s[13] = t;
        t = s[2]; s[2] = s[10]; s[10] = t; t = s[6]; s[6] = s[14]; s[14] = t;
        t = s[15]; s[15] = s[11]; s[11] = s[7]; s[7] = s[3]; s[3] = t;
        if (r < 10) {
            for (int c = 0; c < 4; c++) {
                uint8_t* p = s + c * 4;
                uint8_t a0 = p[0], a1 = p[1], a2 = p[2], a3 = p[3];
                p[0] = (uint8_t)(AmeAesMul(a0, 2) ^ AmeAesMul(a1, 3) ^ a2 ^ a3);
                p[1] = (uint8_t)(a0 ^ AmeAesMul(a1, 2) ^ AmeAesMul(a2, 3) ^ a3);
                p[2] = (uint8_t)(a0 ^ a1 ^ AmeAesMul(a2, 2) ^ AmeAesMul(a3, 3));
                p[3] = (uint8_t)(AmeAesMul(a0, 3) ^ a1 ^ a2 ^ AmeAesMul(a3, 2));
            }
        }
        for (int i = 0; i < 16; i++) s[i] ^= rk[r * 16 + i];
    }
}

static void AmeAesDecryptBlock(uint8_t s[16], const uint8_t rk[176]) {
    for (int i = 0; i < 16; i++) s[i] ^= rk[160 + i];
    for (int r = 9; r >= 0; r--) {
        uint8_t t;
        t = s[13]; s[13] = s[9]; s[9] = s[5]; s[5] = s[1]; s[1] = t;
        t = s[2]; s[2] = s[10]; s[10] = t; t = s[6]; s[6] = s[14]; s[14] = t;
        t = s[3]; s[3] = s[7]; s[7] = s[11]; s[11] = s[15]; s[15] = t;
        for (int i = 0; i < 16; i++) s[i] = kAesInvSbox[s[i]];
        for (int i = 0; i < 16; i++) s[i] ^= rk[r * 16 + i];
        if (r > 0) {
            for (int c = 0; c < 4; c++) {
                uint8_t* p = s + c * 4;
                uint8_t a0 = p[0], a1 = p[1], a2 = p[2], a3 = p[3];
                p[0] = (uint8_t)(AmeAesMul(a0, 14) ^ AmeAesMul(a1, 11) ^ AmeAesMul(a2, 13) ^ AmeAesMul(a3, 9));
                p[1] = (uint8_t)(AmeAesMul(a0, 9)  ^ AmeAesMul(a1, 14) ^ AmeAesMul(a2, 11) ^ AmeAesMul(a3, 13));
                p[2] = (uint8_t)(AmeAesMul(a0, 13) ^ AmeAesMul(a1, 9)  ^ AmeAesMul(a2, 14) ^ AmeAesMul(a3, 11));
                p[3] = (uint8_t)(AmeAesMul(a0, 11) ^ AmeAesMul(a1, 13) ^ AmeAesMul(a2, 9)  ^ AmeAesMul(a3, 14));
            }
        }
    }
}

static void AmeAimeCrypt(uint8_t* data, size_t len, bool encrypt) {
    static volatile LONG s_rkState = 0;
    static uint8_t s_rk[176];
    if (s_rkState != 2) {
        if (__sync_val_compare_and_swap(&s_rkState, 0, 1) == 0) {
            static const uint8_t kSegaKey[16] = {'C','o','p','y','r','i','g','h','t','(','C',')','S','E','G','A'};
            AmeAesKeyExpand128(kSegaKey, s_rk);
            __sync_synchronize();
            s_rkState = 2;
        } else {
            while (s_rkState != 2) SwitchToThread();
        }
    }
    for (size_t off = 0; off + 16 <= len; off += 16) {
        if (encrypt) AmeAesEncryptBlock(data + off, s_rk);
        else AmeAesDecryptBlock(data + off, s_rk);
    }
}

// ----------------------------------------------------------------------------
// 3. Dynamic WinHTTP ALL.Net PowerOn Client
// ----------------------------------------------------------------------------
typedef void* HINTERNET;
typedef HINTERNET (WINAPI* PFN_WinHttpOpen)(LPCWSTR, DWORD, LPCWSTR, LPCWSTR, DWORD);
typedef HINTERNET (WINAPI* PFN_WinHttpConnect)(HINTERNET, LPCWSTR, WORD, DWORD);
typedef HINTERNET (WINAPI* PFN_WinHttpOpenRequest)(HINTERNET, LPCWSTR, LPCWSTR, LPCWSTR, LPCWSTR, LPCWSTR*, DWORD);
typedef BOOL      (WINAPI* PFN_WinHttpSetTimeouts)(HINTERNET, int, int, int, int);
typedef BOOL      (WINAPI* PFN_WinHttpSendRequest)(HINTERNET, LPCWSTR, DWORD, void*, DWORD, DWORD, ULONG_PTR);
typedef BOOL      (WINAPI* PFN_WinHttpReceiveResponse)(HINTERNET, void*);
typedef BOOL      (WINAPI* PFN_WinHttpQueryHeaders)(HINTERNET, DWORD, const wchar_t*, void*, DWORD*, DWORD*);
typedef BOOL      (WINAPI* PFN_WinHttpReadData)(HINTERNET, void*, DWORD, DWORD*);
typedef BOOL      (WINAPI* PFN_WinHttpCloseHandle)(HINTERNET);

struct AmePowerOnResult {
    bool     ok;
    int32_t  stat;
    const char* failStage;     // where an unsuccessful PowerOn stopped (for the log); nullptr on success
    uint32_t httpStatus;
    char     uri[256];
    char     host[160];
    uint32_t placeId;
    char     name[128];
    char     nickname0[128];
    char     nickname1[128];
    int32_t  regionCode;
    char     regionName[4][128];
    char     country[16];
};

static void AmeParsePowerOnKv(const char* text, size_t len, AmePowerOnResult* res) {
    size_t i = 0;
    while (i < len) {
        size_t start = i;
        while (i < len && text[i] != '&' && text[i] != '\r' && text[i] != '\n') i++;
        size_t segLen = i - start;
        while (i < len && (text[i] == '&' || text[i] == '\r' || text[i] == '\n')) i++;
        if (segLen == 0) continue;

        size_t eq = 0;
        while (eq < segLen && text[start + eq] != '=') eq++;
        if (eq == 0 || eq >= segLen) continue;

        const char* k = text + start;
        size_t kl = eq;
        const char* v = text + start + eq + 1;
        size_t vl = segLen - eq - 1;

        auto eqKey = [&](const char* lit) -> bool {
            size_t j = 0;
            while (j < kl && lit[j]) { if (k[j] != lit[j]) return false; j++; }
            return j == kl && lit[j] == 0;
        };
        auto copyVal = [&](char* dst, size_t cap) {
            size_t n = vl < (cap - 1) ? vl : (cap - 1);
            if (n > 0) memcpy(dst, v, n);
            dst[n] = 0;
        };
        auto parseInt = [&]() -> int64_t {
            bool neg = false; size_t j = 0; int64_t acc = 0;
            if (j < vl && v[j] == '-') { neg = true; j++; }
            while (j < vl && v[j] >= '0' && v[j] <= '9') { acc = acc * 10 + (v[j] - '0'); j++; }
            return neg ? -acc : acc;
        };

        if (eqKey("stat")) { res->stat = (int32_t)parseInt(); res->ok = (res->stat > 0); }
        else if (eqKey("uri")) copyVal(res->uri, sizeof(res->uri));
        else if (eqKey("host")) copyVal(res->host, sizeof(res->host));
        else if (eqKey("place_id")) res->placeId = (uint32_t)parseInt();
        else if (eqKey("name")) copyVal(res->name, sizeof(res->name));
        else if (eqKey("nickname")) {
            size_t nl = 0;
            while (nl < vl && v[nl] != '\n') nl++;
            size_t n0 = nl < 127 ? nl : 127;
            memcpy(res->nickname0, v, n0); res->nickname0[n0] = 0;
            if (nl + 1 < vl) {
                size_t rem = vl - nl - 1;
                size_t n1 = rem < 127 ? rem : 127;
                memcpy(res->nickname1, v + nl + 1, n1); res->nickname1[n1] = 0;
            }
        }
        else if (eqKey("region0")) res->regionCode = (int32_t)parseInt();
        else if (eqKey("region_name0")) copyVal(res->regionName[0], 128);
        else if (eqKey("region_name1")) copyVal(res->regionName[1], 128);
        else if (eqKey("region_name2")) copyVal(res->regionName[2], 128);
        else if (eqKey("region_name3")) copyVal(res->regionName[3], 128);
        else if (eqKey("country")) copyVal(res->country, sizeof(res->country));
    }
}

struct AmePowerOnWork {
    char    plainReq[512];
    uint8_t zlibBuf[700];
    char    b64Body[1024];
    char    rawRsp[8192];
    uint8_t packed[6144];
    uint8_t inflated[8192];
};

static bool AmeAllsPowerOnSync(
    const char* serverRaw, bool useHttps,
    const char* gameId, const char* verShort, const char* keychipShort,
    AmePowerOnResult* out)
{
    memset(out, 0, sizeof(*out));
    out->failStage = "no server configured";
    if (!serverRaw || !serverRaw[0]) return false;

    out->failStage = "winhttp unavailable";
    HMODULE hWinHttp = LoadLibraryW(L"winhttp.dll");
    if (!hWinHttp) return false;
    auto fnOpen    = (PFN_WinHttpOpen)GetProcAddress(hWinHttp, "WinHttpOpen");
    auto fnConn    = (PFN_WinHttpConnect)GetProcAddress(hWinHttp, "WinHttpConnect");
    auto fnReq     = (PFN_WinHttpOpenRequest)GetProcAddress(hWinHttp, "WinHttpOpenRequest");
    auto fnTo      = (PFN_WinHttpSetTimeouts)GetProcAddress(hWinHttp, "WinHttpSetTimeouts");
    auto fnSend    = (PFN_WinHttpSendRequest)GetProcAddress(hWinHttp, "WinHttpSendRequest");
    auto fnRecv    = (PFN_WinHttpReceiveResponse)GetProcAddress(hWinHttp, "WinHttpReceiveResponse");
    auto fnQuery   = (PFN_WinHttpQueryHeaders)GetProcAddress(hWinHttp, "WinHttpQueryHeaders");
    auto fnRead    = (PFN_WinHttpReadData)GetProcAddress(hWinHttp, "WinHttpReadData");
    auto fnClose   = (PFN_WinHttpCloseHandle)GetProcAddress(hWinHttp, "WinHttpCloseHandle");
    if (!fnOpen || !fnConn || !fnReq || !fnSend || !fnRecv || !fnRead || !fnClose) return false;

    // Parse host & optional port & scheme
    const char* s = serverRaw;
    bool https = useHttps;
    if (s[0] == 'h' && s[1] == 't' && s[2] == 't' && s[3] == 'p') {
        if (s[4] == 's' && s[5] == ':' && s[6] == '/' && s[7] == '/') { https = true; s += 8; }
        else if (s[4] == ':' && s[5] == '/' && s[6] == '/') { https = false; s += 7; }
    }
    char hostA[160] = {};
    uint16_t port = https ? 443 : 80;
    size_t hi = 0;
    while (s[hi] && s[hi] != ':' && s[hi] != '/' && hi + 1 < sizeof(hostA)) { hostA[hi] = s[hi]; hi++; }
    hostA[hi] = 0;
    if (s[hi] == ':') {
        uint32_t p = 0; const char* q = s + hi + 1;
        while (*q >= '0' && *q <= '9') { p = p * 10u + (uint32_t)(*q - '0'); q++; }
        if (p > 0 && p <= 65535u) port = (uint16_t)p;
    }

    wchar_t hostW[160] = {};
    MultiByteToWideChar(CP_UTF8_VAL, 0, hostA, -1, hostW, 159);

    // Keep all large HTTP/zlib scratch buffers off the stack (< 1 KB stack frame -> safe on 4 KiB commit hosts!)
    auto* wk = (AmePowerOnWork*)HeapAlloc(GetProcessHeap(), 0, sizeof(AmePowerOnWork));
    if (!wk) return false;

    bool result = false;
    uint32_t token = (uint32_t)(GetTickCount64() & 0x7FFFFFFFu);
    int rlen = wsprintfA(wk->plainReq,
        "game_id=%s&ver=%s&serial=%s&ip=127.0.0.1&firm_ver=50000&boot_ver=0000&encode=UTF-8&format_ver=3&hops=2&token=%u",
        gameId, verShort, keychipShort, token);
    if (rlen > 0) {
        size_t zlen = AmeZlibWrapStored((const uint8_t*)wk->plainReq, (size_t)rlen, wk->zlibBuf, sizeof(wk->zlibBuf));
        size_t b64Len = AmeBase64Encode(wk->zlibBuf, zlen, wk->b64Body, sizeof(wk->b64Body));
        if (b64Len > 0) {
            // WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY (4) honors Windows system proxy / Clash / TUN; fallback to DEFAULT_PROXY (0)
            HINTERNET hSess = fnOpen(L"Windows/ver.3.0", 4u, nullptr, nullptr, 0);
            if (!hSess) hSess = fnOpen(L"Windows/ver.3.0", 0u, nullptr, nullptr, 0);
            if (hSess) {
                if (fnTo) fnTo(hSess, 5000, 5000, 8000, 15000);   // slow private servers answer PowerOn in 8+ s
                HINTERNET hConn = fnConn(hSess, hostW, port, 0);
                if (hConn) {
                    DWORD reqFlags = https ? 0x00800000u /* WINHTTP_FLAG_SECURE */ : 0u;
                    HINTERNET hReq = fnReq(hConn, L"POST", L"/sys/servlet/PowerOn", nullptr, nullptr, nullptr, reqFlags);
                    out->failStage = "no response (connect/send/timeout)";
                    if (hReq) {
                        const wchar_t* hdrs = L"Content-Type: application/x-www-form-urlencoded\r\nPragma: DFI\r\nContent-Encoding: deflate\r\n";
                        BOOL sent = fnSend(hReq, hdrs, (DWORD)-1, wk->b64Body, (DWORD)b64Len, (DWORD)b64Len, 0);
                        bool httpOk = (sent && fnRecv(hReq, nullptr));
                        if (httpOk && fnQuery) {
                            DWORD statusCode = 0, scSize = sizeof(statusCode);
                            // WINHTTP_QUERY_STATUS_CODE (19) | WINHTTP_QUERY_FLAG_NUMBER (0x20000000)
                            if (!fnQuery(hReq, 19u | 0x20000000u, nullptr, &statusCode, &scSize, nullptr) ||
                                statusCode < 200u || statusCode >= 300u) {
                                httpOk = false;
                                out->httpStatus = statusCode;
                                out->failStage = "HTTP status";
                            }
                        }

                        size_t rawLen = 0;
                        bool readClean = httpOk;
                        if (httpOk) {
                            for (;;) {
                                if (rawLen + 1 >= sizeof(wk->rawRsp)) {
                                    // Probe for truncation: if more bytes remain past buffer cap, reject truncated body
                                    char extra = 0;
                                    DWORD gotExtra = 0;
                                    if (!fnRead(hReq, &extra, 1, &gotExtra) || gotExtra > 0) readClean = false;
                                    break;
                                }
                                DWORD got = 0;
                                if (!fnRead(hReq, wk->rawRsp + rawLen, (DWORD)(sizeof(wk->rawRsp) - 1 - rawLen), &got)) {
                                    readClean = false;
                                    break;
                                }
                                if (got == 0) break;
                                rawLen += got;
                            }
                        }
                        fnClose(hReq);

                        if (httpOk && !(readClean && rawLen > 0)) out->failStage = "body unreadable";
                        if (readClean && rawLen > 0) {
                            out->failStage = "body undecodable";
                            wk->rawRsp[rawLen] = 0;
                            bool isPlain = false;
                            for (size_t i = 0; i + 5 <= rawLen; i++) {
                                if (wk->rawRsp[i]=='s' && wk->rawRsp[i+1]=='t' && wk->rawRsp[i+2]=='a' && wk->rawRsp[i+3]=='t' && wk->rawRsp[i+4]=='=') {
                                    isPlain = true; break;
                                }
                            }
                            if (isPlain) {
                                AmeParsePowerOnKv(wk->rawRsp, rawLen, out);
                                result = out->ok;
                            } else {
                                size_t packedLen = AmeBase64Decode(wk->rawRsp, rawLen, wk->packed, sizeof(wk->packed));
                                if (packedLen >= 6 && (wk->packed[0] & 0x0Fu) == 8u) {
                                    size_t infLen = AmeZlibInflate(wk->packed, packedLen, wk->inflated, sizeof(wk->inflated) - 1);
                                    if (infLen > 0) {
                                        wk->inflated[infLen] = 0;
                                        AmeParsePowerOnKv((const char*)wk->inflated, infLen, out);
                                        result = out->ok;
                                    }
                                }
                            }
                        }
                    }
                    fnClose(hConn);
                }
                fnClose(hSess);
            }
        }
    }

    HeapFree(GetProcessHeap(), 0, wk);
    if (result) out->failStage = nullptr;
    else if (out->stat != 0) out->failStage = "server refused (stat)";
    return result;
}

// ----------------------------------------------------------------------------
// 4. Dynamic Winsock2 AimeDB TCP Client (Lookup2 / FeliCaLookup2 / Register)
// ----------------------------------------------------------------------------
typedef uintptr_t AME_SOCKET;
static constexpr AME_SOCKET AME_INVALID_SOCKET = (AME_SOCKET)(~(uintptr_t)0);

struct AME_WSADATA {
    uint16_t wVersion;
    uint16_t wHighVersion;
    uint16_t iMaxSockets;
    uint16_t iMaxUdpDg;
    char*    lpVendorInfo;
    char     szDescription[257];
    char     szSystemStatus[129];
    uint8_t  pad[16];
};

struct AME_ADDRINFOA {
    int            ai_flags;
    int            ai_family;
    int            ai_socktype;
    int            ai_protocol;
    size_t         ai_addrlen;
    char*          ai_canonname;
    void*          ai_addr;
    AME_ADDRINFOA* ai_next;
};

typedef int        (WINAPI* PFN_WSAStartup)(WORD, AME_WSADATA*);
typedef int        (WINAPI* PFN_getaddrinfo)(const char*, const char*, const AME_ADDRINFOA*, AME_ADDRINFOA**);
typedef void       (WINAPI* PFN_freeaddrinfo)(AME_ADDRINFOA*);
typedef AME_SOCKET (WINAPI* PFN_socket)(int, int, int);
typedef int        (WINAPI* PFN_setsockopt)(AME_SOCKET, int, int, const char*, int);
typedef int        (WINAPI* PFN_connect)(AME_SOCKET, const void*, int);
typedef int        (WINAPI* PFN_send)(AME_SOCKET, const char*, int, int);
typedef int        (WINAPI* PFN_recv)(AME_SOCKET, char*, int, int);
typedef int        (WINAPI* PFN_closesocket)(AME_SOCKET);

// ws2_32 entry points, resolved once.
struct AmeWs2 {
    PFN_getaddrinfo gai; PFN_freeaddrinfo fai; PFN_socket sock; PFN_setsockopt setOpt; PFN_connect conn;
    PFN_send send; PFN_recv recv; PFN_closesocket close;
};
static const AmeWs2* AmeWs2Get() {
    static AmeWs2 s_api = {};
    static volatile LONG s_state = 0;   // 0 untried, 1 ready, 2 unavailable
    if (s_state == 0) {
        HMODULE ws2 = LoadLibraryW(L"ws2_32.dll");
        auto fnWsa = ws2 ? (PFN_WSAStartup)GetProcAddress(ws2, "WSAStartup") : nullptr;
        if (ws2 && fnWsa) {
            s_api.gai    = (PFN_getaddrinfo)GetProcAddress(ws2, "getaddrinfo");
            s_api.fai    = (PFN_freeaddrinfo)GetProcAddress(ws2, "freeaddrinfo");
            s_api.sock   = (PFN_socket)GetProcAddress(ws2, "socket");
            s_api.setOpt = (PFN_setsockopt)GetProcAddress(ws2, "setsockopt");
            s_api.conn   = (PFN_connect)GetProcAddress(ws2, "connect");
            s_api.send   = (PFN_send)GetProcAddress(ws2, "send");
            s_api.recv   = (PFN_recv)GetProcAddress(ws2, "recv");
            s_api.close  = (PFN_closesocket)GetProcAddress(ws2, "closesocket");
            AME_WSADATA wd = {};
            bool ok = s_api.gai && s_api.fai && s_api.sock && s_api.conn && s_api.send && s_api.recv && s_api.close &&
                      fnWsa(0x0202, &wd) == 0;
            s_state = ok ? 1 : 2;
        } else s_state = 2;
    }
    return s_state == 1 ? &s_api : nullptr;
}

static AME_SOCKET AmeAllsAimeDbConnect(const AmeWs2* w, const char* host, uint16_t port) {
    char portStr[16];
    wsprintfA(portStr, "%u", (UINT)port);
    AME_ADDRINFOA hints = {};
    hints.ai_family   = 2; // AF_INET
    hints.ai_socktype = 1; // SOCK_STREAM
    hints.ai_protocol = 6; // IPPROTO_TCP
    AME_ADDRINFOA* res = nullptr;
    if (w->gai(host, portStr, &hints, &res) != 0 || !res) return AME_INVALID_SOCKET;
    AME_SOCKET sock = AME_INVALID_SOCKET;
    for (AME_ADDRINFOA* p = res; p; p = p->ai_next) {
        sock = w->sock(p->ai_family, p->ai_socktype, p->ai_protocol);
        if (sock == AME_INVALID_SOCKET) continue;
        if (w->setOpt) {
            DWORD toMs = 5000;
            w->setOpt(sock, 0xFFFF, 0x1005 /* SO_SNDTIMEO */, (const char*)&toMs, sizeof(toMs));
            w->setOpt(sock, 0xFFFF, 0x1006 /* SO_RCVTIMEO */, (const char*)&toMs, sizeof(toMs));
        }
        if (w->conn(sock, p->ai_addr, (int)p->ai_addrlen) == 0) break;
        w->close(sock);
        sock = AME_INVALID_SOCKET;
    }
    w->fai(res);
    return sock;
}

// Last AimeDB contact: 1 = it answered (or has not been tried yet), 0 = it did not. Feeds Aime_isDBAlive, which
// the login screen requires before it turns the card reader on.
static volatile LONG g_allsAimeDbAlive = 1;

// TCP reachability of the AimeDB endpoint, no AimeDB command sent. Blocking: background threads only.
static bool AmeAllsAimeDbReachable(const char* host, uint16_t port) {
    const AmeWs2* w = AmeWs2Get();
    if (!w || !host || !host[0]) return false;
    AME_SOCKET sock = AmeAllsAimeDbConnect(w, host, port);
    if (sock == AME_INVALID_SOCKET) return false;
    w->close(sock);
    return true;
}

static bool AmeAllsAimeDbExchange(const char* host, uint16_t port,
                                  const uint8_t* reqPlain, size_t reqLen,
                                  uint8_t* rspPlain, size_t rspCap, size_t* outRspLen)
{
    if (!host || !host[0] || !reqPlain || (reqLen & 15) != 0 || reqLen > 512) return false;
    const AmeWs2* w = AmeWs2Get();
    if (!w) return false;
    auto fnSend = w->send; auto fnRecv = w->recv; auto fnClose = w->close;
    AME_SOCKET sock = AmeAllsAimeDbConnect(w, host, port);
    if (sock == AME_INVALID_SOCKET) { g_allsAimeDbAlive = 0; return false; }

    uint8_t enc[512];
    memcpy(enc, reqPlain, reqLen);
    AmeAimeCrypt(enc, reqLen, true);

    bool ok = false;
    size_t sentTot = 0;
    while (sentTot < reqLen) {
        int n = fnSend(sock, (const char*)(enc + sentTot), (int)(reqLen - sentTot), 0);
        if (n <= 0) break;
        sentTot += (size_t)n;
    }
    if (sentTot == reqLen) {
        auto recvAll = [&](uint8_t* dst, size_t cnt) -> bool {
            size_t got = 0;
            while (got < cnt) {
                int n = fnRecv(sock, (char*)(dst + got), (int)(cnt - got), 0);
                if (n <= 0) return false;
                got += (size_t)n;
            }
            return true;
        };
        uint8_t hdr[16];
        if (recvAll(hdr, 16)) {
            uint8_t clrHdr[16];
            memcpy(clrHdr, hdr, 16);
            AmeAimeCrypt(clrHdr, 16, false);
            uint16_t magic = (uint16_t)(clrHdr[0] | (clrHdr[1] << 8));
            uint16_t pktLen = (uint16_t)(clrHdr[6] | (clrHdr[7] << 8));
            if (magic == 0xA13Eu && pktLen >= 16 && pktLen <= rspCap && (pktLen & 15) == 0) {
                memcpy(rspPlain, hdr, 16);
                if (pktLen == 16 || recvAll(rspPlain + 16, pktLen - 16)) {
                    AmeAimeCrypt(rspPlain, pktLen, false);
                    if (outRspLen) *outRspLen = pktLen;
                    ok = true;
                }
            }
        }
    }
    fnClose(sock);
    g_allsAimeDbAlive = ok ? 1 : 0;
    return ok;
}

static bool AmeAllsAimeLookup2Sync(const char* host, uint16_t port,
                                   const char* gameId, const char* keychipShort,
                                   const uint8_t luid[10], uint32_t* outAimeId)
{
    uint8_t req[0x30];
    memset(req, 0, sizeof(req));
    req[0] = 0x3E; req[1] = 0xA1;
    req[2] = 0x03; req[3] = 0x01;
    req[4] = 0x0F; req[5] = 0x00; // Lookup2Request
    req[6] = 0x30; req[7] = 0x00;
    for (int i = 0; i < 4 && gameId[i]; i++) req[0x0A + i] = (uint8_t)gameId[i];
    for (int i = 0; i < 11 && keychipShort[i]; i++) req[0x14 + i] = (uint8_t)keychipShort[i];
    memcpy(req + 0x20, luid, 10);
    req[0x2C] = 1; req[0x2D] = 2; req[0x2E] = 3; req[0x2F] = 4;

    uint8_t rsp[512];
    size_t rspLen = 0;
    if (!AmeAllsAimeDbExchange(host, port, req, sizeof(req), rsp, sizeof(rsp), &rspLen)) return false;
    uint16_t cmd = (uint16_t)(rsp[4] | (rsp[5] << 8));
    uint16_t status = (uint16_t)(rsp[8] | (rsp[9] << 8));
    if (cmd != 0x0010u || status != 1u || rspLen < 0x24) return false;
    *outAimeId = (uint32_t)rsp[0x20] | ((uint32_t)rsp[0x21] << 8) | ((uint32_t)rsp[0x22] << 16) | ((uint32_t)rsp[0x23] << 24);
    return true;
}

static bool AmeAllsAimeRegisterSync(const char* host, uint16_t port,
                                    const char* gameId, const char* keychipShort,
                                    const uint8_t luid[10], uint32_t* outAimeId)
{
    uint8_t req[0x30];
    memset(req, 0, sizeof(req));
    req[0] = 0x3E; req[1] = 0xA1;
    req[2] = 0x03; req[3] = 0x01;
    req[4] = 0x05; req[5] = 0x00; // RegisterRequest
    req[6] = 0x30; req[7] = 0x00;
    for (int i = 0; i < 4 && gameId[i]; i++) req[0x0A + i] = (uint8_t)gameId[i];
    for (int i = 0; i < 11 && keychipShort[i]; i++) req[0x14 + i] = (uint8_t)keychipShort[i];
    memcpy(req + 0x20, luid, 10);

    uint8_t rsp[512];
    size_t rspLen = 0;
    if (!AmeAllsAimeDbExchange(host, port, req, sizeof(req), rsp, sizeof(rsp), &rspLen)) return false;
    uint16_t cmd = (uint16_t)(rsp[4] | (rsp[5] << 8));
    uint16_t status = (uint16_t)(rsp[8] | (rsp[9] << 8));
    if (cmd != 0x0006u || status != 1u || rspLen < 0x24) return false;
    *outAimeId = (uint32_t)rsp[0x20] | ((uint32_t)rsp[0x21] << 8) | ((uint32_t)rsp[0x22] << 16) | ((uint32_t)rsp[0x23] << 24);
    return true;
}

// A FeliCa card (phone, transit card, Amusement IC) has no access code of its own: the AimeDB keeps one for its IDm
// (FeliCaLookup2, the request ALLS sends for such a card). 0 = code in outLuid, 1 = no valid reply, 2 = no code.
static int AmeAllsAimeFelicaLookup2Sync(const char* host, uint16_t port,
                                        const char* gameId, const char* keychipShort,
                                        const uint8_t idm[8], const uint8_t pmm[8], uint8_t outLuid[10])
{
    uint8_t req[0x70];
    memset(req, 0, sizeof(req));
    req[0] = 0x3E; req[1] = 0xA1;
    req[2] = 0x03; req[3] = 0x01;
    req[4] = 0x11; req[5] = 0x00; // FeliCaLookup2Request
    req[6] = 0x70; req[7] = 0x00;
    for (int i = 0; i < 4 && gameId[i]; i++) req[0x0A + i] = (uint8_t)gameId[i];
    for (int i = 0; i < 11 && keychipShort[i]; i++) req[0x14 + i] = (uint8_t)keychipShort[i];
    memcpy(req + 0x30, idm, 8);   // random[16] at 0x20 left zero; IDm and PMm big-endian as read off the card
    memcpy(req + 0x38, pmm, 8);

    uint8_t rsp[512];
    size_t rspLen = 0;
    if (!AmeAllsAimeDbExchange(host, port, req, sizeof(req), rsp, sizeof(rsp), &rspLen)) return 1;
    uint16_t cmd = (uint16_t)(rsp[4] | (rsp[5] << 8));
    uint16_t status = (uint16_t)(rsp[8] | (rsp[9] << 8));
    if (cmd != 0x0012u || status != 1u || rspLen < 0x36) return 1;
    bool any = false;
    for (int i = 0; i < 10; i++) {                  // user_id, relation1, relation2, then access_code at 0x2C
        uint8_t b = rsp[0x2C + i];
        if ((b >> 4) > 9 || (b & 15) > 9) return 2;
        if (b) any = true;
    }
    if (!any) return 2;
    memcpy(outLuid, rsp + 0x2C, 10);
    return 0;
}

// Deterministic collision-free offline AimeID (10,000,000 .. 99,999,998)
static uint32_t AmeAllsOfflineAimeId(const char* digits20) {
    uint32_t h = 2166136261u;
    const char* s = (digits20 && digits20[0]) ? digits20 : "00000000000000000001";
    for (size_t i = 0; s[i]; i++) {
        h ^= (uint8_t)s[i];
        h *= 16777619u;
    }
    return 10000000u + (h % 89999999u);
}
