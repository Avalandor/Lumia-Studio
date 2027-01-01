#pragma once

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

#include "../Core/BridgeCommon.hpp"
#include "EngineV2Types.hpp"

// ============================================================================
//  ENGINE v2.0 — 16-BIT RAW OPENEXR (.exr) PRE-TONEMAP HDR EXPORTER
//  Captures FFXIV's linear floating-point HDR scene buffer (HS_HDR_SCENE) on
//  demand via temporary gpu_to_cpu staging readback (0 bytes idle VRAM), and
//  writes a standards-compliant OpenEXR 2.0 16-bit Half-Float scanline file
//  (Linear Rec.709/sRGB chromaticities, B/G/R channels) on a background thread.
// ============================================================================

static constexpr uint32_t HSEX_IPC_MAGIC        = 0x48455852u; // 'HEXR'
static constexpr uint32_t HSEX_IPC_VERSION      = 1u;
static constexpr const wchar_t *HSEX_IPC_PREFIX = L"Local\\LumiaHdrExrIPC_v1";

enum HSHdrExrStatusCode : uint32_t
{
    HSEX_STATUS_IDLE               = 0u,
    HSEX_STATUS_OK                 = 1u,
    HSEX_STATUS_BUSY               = 2u,
    HSEX_STATUS_NO_HDR_BUFFER      = 3u,
    HSEX_STATUS_UNSUPPORTED_FORMAT = 4u,
    HSEX_STATUS_READBACK_FAILED    = 5u,
    HSEX_STATUS_INVALID_PATH       = 6u,
    HSEX_STATUS_WRITE_FAILED       = 7u,
};

#pragma pack(push, 4)

struct HSHdrExrIpcV1
{
    // Request Block (written by C# plugin; requestSeq written last with release barrier)
    uint32_t magic;            // HSEX_IPC_MAGIC ('HEXR')
    uint32_t version;          // HSEX_IPC_VERSION (1)
    uint32_t requestSeq;       // Monotonic request counter (> 0 triggers capture)
    uint32_t flags;            // Reserved (0 = 16-bit Half-Float RGB OpenEXR)
    uint16_t outputPath[260];  // UTF-16LE NUL-terminated destination .exr file path

    // Response Block (written by Bridge; completedSeq written last with release barrier)
    uint32_t completedSeq;     // Matches requestSeq once capture/write finishes (or fails)
    uint32_t statusCode;       // HSHdrExrStatusCode
    uint32_t width;            // Captured image width in pixels
    uint32_t height;           // Captured image height in pixels
    uint32_t srcFormat;        // reshade::api::format of captured HDR render target
    float    peakHdr;          // Peak linear HDR channel value in captured frame
    char     statusText[128];  // Short ASCII status / diagnostic summary
};

#pragma pack(pop)

static_assert(sizeof(HSHdrExrIpcV1) == 688, "HSHdrExrIpcV1 size mismatch");

// ============================================================================
//  EXR IPC STATE & MANAGED BACKGROUND WRITER THREAD
// ============================================================================
static HANDLE              g_exrIpcHandle   = nullptr;
static HSHdrExrIpcV1      *g_exrIpcView     = nullptr;
static uint32_t            g_exrLastReqSeq  = 0u;
static bool                g_exrHasInitSeq  = false;
static std::atomic<bool>   g_exrWorkerBusy{ false };
static std::mutex          g_exrThreadMutex;
static std::thread         g_exrWorkerThread;

static bool TryOpenHdrExrIpcMemory()
{
    if (g_exrIpcView != nullptr)
        return true;

    wchar_t mapName[96];
    if (!MakePidMapName(mapName, HSEX_IPC_PREFIX))
        return false;

    g_exrIpcHandle = OpenFileMappingW(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, mapName);
    if (g_exrIpcHandle == nullptr)
        return false;

    void *ptr = MapViewOfFile(g_exrIpcHandle, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, sizeof(HSHdrExrIpcV1));
    if (ptr == nullptr)
    {
        CloseHandle(g_exrIpcHandle);
        g_exrIpcHandle = nullptr;
        return false;
    }

    g_exrIpcView = static_cast<HSHdrExrIpcV1 *>(ptr);
    return true;
}

