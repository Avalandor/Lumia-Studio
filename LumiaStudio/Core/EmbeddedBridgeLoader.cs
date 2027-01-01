using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace LumiaStudio;

public enum BridgeHostState
{
    NotInitialized = 0,
    Ready,
    UsingLegacyManualBridge,
    NoReShade,
    NoAddonSupport,
    GShadeIncompatible,
    BundledBinaryMissing,
    LoadFailed,
}

/// <summary>
/// Loads the bundled LumiaStudioBridge.addon64 directly from the plugin's own install directory
/// via a shadow copy in pluginConfigs\LumiaStudio\bridge_cache\ — zero runtime downloads,
/// zero writes to FFXIV's game\ folder, and zero file locks during Dalamud reloads/updates.
/// </summary>
public sealed class EmbeddedBridgeLoader : IDisposable
{
    public const string BridgeFileName = "LumiaStudioBridge.addon64";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int InitBridgeDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ShutdownBridgeDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint GetVersionDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint GetBasePathDelegate(byte[] outBuf, uint bufSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint GetModuleHandleW(string lpModuleName);

    private readonly string _pluginDir;
    private readonly string _cacheDir;
    private nint _loadedHandle;
    private ShutdownBridgeDelegate? _shutdownFn;
    private bool _disposed;

    public BridgeHostState State { get; private set; } = BridgeHostState.NotInitialized;
    public uint EmbeddedBridgeVersion { get; private set; }
    public bool IsGShadeDetected { get; private set; }
    public bool HasLegacyManualBridge { get; private set; }
    public string LegacyManualBridgePath { get; private set; } = string.Empty;
    public string ReShadeBasePath { get; private set; } = string.Empty;
    public string DetailMessage { get; private set; } = string.Empty;

    public EmbeddedBridgeLoader(string pluginDir, string configRoot)
    {
        _pluginDir = pluginDir;
        _cacheDir  = Path.Combine(configRoot, "bridge_cache");
    }

    public void Initialize()
    {
        if (State != BridgeHostState.NotInitialized || _disposed)
            return;

        ReShadeBasePath = DetectGameDir();
        IsGShadeDetected = DetectGShade(ReShadeBasePath);

        // 1. Check if a legacy manual LumiaStudioBridge.addon64 is already loaded (e.g. from game\)
        nint existingMod = GetModuleHandleW(BridgeFileName);
        if (existingMod != 0)
        {
            PruneStaleCacheFiles(_cacheDir, keepFileName: null);
            HasLegacyManualBridge = true;
            LegacyManualBridgePath = TryGetModulePath(BridgeFileName);
            uint legacyVer = 0;
            try
            {
                if (NativeLibrary.TryGetExport(existingMod, "HSBridge_GetVersion", out nint legacyVerPtr))
                {
                    var verFn = Marshal.GetDelegateForFunctionPointer<GetVersionDelegate>(legacyVerPtr);
                    legacyVer = verFn();
                }
            }
            catch { }

            State = BridgeHostState.UsingLegacyManualBridge;
            if (legacyVer < 10000u)
            {
                DetailMessage = string.IsNullOrEmpty(LegacyManualBridgePath)
                    ? "Incompatible legacy manual LumiaStudioBridge.addon64 (< v1.0.0). Close FFXIV and delete it from game\\ so the embedded bridge can auto-load."
                    : $"Incompatible legacy manual bridge (< v1.0.0) at {LegacyManualBridgePath}. Close FFXIV and delete it to switch to the auto-updating embedded bridge.";
            }
            else
            {
                DetailMessage = string.IsNullOrEmpty(LegacyManualBridgePath)
                    ? $"Using manual LumiaStudioBridge.addon64 ({FormatVersion(legacyVer)}) already loaded in FFXIV."
                    : $"Using manual bridge ({FormatVersion(legacyVer)}) at {LegacyManualBridgePath}. Delete it after closing FFXIV to switch to auto-updating embedded bridge.";
            }
            return;
        }

        // 2. Locate bundled bridge binary inside plugin install folder
        string bundledPath = Path.Combine(_pluginDir, BridgeFileName);
        if (!File.Exists(bundledPath))
        {
            State = BridgeHostState.BundledBinaryMissing;
            DetailMessage = $"Bundled {BridgeFileName} not found next to LumiaStudio.dll.";
            return;
        }

        // 3. Prepare deterministic content-hashed shadow path inside pluginConfigs\LumiaStudio\bridge_cache\
        //    (prevents accumulating duplicate DLLs across dev hot-reloads, avoids locking plugin folder,
        //    and auto-prunes any older hashes so at most 1 active .addon64 remains in bridge_cache\).
        string ver = typeof(EmbeddedBridgeLoader).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        string contentHash;
        string shadowFileName;
        string shadowPath;
        try
        {
            Directory.CreateDirectory(_cacheDir);
            contentHash    = ComputeShortContentHash(bundledPath);
            shadowFileName = BuildShadowFileName(ver, contentHash);
            shadowPath     = Path.Combine(_cacheDir, shadowFileName);

            // Auto-prune all stale bridge cache files except the active target hash
            PruneStaleCacheFiles(_cacheDir, shadowFileName);
        }
        catch (Exception ex)
        {
            State = BridgeHostState.LoadFailed;
            DetailMessage = $"Failed to prepare bridge cache copy: {ex.Message}";
            return;
        }

        // 4. Reuse already-mapped identical module on hot-reload, or copy & load fresh outside Loader Lock
        try
        {
            bool reusedExistingModule = false;
            nint existingShadow = GetModuleHandleW(shadowFileName);
            if (existingShadow != 0)
            {
                _loadedHandle = existingShadow;
                reusedExistingModule = true;
            }
            else
            {
                if (!File.Exists(shadowPath) || !string.Equals(ComputeShortContentHash(shadowPath), contentHash, StringComparison.OrdinalIgnoreCase))
                    File.Copy(bundledPath, shadowPath, overwrite: true);

                if (!NativeLibrary.TryLoad(shadowPath, out _loadedHandle) || _loadedHandle == 0)
                {
                    State = BridgeHostState.LoadFailed;
                    DetailMessage = "NativeLibrary.TryLoad failed for embedded bridge.";
                    return;
                }
            }

            if (!TryBindAndInitBridge(_loadedHandle, out int rc))
            {
                State = BridgeHostState.LoadFailed;
                DetailMessage = "Embedded bridge binary is missing HSBridge_Init/Shutdown exports.";
                if (!reusedExistingModule)
                    SafeFreeUnattachedHandle();
                else
                    _loadedHandle = 0;
                return;
            }

            // If a previously mapped instance entered abandoned state (stalled callback during prior unload),
            // fall back to a fresh unique shadow file so this reload gets a clean module instance.
            if (rc == 4 && reusedExistingModule)
            {
                _shutdownFn = null;
                _loadedHandle = 0;
                string fallbackName = BuildShadowFileName(ver, $"{contentHash}_{Guid.NewGuid().ToString("N")[..4]}");
                string fallbackPath = Path.Combine(_cacheDir, fallbackName);
                File.Copy(bundledPath, fallbackPath, overwrite: true);
                if (!NativeLibrary.TryLoad(fallbackPath, out _loadedHandle) || _loadedHandle == 0 ||
                    !TryBindAndInitBridge(_loadedHandle, out rc))
                {
                    State = BridgeHostState.LoadFailed;
                    DetailMessage = "Fallback embedded bridge load failed after prior abandoned shutdown.";
                    SafeFreeUnattachedHandle();
                    return;
                }
                reusedExistingModule = false;
            }

            if (rc == 0 || rc == 3)
            {
                State = BridgeHostState.Ready;
                TryQueryReShadeBasePath();
                DetailMessage = reusedExistingModule
                    ? $"Embedded Bridge {FormatVersion(EmbeddedBridgeVersion)} reattached cleanly (reused module)."
                    : $"Embedded Bridge {FormatVersion(EmbeddedBridgeVersion)} attached to ReShade automatically.";
            }
            else if (rc == 5)
            {
                // Per-PID single-instance mutex blocked duplicate registration (another bridge instance is already active)
                State = BridgeHostState.UsingLegacyManualBridge;
                DetailMessage = $"Another active LumiaStudioBridge instance already holds the per-PID lock in this FFXIV session.";
                _shutdownFn = null;
                if (!reusedExistingModule)
                    SafeFreeUnattachedHandle();
                else
                    _loadedHandle = 0;
            }
            else if (rc == 1)
            {
                State = IsGShadeDetected ? BridgeHostState.GShadeIncompatible : BridgeHostState.NoReShade;
                DetailMessage = IsGShadeDetected
                    ? "GShade detected without compatible ReShade 6 Add-on API. Install ReShade 6.0+ (with full add-on support)."
                    : "ReShade is not loaded in FFXIV. Install ReShade 6.0+ (with full add-on support).";
                _shutdownFn = null;
                if (!reusedExistingModule)
                    SafeFreeUnattachedHandle();
                else
                    _loadedHandle = 0;
            }
            else
            {
                State = IsGShadeDetected ? BridgeHostState.GShadeIncompatible : BridgeHostState.NoAddonSupport;
                DetailMessage = IsGShadeDetected
                    ? "GShade detected, but ReShadeRegisterAddon was rejected (add-on support disabled or API version too old)."
                    : "ReShade detected without Add-on Support (or older than ReShade 6.0 / API v10). Install ReShade 6.0+ with full add-on support.";
                _shutdownFn = null;
                if (!reusedExistingModule)
                    SafeFreeUnattachedHandle();
                else
                    _loadedHandle = 0;
            }
        }
        catch (Exception ex)
        {
            State = BridgeHostState.LoadFailed;
            DetailMessage = $"Embedded bridge initialization error: {ex.Message}";
            _shutdownFn = null;
        }
    }

    private bool TryBindAndInitBridge(nint handle, out int rc)
    {
        rc = -1;
        if (handle == 0 ||
            !NativeLibrary.TryGetExport(handle, "HSBridge_Init", out nint initPtr) ||
            !NativeLibrary.TryGetExport(handle, "HSBridge_Shutdown", out nint shutdownPtr))
        {
            return false;
        }

        var initFn = Marshal.GetDelegateForFunctionPointer<InitBridgeDelegate>(initPtr);
        _shutdownFn = Marshal.GetDelegateForFunctionPointer<ShutdownBridgeDelegate>(shutdownPtr);

        if (NativeLibrary.TryGetExport(handle, "HSBridge_GetVersion", out nint verPtr))
        {
            var verFn = Marshal.GetDelegateForFunctionPointer<GetVersionDelegate>(verPtr);
            EmbeddedBridgeVersion = verFn();
        }

        rc = initFn();
        return true;
    }

    public static string BuildShadowFileName(string version, string shortHash)
        => $"lumiabridge_{version}_{shortHash}.addon64";

    public static string ComputeShortContentHash(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        byte[] hash = SHA256.HashData(fs);
        return Convert.ToHexString(hash.AsSpan(0, 4)).ToLowerInvariant();
    }

    public static int PruneStaleCacheFiles(string cacheDir, string? keepFileName)
    {
        int deleted = 0;
        try
        {
            if (string.IsNullOrEmpty(cacheDir) || !Directory.Exists(cacheDir))
                return 0;

            foreach (string file in Directory.GetFiles(cacheDir, "*bridge_*.addon64"))
            {
                string name = Path.GetFileName(file);
                if (!string.IsNullOrEmpty(keepFileName) &&
                    string.Equals(name, keepFileName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    File.Delete(file);
                    deleted++;
                }
                catch
                {
                    // Still mapped from an earlier build in this game session — cleaned on next launch
                }
            }
        }
        catch { }
        return deleted;
    }

    private void SafeFreeUnattachedHandle()
    {
        if (_loadedHandle == 0) return;
        try { NativeLibrary.Free(_loadedHandle); } catch { }
        _loadedHandle = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Call HSBridge_Shutdown() to unregister ReShade events, drain in-flight render callbacks,
        // and unmap shared memory. Intentionally DO NOT call NativeLibrary.Free(_loadedHandle)
        // to eliminate any render-thread race while the ~30 KB inactive DLL stays safely mapped.
        try
        {
            _shutdownFn?.Invoke();
        }
        catch
        {
            // Never throw during plugin unload
        }
        _shutdownFn = null;
    }

    private void TryQueryReShadeBasePath()
    {
        if (_loadedHandle == 0) return;
        try
        {
            if (NativeLibrary.TryGetExport(_loadedHandle, "HSBridge_GetReShadeBasePath", out nint bpPtr))
            {
                var bpFn = Marshal.GetDelegateForFunctionPointer<GetBasePathDelegate>(bpPtr);
                var buf = new byte[1024];
                uint len = bpFn(buf, (uint)buf.Length);
                if (len > 0 && len < buf.Length)
                {
                    string p = Encoding.UTF8.GetString(buf, 0, (int)len).TrimEnd('\0', '\\', '/');
                    if (Directory.Exists(p))
                        ReShadeBasePath = p;
                }
            }
        }
        catch { }
    }

    private static string DetectGameDir()
    {
        try
        {
            string? procPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(procPath))
            {
                string? dir = Path.GetDirectoryName(procPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    return dir;
            }
        }
        catch { }
        return AppContext.BaseDirectory;
    }

    private static bool DetectGShade(string gameDir)
    {
        try
        {
            if (!string.IsNullOrEmpty(gameDir))
            {
                if (File.Exists(Path.Combine(gameDir, "GShade.ini")) ||
                    Directory.Exists(Path.Combine(gameDir, "gshade-shaders")))
                    return true;
            }

            using var proc = Process.GetCurrentProcess();
            foreach (ProcessModule mod in proc.Modules)
            {
                if (mod.ModuleName != null && mod.ModuleName.Contains("gshade", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch { }
        return false;
    }

    private static string TryGetModulePath(string moduleName)
    {
        try
        {
            using var proc = Process.GetCurrentProcess();
            foreach (ProcessModule mod in proc.Modules)
            {
                if (string.Equals(mod.ModuleName, moduleName, StringComparison.OrdinalIgnoreCase))
                    return mod.FileName ?? string.Empty;
            }
        }
        catch { }
        return string.Empty;
    }

    public static string FormatVersion(uint ver)
    {
        if (ver == 0) return "unknown";
        uint major = ver / 10000u;
        uint minor = (ver / 100u) % 100u;
        uint patch = ver % 100u;
        return $"v{major}.{minor}.{patch}";
    }
}
