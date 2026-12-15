#pragma once

// ============================================================================
// AME-ZERO v7.0 — Native Cake.dll Silicon-Boundary Implementation (8/8 Exports)
// ============================================================================
// Bound via mono_dllmap_insert(NULL, "Cake", NULL, ame_kernel_path, NULL).
// Zero IL rewriting, zero Mono.Cecil, zero disk cache, 100% stock Assembly-CSharp.
// ============================================================================

#include "ame_win32.h"

extern "C" void* __cdecl memcpy(void* dst, const void* src, size_t count);

extern "C" int32_t WINAPI GetEncryptedSize(int32_t inSize) {
    return inSize > 0 ? inSize : 0;
}

extern "C" BOOL WINAPI Encrypt(const uint8_t* inData, uint8_t* outData, int32_t inSize, int32_t* outSize) {
    if (inSize < 0) return FALSE;
    if (inSize > 0 && inData && outData && inData != outData) {
        memcpy(outData, inData, (size_t)inSize);
    }
    if (outSize) *outSize = inSize;
    return TRUE;
}

extern "C" BOOL WINAPI Decrypt(const uint8_t* inData, uint8_t* outData, int32_t inSize, int32_t* outSize) {
    if (inSize < 0) return FALSE;
    if (inSize > 0 && inData && outData && inData != outData) {
        memcpy(outData, inData, (size_t)inSize);
    }
    if (outSize) *outSize = inSize;
    return TRUE;
}

extern "C" int32_t WINAPI GetObfuscatorLength(const uint8_t* inData, int32_t length) {
    (void)inData;
    return length > 0 ? length : 0;
}

extern "C" BOOL WINAPI Obfuscator(const char* api, uint8_t* outData, int32_t length) {
    if (length < 0) return FALSE;
    if (length > 0 && api && outData) {
        memcpy(outData, api, (size_t)length);
    }
    return TRUE;
}

extern "C" const char* WINAPI GetHttpEncryptHeader() {
    return "Mai-Encoding";
}

extern "C" const char* WINAPI GetHttpEncryptVersion() {
    return "1.99";
}

extern "C" BOOL WINAPI CheckServerParameter(const uint8_t* inData, const uint8_t* compare) {
    (void)inData;
    (void)compare;
    return TRUE;
}