static void CloseHdrExrIpcMemory()
{
    if (g_exrIpcView != nullptr)
    {
        UnmapViewOfFile(g_exrIpcView);
        g_exrIpcView = nullptr;
    }
    if (g_exrIpcHandle != nullptr)
    {
        CloseHandle(g_exrIpcHandle);
        g_exrIpcHandle = nullptr;
    }
    g_exrLastReqSeq = 0u;
    g_exrHasInitSeq = false;
}

static void JoinExrWorkerThread()
{
    std::thread toJoin;
    {
        std::lock_guard<std::mutex> lock(g_exrThreadMutex);
        if (g_exrWorkerThread.joinable())
            toJoin = std::move(g_exrWorkerThread);
    }
    if (toJoin.joinable())
        toJoin.join();
}

static void ShutdownHdrExrExporter()
{
    JoinExrWorkerThread();
    g_exrWorkerBusy.store(false, std::memory_order_release);
    CloseHdrExrIpcMemory();
}

static void PublishExrResult(
    uint32_t seq,
    uint32_t statusCode,
    uint32_t width,
    uint32_t height,
    uint32_t srcFormat,
    float peakHdr,
    const char *msg)
{
    if (g_exrIpcView == nullptr)
        return;

    g_exrIpcView->statusCode = statusCode;
    g_exrIpcView->width      = width;
    g_exrIpcView->height     = height;
    g_exrIpcView->srcFormat  = srcFormat;
    g_exrIpcView->peakHdr    = std::isfinite(peakHdr) ? peakHdr : 0.0f;

    std::memset(g_exrIpcView->statusText, 0, sizeof(g_exrIpcView->statusText));
    if (msg != nullptr)
    {
        const size_t n = (std::min)(std::strlen(msg), sizeof(g_exrIpcView->statusText) - 1u);
        std::memcpy(g_exrIpcView->statusText, msg, n);
    }

    std::atomic_thread_fence(std::memory_order_release);
    g_exrIpcView->completedSeq = seq;
}

// ============================================================================
//  SAFE PATH VALIDATION (NO UNC, NO ADS, STRICT .exr EXTENSION)
// ============================================================================
static bool IsSafeExrOutputPath(const std::wstring &path)
{
    if (path.size() < 7u || path.size() >= 260u)
        return false;

    // Require local absolute drive path (e.g. C:\...) and reject UNC paths
    const wchar_t drive = path[0];
    const bool isDriveLetter = (drive >= L'A' && drive <= L'Z') || (drive >= L'a' && drive <= L'z');
    if (!isDriveLetter || path[1] != L':' || (path[2] != L'\\' && path[2] != L'/'))
        return false;

    for (size_t i = 0; i < path.size(); ++i)
    {
        const wchar_t c = path[i];
        if (c < 0x20u || c == L'*' || c == L'?' || c == L'"' || c == L'<' || c == L'>' || c == L'|')
            return false;
        if (c == L':' && i != 1u)
            return false; // Reject NTFS Alternate Data Streams
    }

    if (path.find(L"..") != std::wstring::npos)
        return false;

    // Require case-insensitive .exr suffix
    const size_t len = path.size();
    const wchar_t e0 = path[len - 4u];
    const wchar_t e1 = path[len - 3u];
    const wchar_t e2 = path[len - 2u];
    const wchar_t e3 = path[len - 1u];
    const bool extOk =
        (e0 == L'.') &&
        (e1 == L'e' || e1 == L'E') &&
        (e2 == L'x' || e2 == L'X') &&
        (e3 == L'r' || e3 == L'R');
    return extOk;
}

static bool EnsureParentDirectoriesExist(const std::wstring &filePath)
{
    const size_t slash = filePath.find_last_of(L"\\/");
    if (slash == std::wstring::npos || slash <= 2u)
        return true;

    std::wstring dir = filePath.substr(0, slash);
    if (GetFileAttributesW(dir.c_str()) != INVALID_FILE_ATTRIBUTES)
        return true;

    for (size_t i = 3u; i <= dir.size(); ++i)
    {
        if (i == dir.size() || dir[i] == L'\\' || dir[i] == L'/')
        {
            std::wstring sub = dir.substr(0, i);
            if (!sub.empty())
            {
                const DWORD attrs = GetFileAttributesW(sub.c_str());
                if (attrs == INVALID_FILE_ATTRIBUTES)
                {
                    if (!CreateDirectoryW(sub.c_str(), nullptr) && GetLastError() != ERROR_ALREADY_EXISTS)
                        return false;
                }
            }
        }
    }
    return true;
}

// ============================================================================
//  IEEE-754 HALF-FLOAT CONVERSION & FORMAT DECODERS
// ============================================================================
static inline uint16_t SanitizeHalfPositive(uint16_t h)
{
    // Clamp negative values, NaN, and Inf to +0.0 (linear scene radiance >= 0)
    if ((h & 0x8000u) != 0u || (h & 0x7C00u) == 0x7C00u)
        return 0x0000u;
    return h;
}

static inline float PositiveHalfToFloat(uint16_t h)
{
    const uint32_t exp  = (h >> 10) & 0x1Fu;
    const uint32_t mant = h & 0x03FFu;
    if (exp == 0u)
        return static_cast<float>(mant) * (1.0f / 16777216.0f); // mant * 2^-24
    if (exp == 31u)
        return 0.0f;
    const uint32_t fBits = ((exp + 112u) << 23) | (mant << 13);
    float f = 0.0f;
    std::memcpy(&f, &fBits, sizeof(f));
    return f;
}

static inline uint16_t PositiveFloatToHalf(float f)
{
    if (!std::isfinite(f) || f <= 0.0f)
        return 0x0000u;
    if (f >= 65504.0f)
        return 0x7BFFu; // Max finite IEEE-754 binary16

    uint32_t bits = 0u;
    std::memcpy(&bits, &f, sizeof(bits));
    const int32_t exp  = static_cast<int32_t>((bits >> 23) & 0xFFu) - 127;
    const uint32_t mant = bits & 0x007FFFFFu;

    if (exp < -24)
        return 0x0000u;

    if (exp < -14)
    {
        // Subnormal half-float
        const uint32_t shift = static_cast<uint32_t>(-14 - exp);
        const uint32_t fullMant = (0x00800000u | mant);
        const uint32_t hMant = (fullMant + (1u << (shift + 12u))) >> (shift + 13u);
        return static_cast<uint16_t>(hMant & 0x03FFu);
    }

    const uint32_t hExp = static_cast<uint32_t>(exp + 15);
    const uint32_t rounded = ((hExp << 10) | (mant >> 13)) + ((mant >> 12) & 1u);
    return (rounded >= 0x7BFFu) ? 0x7BFFu : static_cast<uint16_t>(rounded);
}

static inline uint16_t UnpackFloat11ToHalf(uint32_t bits11)
{
    const uint32_t exp  = (bits11 >> 6) & 0x1Fu;
    const uint32_t mant = bits11 & 0x3Fu;
    if (exp == 31u)
        return 0x0000u; // NaN / Inf -> 0
    return static_cast<uint16_t>((exp << 10) | (mant << 4));
}

static inline uint16_t UnpackFloat10ToHalf(uint32_t bits10)
{
    const uint32_t exp  = (bits10 >> 5) & 0x1Fu;
    const uint32_t mant = bits10 & 0x1Fu;
    if (exp == 31u)
        return 0x0000u; // NaN / Inf -> 0
    return static_cast<uint16_t>((exp << 10) | (mant << 5));
}

static inline uint32_t GetHdrFormatBytesPerPixel(format fmt)
{
    switch (fmt)
    {
    case format::r16g16b16a16_float: return 8u;
    case format::r11g11b10_float:    return 4u;
    case format::r32g32b32_float:    return 12u;
    case format::r32g32b32a32_float: return 16u;
    default:                         return 0u;
    }
}

// ============================================================================
//  STANDARDS-COMPLIANT OPENEXR 2.0 16-BIT HALF-FLOAT SCANLINE WRITER
// ============================================================================
static inline void ExrAppendBytes(std::vector<uint8_t> &buf, const void *data, size_t len)
{
    const auto *p = static_cast<const uint8_t *>(data);
    buf.insert(buf.end(), p, p + len);
}

static inline void ExrAppendCStr(std::vector<uint8_t> &buf, const char *s)
{
    ExrAppendBytes(buf, s, std::strlen(s) + 1u);
}

static inline void ExrAppendU32(std::vector<uint8_t> &buf, uint32_t v)
{
    ExrAppendBytes(buf, &v, sizeof(v));
}

static inline void ExrAppendI32(std::vector<uint8_t> &buf, int32_t v)
{
    ExrAppendBytes(buf, &v, sizeof(v));
}

static inline void ExrAppendF32(std::vector<uint8_t> &buf, float v)
{
    ExrAppendBytes(buf, &v, sizeof(v));
}

static void ExrAppendAttr(std::vector<uint8_t> &hdr, const char *name, const char *type, const void *val, int32_t size)
{
    ExrAppendCStr(hdr, name);
    ExrAppendCStr(hdr, type);
    ExrAppendI32(hdr, size);
    ExrAppendBytes(hdr, val, static_cast<size_t>(size));
}

struct ExrWriteJob
{
    uint32_t             reqSeq     = 0u;
    uint32_t             width      = 0u;
    uint32_t             height     = 0u;
    uint32_t             rowStride  = 0u;
    format               pixelFmt   = format::unknown;
    std::wstring         outputPath;
    std::vector<uint8_t> rawPixels;
};

static bool WriteOpenExrHalfRgbFile(const ExrWriteJob &job, float &outPeakHdr)
{
    outPeakHdr = 0.0f;
    if (job.width == 0u || job.height == 0u || job.rawPixels.empty())
        return false;

    if (!EnsureParentDirectoriesExist(job.outputPath))
        return false;

    // 1. Build OpenEXR 2.0 header (single-part scanline, uncompressed 16-bit Half RGB, Rec.709 linear)
    std::vector<uint8_t> hdr;
    hdr.reserve(512);

    ExrAppendU32(hdr, 20000630u); // OpenEXR magic (0x76, 0x2F, 0x31, 0x01)
    ExrAppendU32(hdr, 2u);        // Version 2, single-part scanline

    // channels attribute (strict alphabetical order: B, G, R)
    {
        std::vector<uint8_t> chlist;
        const char *names[3] = { "B", "G", "R" };
        for (int i = 0; i < 3; ++i)
        {
            ExrAppendCStr(chlist, names[i]);
            ExrAppendI32(chlist, 1); // HALF = 1
            const uint8_t linearAndPad[4] = { 0, 0, 0, 0 };
            ExrAppendBytes(chlist, linearAndPad, 4);
            ExrAppendI32(chlist, 1); // xSampling
            ExrAppendI32(chlist, 1); // ySampling
        }
        chlist.push_back(0u); // chlist terminator
        ExrAppendAttr(hdr, "channels", "chlist", chlist.data(), static_cast<int32_t>(chlist.size()));
    }

    // Standard Rec.709 / Linear sRGB chromaticities so Lightroom, Photoshop & DaVinci read color space natively
    {
        const float chroma[8] = {
            0.6400f, 0.3300f, // Red primary
            0.3000f, 0.6000f, // Green primary
            0.1500f, 0.0600f, // Blue primary
            0.3127f, 0.3290f  // D65 white point
        };
        ExrAppendAttr(hdr, "chromaticities", "chromaticities", chroma, static_cast<int32_t>(sizeof(chroma)));
    }

    {
        const char *comment = "Captured by Lumia Studio Engine v2.0 (Pre-Tonemap 16-Bit Linear HDR)";
        ExrAppendAttr(hdr, "comments", "string", comment, static_cast<int32_t>(std::strlen(comment)));
    }

    const uint8_t noCompression = 0u; // NO_COMPRESSION (universally supported, fastest write)
    ExrAppendAttr(hdr, "compression", "compression", &noCompression, 1);

    const int32_t box[4] = { 0, 0, static_cast<int32_t>(job.width - 1u), static_cast<int32_t>(job.height - 1u) };
    ExrAppendAttr(hdr, "dataWindow",    "box2i", box, 16);
    ExrAppendAttr(hdr, "displayWindow", "box2i", box, 16);

    const uint8_t lineOrder = 0u; // INCREASING_Y
    ExrAppendAttr(hdr, "lineOrder", "lineOrder", &lineOrder, 1);

    const float aspect = 1.0f;
    ExrAppendAttr(hdr, "pixelAspectRatio", "float", &aspect, 4);

    const float center[2] = { 0.0f, 0.0f };
    ExrAppendAttr(hdr, "screenWindowCenter", "v2f", center, 8);

    const float swWidth = 1.0f;
    ExrAppendAttr(hdr, "screenWindowWidth", "float", &swWidth, 4);

    hdr.push_back(0u); // End of header

    // 2. Write atomically to <path>.tmp then MoveFileExW -> <path>
    const std::wstring tmpPath = job.outputPath + L".tmp";
    FILE *fp = nullptr;
    if (_wfopen_s(&fp, tmpPath.c_str(), L"wb") != 0 || fp == nullptr)
        return false;

    // Larger stdio buffer cuts write syscalls for 4K/8K EXR files
    std::vector<char> ioBuf(262144);
    std::setvbuf(fp, ioBuf.data(), _IOFBF, ioBuf.size());

    bool ok = (std::fwrite(hdr.data(), 1, hdr.size(), fp) == hdr.size());

    // 3. Write scanline offset table (height * uint64_t)
    const uint64_t pixelRowBytes = static_cast<uint64_t>(job.width) * 6ULL; // 3 channels * uint16_t
    const uint64_t blockBytes    = 8ULL + pixelRowBytes;                    // y (4B) + size (4B) + planes
    const uint64_t firstBlockOff = static_cast<uint64_t>(hdr.size()) + static_cast<uint64_t>(job.height) * sizeof(uint64_t);

    if (ok)
    {
        std::vector<uint64_t> offsets(job.height);
        for (uint32_t y = 0u; y < job.height; ++y)
            offsets[y] = firstBlockOff + static_cast<uint64_t>(y) * blockBytes;
        ok = (std::fwrite(offsets.data(), sizeof(uint64_t), offsets.size(), fp) == offsets.size());
    }

    // 4. Decode and emit scanlines in planar B, G, R half-float order
    if (ok)
    {
        const int32_t pixelDataSize = static_cast<int32_t>(pixelRowBytes);
        std::vector<uint16_t> planeB(job.width);
        std::vector<uint16_t> planeG(job.width);
        std::vector<uint16_t> planeR(job.width);
        float peak = 0.0f;

        for (uint32_t y = 0u; y < job.height && ok; ++y)
        {
            const uint8_t *srcRow = job.rawPixels.data() + static_cast<size_t>(y) * static_cast<size_t>(job.rowStride);

            if (job.pixelFmt == format::r16g16b16a16_float)
            {
                const auto *px = reinterpret_cast<const uint16_t *>(srcRow);
                for (uint32_t x = 0u; x < job.width; ++x)
                {
                    const uint16_t hr = SanitizeHalfPositive(px[x * 4u + 0u]);
                    const uint16_t hg = SanitizeHalfPositive(px[x * 4u + 1u]);
                    const uint16_t hb = SanitizeHalfPositive(px[x * 4u + 2u]);
                    planeR[x] = hr;
                    planeG[x] = hg;
                    planeB[x] = hb;
                    const uint16_t hMax = (std::max)(hr, (std::max)(hg, hb));
                    if (hMax > 0x3C00u) // > 1.0f fast check
                    {
                        const float v = PositiveHalfToFloat(hMax);
                        if (v > peak) peak = v;
                    }
                    else if (peak < 1.0f)
                    {
                        const float v = PositiveHalfToFloat(hMax);
                        if (v > peak) peak = v;
                    }
                }
            }
            else if (job.pixelFmt == format::r11g11b10_float)
            {
                const auto *px = reinterpret_cast<const uint32_t *>(srcRow);
                for (uint32_t x = 0u; x < job.width; ++x)
                {
                    const uint32_t packed = px[x];
                    const uint16_t hr = UnpackFloat11ToHalf(packed & 0x7FFu);
                    const uint16_t hg = UnpackFloat11ToHalf((packed >> 11) & 0x7FFu);
                    const uint16_t hb = UnpackFloat10ToHalf((packed >> 22) & 0x3FFu);
                    planeR[x] = hr;
                    planeG[x] = hg;
                    planeB[x] = hb;
                    const uint16_t hMax = (std::max)(hr, (std::max)(hg, hb));
                    const float v = PositiveHalfToFloat(hMax);
                    if (v > peak) peak = v;
                }
            }
            else if (job.pixelFmt == format::r32g32b32a32_float || job.pixelFmt == format::r32g32b32_float)
            {
                const uint32_t comps = (job.pixelFmt == format::r32g32b32a32_float) ? 4u : 3u;
                const auto *px = reinterpret_cast<const float *>(srcRow);
                for (uint32_t x = 0u; x < job.width; ++x)
                {
                    const float fr = px[x * comps + 0u];
                    const float fg = px[x * comps + 1u];
                    const float fb = px[x * comps + 2u];
                    planeR[x] = PositiveFloatToHalf(fr);
                    planeG[x] = PositiveFloatToHalf(fg);
                    planeB[x] = PositiveFloatToHalf(fb);
                    if (std::isfinite(fr) && fr > peak) peak = fr;
                    if (std::isfinite(fg) && fg > peak) peak = fg;
                    if (std::isfinite(fb) && fb > peak) peak = fb;
                }
            }

            const int32_t blockHdr[2] = { static_cast<int32_t>(y), pixelDataSize };
            if (std::fwrite(blockHdr, sizeof(int32_t), 2, fp) != 2 ||
                std::fwrite(planeB.data(), sizeof(uint16_t), job.width, fp) != job.width ||
                std::fwrite(planeG.data(), sizeof(uint16_t), job.width, fp) != job.width ||
                std::fwrite(planeR.data(), sizeof(uint16_t), job.width, fp) != job.width)
            {
                ok = false;
            }
        }

        outPeakHdr = peak;
    }

    if (std::fclose(fp) != 0)
        ok = false;

    if (!ok)
    {
        DeleteFileW(tmpPath.c_str());
        return false;
    }

    if (!MoveFileExW(tmpPath.c_str(), job.outputPath.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
    {
        DeleteFileW(tmpPath.c_str());
        return false;
    }

    return true;
}

// ============================================================================
//  RENDER-THREAD ON-DEMAND STAGING READBACK (CALLED ON PRESENT BEFORE HDR RESET)
// ============================================================================
static void ProcessHdrExrExportOnPresent(effect_runtime *runtime, uint32_t presentTick)
{
    if (runtime == nullptr)
        return;

    if (g_exrIpcView == nullptr)
    {
        if ((presentTick % 30u) == 11u)
            TryOpenHdrExrIpcMemory();
        if (g_exrIpcView == nullptr)
            return;
    }

    if (g_exrIpcView->magic != HSEX_IPC_MAGIC || g_exrIpcView->version != HSEX_IPC_VERSION)
        return;

    const uint32_t reqSeq = static_cast<uint32_t>(
        ReadAcquire(reinterpret_cast<const volatile LONG *>(&g_exrIpcView->requestSeq)));

    if (!g_exrHasInitSeq)
    {
        g_exrHasInitSeq = true;
        g_exrLastReqSeq = reqSeq;
        return;
    }

    if (reqSeq == g_exrLastReqSeq || reqSeq == 0u)
        return;

    g_exrLastReqSeq = reqSeq;

    if (g_exrWorkerBusy.load(std::memory_order_acquire))
    {
        PublishExrResult(reqSeq, HSEX_STATUS_BUSY, 0u, 0u, 0u, 0.0f, "Previous 16-bit EXR write is still finishing.");
        return;
    }

    // Copy & validate requested UTF-16 output path
    wchar_t pathBuf[260] = {};
    for (size_t i = 0; i < 259u; ++i)
    {
        const uint16_t ch = g_exrIpcView->outputPath[i];
        pathBuf[i] = static_cast<wchar_t>(ch);
        if (ch == 0u)
            break;
    }
    pathBuf[259] = L'\0';
    std::wstring outputPath(pathBuf);

    if (!IsSafeExrOutputPath(outputPath))
    {
        PublishExrResult(reqSeq, HSEX_STATUS_INVALID_PATH, 0u, 0u, 0u, 0.0f, "Invalid or unsafe .exr destination path.");
        return;
    }

    // Snapshot active Pre-Tonemap Linear HDR GPU texture metadata
    resource srcTex = { 0 };
    uint32_t srcW = 0u, srcH = 0u;
    format   srcTexFmt = format::unknown;
    format   srcPixFmt = format::unknown;
    {
        std::lock_guard<std::mutex> lock(g_hdrResMutex);
        if (g_hdrEnabled.load(std::memory_order_acquire) && g_hdrCapturedThisFrame && g_hdrSlot.tex.handle != 0)
        {
            srcTex    = g_hdrSlot.tex;
            srcW      = g_hdrSlot.width;
            srcH      = g_hdrSlot.height;
            srcTexFmt = g_hdrSlot.fmt;
            srcPixFmt = g_hdrSlot.srvFmt;
        }
    }

    if (srcTex.handle == 0 || srcW < 16u || srcH < 16u)
    {
        PublishExrResult(reqSeq, HSEX_STATUS_NO_HDR_BUFFER, 0u, 0u, 0u, 0.0f,
            "No active Pre-Tonemap HDR frame yet (enable Native Pre-Tonemap HDR in Settings -> Engine v2.0).");
        return;
    }

    const uint32_t bpp = GetHdrFormatBytesPerPixel(srcPixFmt);
    if (bpp == 0u)
    {
        PublishExrResult(reqSeq, HSEX_STATUS_UNSUPPORTED_FORMAT, srcW, srcH, static_cast<uint32_t>(srcPixFmt), 0.0f,
            "Unsupported HDR render target format.");
        return;
    }

    device *dev = runtime->get_device();
    command_queue *queue = runtime->get_command_queue();
    if (dev == nullptr || queue == nullptr)
    {
        PublishExrResult(reqSeq, HSEX_STATUS_READBACK_FAILED, srcW, srcH, static_cast<uint32_t>(srcPixFmt), 0.0f,
            "GPU device/command queue unavailable.");
        return;
    }

    command_list *cmdList = queue->get_immediate_command_list();
    if (cmdList == nullptr)
    {
        PublishExrResult(reqSeq, HSEX_STATUS_READBACK_FAILED, srcW, srcH, static_cast<uint32_t>(srcPixFmt), 0.0f,
            "Immediate command list unavailable.");
        return;
    }

    // Create temporary 1-mip gpu_to_cpu staging texture (destroyed right after memcpy -> 0 idle VRAM!)
    resource_desc stDesc = {};
    stDesc.type                    = resource_type::texture_2d;
    stDesc.texture.width           = srcW;
    stDesc.texture.height          = srcH;
    stDesc.texture.depth_or_layers = 1u;
    stDesc.texture.levels          = 1u;
    stDesc.texture.format          = srcTexFmt;
    stDesc.texture.samples         = 1u;
    stDesc.heap                    = memory_heap::gpu_to_cpu;
    stDesc.usage                   = resource_usage::copy_dest;
    stDesc.flags                   = resource_flags::none;

    resource staging = { 0 };
    if (!dev->create_resource(stDesc, nullptr, resource_usage::copy_dest, &staging))
    {
        PublishExrResult(reqSeq, HSEX_STATUS_READBACK_FAILED, srcW, srcH, static_cast<uint32_t>(srcPixFmt), 0.0f,
            "Failed to allocate temporary HDR staging texture.");
        return;
    }

    cmdList->copy_texture_region(srcTex, 0u, nullptr, staging, 0u, nullptr);
    queue->flush_immediate_command_list();
    queue->wait_idle();

    subresource_data mapped = {};
    const bool mappedOk = dev->map_texture_region(staging, 0u, nullptr, map_access::read_only, &mapped);
    if (!mappedOk || mapped.data == nullptr)
    {
        if (mappedOk)
            dev->unmap_texture_region(staging, 0u);
        dev->destroy_resource(staging);
        PublishExrResult(reqSeq, HSEX_STATUS_READBACK_FAILED, srcW, srcH, static_cast<uint32_t>(srcPixFmt), 0.0f,
            "Failed to map HDR staging texture for CPU readback.");
        return;
    }

    const uint32_t tightRowBytes = srcW * bpp;
    const uint32_t srcRowPitch   = (mapped.row_pitch >= tightRowBytes) ? mapped.row_pitch : tightRowBytes;

    ExrWriteJob job;
    job.reqSeq     = reqSeq;
    job.width      = srcW;
    job.height     = srcH;
    job.rowStride  = tightRowBytes;
    job.pixelFmt   = srcPixFmt;
    job.outputPath = std::move(outputPath);

    bool copyOk = true;
    try
    {
        job.rawPixels.resize(static_cast<size_t>(tightRowBytes) * static_cast<size_t>(srcH));
        const auto *srcBase = static_cast<const uint8_t *>(mapped.data);
        for (uint32_t y = 0u; y < srcH; ++y)
        {
            std::memcpy(
                job.rawPixels.data() + static_cast<size_t>(y) * static_cast<size_t>(tightRowBytes),
                srcBase + static_cast<size_t>(y) * static_cast<size_t>(srcRowPitch),
                tightRowBytes);
        }
    }
    catch (...)
    {
        copyOk = false;
    }

    dev->unmap_texture_region(staging, 0u);
    dev->destroy_resource(staging);

    if (!copyOk)
    {
        PublishExrResult(reqSeq, HSEX_STATUS_READBACK_FAILED, srcW, srcH, static_cast<uint32_t>(srcPixFmt), 0.0f,
            "Out of memory copying HDR frame to RAM.");
        return;
    }

    // Reap any previous finished worker thread before launching the new one
    JoinExrWorkerThread();
    g_exrWorkerBusy.store(true, std::memory_order_release);

    try
    {
        std::lock_guard<std::mutex> lock(g_exrThreadMutex);
        g_exrWorkerThread = std::thread([job = std::move(job)]() mutable {
            float peakHdr = 0.0f;
            const bool wrote = WriteOpenExrHalfRgbFile(job, peakHdr);
            if (wrote)
            {
                char msg[128] = {};
                std::snprintf(msg, sizeof(msg), "Saved %ux%u 16-bit RAW EXR (Peak %.2fx HDR)",
                    job.width, job.height, peakHdr);
                PublishExrResult(job.reqSeq, HSEX_STATUS_OK, job.width, job.height,
                    static_cast<uint32_t>(job.pixelFmt), peakHdr, msg);
            }
            else
            {
                PublishExrResult(job.reqSeq, HSEX_STATUS_WRITE_FAILED, job.width, job.height,
                    static_cast<uint32_t>(job.pixelFmt), peakHdr, "Failed to write 16-bit EXR file to disk.");
            }
            g_exrWorkerBusy.store(false, std::memory_order_release);
        });
    }
    catch (...)
    {
        g_exrWorkerBusy.store(false, std::memory_order_release);
        PublishExrResult(reqSeq, HSEX_STATUS_WRITE_FAILED, srcW, srcH, static_cast<uint32_t>(srcPixFmt), 0.0f,
            "Failed to launch background EXR writer thread.");
    }
}
