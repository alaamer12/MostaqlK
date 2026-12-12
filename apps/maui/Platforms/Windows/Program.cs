using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using MostaqlK.Core.Diagnostics;
using MostaqlK.Core.Platform;
using MostaqlK.Infrastructure.Notifications;
using MostaqlK.Platforms.Windows;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;


// S2486: every catch in this file is an intentionally empty best-effort path on the crash /
// watchdog / native-forwarding route - logging or rethrowing here could recurse into the very
// failure path being handled. The inline comments document each site.
#pragma warning disable S2486, EPC12 // EPC12: crash paths log only ex.Message on purpose - touching the full exception can recurse into the failure being handled.

namespace MostaqlK.WinUI;

/// <summary>
/// Custom entry point for the Windows application to handle single-instance (singleton) behavior.
/// It uses the Windows App SDK AppLifecycle API to find or register a unique key for the app.
/// </summary>
public static class Program
{
    private static readonly string SingletonMutexName = ChannelIdentity.SingletonMutexName;
    private static readonly string WakeEventName = ChannelIdentity.WakeEventName;
    private static readonly string AppInstanceKey = ChannelIdentity.AppInstanceKey;

    private static Mutex? _singletonMutex;
    private static EventWaitHandle? _wakeEvent;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetModuleFileName(IntPtr hModule, StringBuilder lpFilename, int nSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string lpPathName);

    [DllImport("Microsoft.WindowsAppRuntime.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WindowsAppRuntime_EnsureIsLoaded();

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int processInformationClass,
        ref PROCESS_BASIC_INFORMATION processInformation,
        int processInformationLength,
        out int returnLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_BASIC_INFORMATION
    {
        public IntPtr ExitStatus;
        public IntPtr PebBaseAddress;
        public IntPtr AffinityMask;
        public IntPtr BasePriority;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }

    /// <summary>
    /// One line that says who this process is and who made it, before any WinUI, singleton or
    /// activation code runs. A WER dump whose pid matches no launched instance is un-debuggable
    /// without it: the app's own logs used to interleave two processes with nothing but a timestamp,
    /// so "which process wrote this?" could not be answered after the fact.
    /// </summary>
    private static void LogBirthCertificate(string[] args)
    {
        try
        {
            var self = Process.GetCurrentProcess();
            var parent = "unknown";

            try
            {
                var info = new PROCESS_BASIC_INFORMATION();
                var hr = NtQueryInformationProcess(
                    self.Handle, 0, ref info, Marshal.SizeOf<PROCESS_BASIC_INFORMATION>(), out _);
                if (hr == 0 && info.InheritedFromUniqueProcessId != IntPtr.Zero)
                {
                    var ppid = (int)info.InheritedFromUniqueProcessId.ToInt64();
                    try
                    {
                        using var p = Process.GetProcessById(ppid);
                        parent = $"{p.ProcessName}({ppid})";
                    }
                    catch
                    {
                        parent = $"{ppid} (already exited)";
                    }
                }
            }
            catch (Exception ex)
            {
                parent = $"unavailable ({ex.GetType().Name})";
            }

            LogDebug($"[birth] pid={self.Id} ppid={parent} channel={ChannelIdentity.AppName} "
                     + $"version={FileVersionInfo()} toastActivation={ContainsAny(args, "--toastactivation", "-ToastInAumid", "-ToastActivationId")} "
                     + $"redirectKey={AppInstanceKey} "
                     + $"dataRoot={(ChannelIdentity.TestDataRoot is { } root ? $"ISOLATED({root})" : "default")}");
        }
        catch
        {
            // Diagnostics must never be the reason a launch fails.
        }
    }

    private static string FileVersionInfo()
    {
        try
        {
            return MostaqlK.Core.Platform.AppPaths.VersionTag;
        }
        catch
        {
            return "unknown";
        }
    }

    private static bool ContainsAny(string[] args, params string[] needles) =>
        args.Any(arg => needles.Any(needle => arg.Contains(needle, StringComparison.OrdinalIgnoreCase)));

    [STAThread]
    private static void Main(string[] args)
    {
        // Supervisor mode (`--watchdog <pid>`): a tiny sibling process that only waits for the tray app
        // to die and relaunches it after a native fail-fast. Must run before *anything* else - it never
        // touches WinUI, the singleton mutex, the splash screen or the bundle relocation logic.
        if (AppWatchdog.TryRunAsWatchdog(args).Value)
        {
            return;
        }

        EnsurePersistentBundleExtraction();

        if (TryRelaunchOutOfVolatileExtract(args))
        {
            return;
        }

        LogDebug($"Main started with args: [{string.Join(", ", args)}]");
        LogDebug($"AppContext.BaseDirectory: {AppContext.BaseDirectory}");
        LogDebug($"Environment.CurrentDirectory: {Environment.CurrentDirectory}");
        LogBirthCertificate(args);

        CrashReporter.RegisterGlobalHandlers();
        CrashReporter.CheckAndReportPreviousCrashes();

        // Scoped to missing files on purpose: a FileNotFoundException.FileName is the one detail
        // that names what vanished, and logging *every* exception's full trace from here meant
        // synchronous disk I/O on the throwing thread — a LogDebug failure would re-enter this
        // handler and recurse toward a stack overflow.
        AppDomain.CurrentDomain.FirstChanceException += (s, e) =>
        {
            if (e.Exception is FileNotFoundException fnf)
            {
                // The first few occurrences also carry the throw site: an empty FileName alone (the
                // dozens of "Missing file: ''" lines per session) does not say who asked for it.
                var occurrence = Interlocked.Increment(ref _missingFileCount);
                var site = occurrence <= 5 ? $" at {new StackTrace(1, false).ToString().Replace(Environment.NewLine, " | ")}" : string.Empty;
                LogDebug($"[FirstChanceException] Missing file: '{fnf.FileName}' ({fnf.Message}){site}");
            }
        };

        // Toast COM / notification-center clicks launch LocalServer32 (this exe) even while the
        // tray process is still alive. Showing the splash before we know we are the primary
        // instance is what made a 10h-idle app look like a cold start.
        if (!TryAcquireSingletonMutex())
        {
            HandleSecondaryInstance();
            return;
        }

        StartWakeListener();

        // Primary instance only: clean-exit event + out-of-process supervisor (see AppWatchdog).
        AppWatchdog.InitializeForPrimaryInstance(args, static m => LogDebug(m.Value));

        try
        {
            LogDebug("Calling InitializeWindowsAppRuntime()");
            InitializeWindowsAppRuntime();

            LogDebug("Calling WinRT.ComWrappersSupport.InitializeComWrappers()");
            WinRT.ComWrappersSupport.InitializeComWrappers();

            bool isRedirect = false;
            try
            {
                LogDebug("Calling DecideRedirection()");
                isRedirect = DecideRedirection();
                LogDebug($"DecideRedirection returned: {isRedirect}");
            }
            catch (Exception ex)
            {
                LogDebug($"DecideRedirection failed (continuing as primary instance): {ex}");
                isRedirect = false;
            }

            bool isSilentStart = Array.Exists(args, arg => string.Equals(arg, "--silent-start", StringComparison.OrdinalIgnoreCase));
            MostaqlK.App.IsSilentStart = isSilentStart;

            if (!isRedirect)
            {
                if (!isSilentStart)
                {
                    try
                    {
                        LogDebug("Showing NativeSplashScreen (primary instance)");
                        NativeSplashScreen.Show();
                    }
                    catch (Exception ex)
                    {
                        LogDebug($"NativeSplashScreen.Show threw: {ex}");
                    }
                }
                else
                {
                    LogDebug("Silent startup detected (--silent-start). Skipping NativeSplashScreen.");
                }

                LogDebug("Calling Microsoft.UI.Xaml.Application.Start");
                Microsoft.UI.Xaml.Application.Start((p) =>
                {
                    LogDebug("Inside Application.Start callback");
                    var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                    SynchronizationContext.SetSynchronizationContext(context);
                    LogDebug("Creating new App()");
#pragma warning disable S1848 // The App constructor performs all startup wiring (DI build, event hooks); the instance is intentionally not referenced.
                    new App();
#pragma warning restore S1848
                    LogDebug("App() created successfully");
                });
            }
            else
            {
                LogDebug("App redirected to existing instance; exiting without splash.");
            }
        }
        catch (Exception ex)
        {
            LogCrash("Main.Exception", ex);
            NativeSplashScreen.Hide();
            throw;
        }
    }

    private const long DebugLogRollBytes = 2 * 1024 * 1024;

    private static int _missingFileCount;

    // Per-thread so a write that throws cannot re-enter LogDebug from an exception hook.
    [ThreadStatic]
    private static bool _isWritingDebugLog;

    private static void LogDebug(string msg)
    {
        if (_isWritingDebugLog)
        {
            return;
        }

        _isWritingDebugLog = true;
        try
        {
            string line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} pid:{Environment.ProcessId}] {msg}\n";
            string logDir = MostaqlK.Core.Platform.AppPaths.LogsDirectory;
            Directory.CreateDirectory(logDir);
            var logPath = Path.Combine(logDir, "startup-debug.log");

            var info = new FileInfo(logPath);
            if (info.Exists && info.Length > DebugLogRollBytes)
            {
                // Move, not Replace: File.Replace throws when the backup target does not exist yet,
                // which would swallow the line that triggered it and stop the log rolling entirely.
                File.Move(logPath, Path.Combine(logDir, "startup-debug.log.old"), overwrite: true);
            }

            File.AppendAllText(logPath, line);
        }
        catch 
        {
            // Best-effort path: a failure here must never mask the primary outcome or fault the host.
        }
        finally
        {
            _isWritingDebugLog = false;
        }
    }

    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            if (MostaqlK.Types.Primitives.NonEmptyString.TryFrom(MostaqlK.Types.Primitives.PlainString.From(source), out var key))
            {
                CrashReporter.Report(key, ex, isFatal: PlainBool.True);
            }
            LogDebug($"CRASH in {source}: {ex}");
        }
        catch 
        {
            // Best-effort path: a failure here must never mask the primary outcome or fault the host.
        }
    }

    /// <summary>
    /// Publishes <c>DOTNET_BUNDLE_EXTRACT_BASE_DIR=%LocalAppData%\MostaqlK\bundle-cache</c> into the
    /// User environment so later launches inherit it. The current process is relocated by
    /// <see cref="TryRelaunchOutOfVolatileExtract"/> when the apphost already unpacked into %TEMP%.
    /// </summary>
    private static void EnsurePersistentBundleExtraction()
    {
        try
        {
            var bundleCacheDir = MostaqlK.Core.Platform.AppPaths.BundleCacheDirectory;

            var currentVal = Environment.GetEnvironmentVariable(BundleExtractPolicy.ExtractBaseEnvVar.Value, EnvironmentVariableTarget.User);
            if (!string.Equals(currentVal, bundleCacheDir, StringComparison.OrdinalIgnoreCase))
            {
                Environment.SetEnvironmentVariable(BundleExtractPolicy.ExtractBaseEnvVar.Value, bundleCacheDir, EnvironmentVariableTarget.User);
                BroadcastEnvironmentChange();
                LogDebug($"Configured {BundleExtractPolicy.ExtractBaseEnvVar.Value} in User environment: {bundleCacheDir}");
            }
        }
        catch (Exception ex)
        {
            LogDebug($"EnsurePersistentBundleExtraction note: {ex.Message}");
        }
    }

    /// <summary>
    /// Portable single-file: if this process is already running from <c>%TEMP%\.net\...</c>,
    /// start a sibling with extract dir set to LocalAppData and exit. Must run before the
    /// singleton mutex so the child becomes the primary instance.
    /// </summary>
    private static bool TryRelaunchOutOfVolatileExtract(string[] args)
    {
        try
        {
            var extractDir = AppContext.BaseDirectory;
            var persistent = MostaqlK.Core.Platform.AppPaths.BundleCacheDirectory;
            var plainArgs = args.Select(static a => MostaqlK.Types.Primitives.PlainString.From(a)).ToArray();
            var already = BundleExtractPolicy.HasRelocateArg(plainArgs);
            var fromVolatileTemp = BundleExtractPolicy.ShouldRelaunch(
                MostaqlK.Types.Primitives.PlainString.From(extractDir),
                MostaqlK.Types.Primitives.PlainString.From(Path.GetTempPath()),
                MostaqlK.Types.Primitives.PlainString.From(persistent),
                already);
            var fromForeignChannel = BundleExtractPolicy.ShouldRelaunchFromForeignChannelRoot(
                MostaqlK.Types.Primitives.PlainString.From(extractDir),
                MostaqlK.Types.Primitives.PlainString.From(persistent),
                MostaqlK.Types.Primitives.PlainString.From(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
                already);
            if (!fromVolatileTemp.Value && !fromForeignChannel.Value)
            {
                LogDebug($"Bundle extract dir is durable (or relocate already attempted): {extractDir}");
                return false;
            }

            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                LogDebug("Cannot relaunch portable extract: ProcessPath missing");
                return false;
            }

            var childArgs = BundleExtractPolicy.ArgsWithoutRelocate(plainArgs);
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory,
            };
            psi.Environment[BundleExtractPolicy.ExtractBaseEnvVar.Value] = persistent;
            psi.ArgumentList.Add(BundleExtractPolicy.RelocateArg.Value);
            foreach (var arg in childArgs)
            {
                psi.ArgumentList.Add(arg.Value);
            }

            LogDebug($"Relaunching portable exe out of volatile/foreign extract into {persistent}");
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            LogDebug($"TryRelaunchOutOfVolatileExtract note: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Configures the base directory for Windows App SDK Undocked RegFree WinRT and DLL search path.
    /// In .NET single-file publish, native DLLs are extracted to the temporary bundle directory
    /// rather than AppContext.BaseDirectory (which is the directory containing the .exe).
    /// </summary>
    private static void InitializeWindowsAppRuntime()
    {
        try
        {
            LogDebug("Starting InitializeWindowsAppRuntime");
            bool loaded = NativeLibrary.TryLoad("Microsoft.WindowsAppRuntime.dll", typeof(Program).Assembly, null, out IntPtr handle);
            LogDebug($"NativeLibrary.TryLoad('Microsoft.WindowsAppRuntime.dll') returned: {loaded}, handle: {handle}");
            if (loaded)
            {
                var sb = new StringBuilder(1024);
                if (GetModuleFileName(handle, sb, sb.Capacity) > 0)
                {
                    string dllPath = sb.ToString();
                    LogDebug($"Module file path: {dllPath}");
                    string? dir = Path.GetDirectoryName(dllPath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        // AppContext.BaseDirectory is the portable EXE's directory; the loaded module
                        // identifies the actual apphost extraction tree that holds loose bundle assets.
                        var pinned = BundleExtractionGuard.PinDirectory(FilePathBrand.From(PlainString.From(dir)));
                        LogDebug($"BundleExtractionGuard pinned {pinned} file(s) under {dir}");

                        if (!dir.EndsWith('\\'))
                        {
                            dir += "\\";
                        }
                        LogDebug($"Setting SetDllDirectory={dir}");
                        SetDllDirectory(dir);

                        string currentPath = Environment.GetEnvironmentVariable("PATH") ?? "";
                        if (!currentPath.Contains(dir, StringComparison.OrdinalIgnoreCase))
                        {
                            Environment.SetEnvironmentVariable("PATH", dir + ";" + currentPath);
                        }

                        LogDebug($"Setting MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY={dir}");
                        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", dir);
                        try
                        {
                            int res = WindowsAppRuntime_EnsureIsLoaded();
                            LogDebug($"WindowsAppRuntime_EnsureIsLoaded returned {res}");
                        }
                        catch (Exception ex)
                        {
                            LogDebug($"WindowsAppRuntime_EnsureIsLoaded threw: {ex}");
                        }
                        return;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogDebug($"InitializeWindowsAppRuntime catch: {ex}");
        }

        string baseDir = AppContext.BaseDirectory;
        if (!baseDir.EndsWith('\\'))
        {
            baseDir += "\\";
        }
        SetDllDirectory(baseDir);
        LogDebug($"Fallback setting MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY={baseDir}");
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", baseDir);
    }

    /// <summary>
    /// Checks if another instance of the app is already running.
    /// If so, redirects the current activation to that instance and returns true.
    /// </summary>
    private static bool DecideRedirection()
    {
        bool isRedirect = false;

        // Get the arguments with which the current instance was activated.
        var args = AppInstance.GetCurrent().GetActivatedEventArgs();

        // Find or register a unique key for our application.
        // If the key is already registered, it returns the instance that registered it.
        var keyInstance = AppInstance.FindOrRegisterForKey(AppInstanceKey);

        if (keyInstance.IsCurrent)
        {
            // This is the first instance (or we successfully registered the key).
            // Hook up the Activated event to handle subsequent launch attempts.
            keyInstance.Activated += OnActivated;
        }
        else
        {
            isRedirect = true;

            // Redirect the activation to the existing instance and wait for it to complete.
            // Using .AsTask().Wait() because we are in a synchronous Main method.
#pragma warning disable VSTHRD002 // Single-instance redirect must complete before Main proceeds; WinUI entry point is synchronous.
            keyInstance.RedirectActivationToAsync(args).AsTask().Wait();
#pragma warning restore VSTHRD002
        }

        return isRedirect;
    }

    /// <summary>
    /// Called when a subsequent instance is launched and redirected to this instance.
    /// </summary>
    private static void OnActivated(object? sender, AppActivationArguments e)
    {
        TryOpenUrlFromActivation(e);
        TryRestoreExistingWindow();
    }

    private static bool TryAcquireSingletonMutex()
    {
        try
        {
            _singletonMutex = new Mutex(initiallyOwned: true, SingletonMutexName, out var createdNew);
            if (createdNew)
            {
                return true;
            }

            _singletonMutex.Dispose();
            _singletonMutex = null;
            return false;
        }
        catch (AbandonedMutexException)
        {
            // Previous owner crashed without releasing; this process is now the primary.
            return true;
        }
        catch (Exception ex)
        {
            LogDebug($"TryAcquireSingletonMutex failed (treating as primary): {ex}");
            return true;
        }
    }

    private static void StartWakeListener()
    {
        try
        {
            _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
            var thread = new Thread(() =>
            {
                while (_wakeEvent is not null)
                {
                    try
                    {
                        _wakeEvent.WaitOne();
                        TryRestoreExistingWindow();
                    }
                    catch (Exception ex)
                    {
                        LogDebug($"Wake listener: {ex.Message}");
                    }
                }
            })
            {
                IsBackground = true,
                Name = ChannelIdentity.AppName + ".SingletonWake"
            };
            thread.Start();
        }
        catch (Exception ex)
        {
            LogDebug($"StartWakeListener failed: {ex.Message}");
        }
    }

    private static void HandleSecondaryInstance()
    {
        LogDebug("Secondary instance (toast/COM/activation). No splash; hand off to running process.");

        AppActivationArguments? args = null;
        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            args = AppInstance.GetCurrent().GetActivatedEventArgs();
            TryOpenUrlFromActivation(args);

            foreach (var instance in AppInstance.GetInstances())
            {
                if (instance.IsCurrent)
                {
                    continue;
                }

#pragma warning disable VSTHRD002 // Redirect drain runs on the synchronous Main path before window creation.
                instance.RedirectActivationToAsync(args).AsTask().Wait(TimeSpan.FromSeconds(5));
#pragma warning restore VSTHRD002
                LogDebug("Redirected activation to an existing AppInstance.");
                break;
            }
        }
        catch (Exception ex)
        {
            LogDebug($"Secondary AppInstance handoff failed: {ex}");
            TryOpenUrlFromActivation(args);
        }

        try
        {
            if (EventWaitHandle.TryOpenExisting(WakeEventName, out var wake))
            {
                using (wake)
                {
                    wake.Set();
                }
            }
        }
        catch (Exception ex)
        {
            LogDebug($"Secondary wake pulse failed: {ex.Message}");
        }
    }

    private static void TryOpenUrlFromActivation(AppActivationArguments? args)
    {
        if (args is null)
        {
            return;
        }

        try
        {
            if (args.Data is AppNotificationActivatedEventArgs toast &&
                toast.Arguments.TryGetValue("openUrl", out var url) &&
                !string.IsNullOrWhiteSpace(url))
            {
                NotificationUrlLauncher.OpenUrl(
                    PlainString.From(url),
                    NonEmptyString.From(PlainString.From("Program.Activation")));
            }
        }
        catch (Exception ex)
        {
            LogDebug($"TryOpenUrlFromActivation: {ex.Message}");
        }
    }

    private static void TryRestoreExistingWindow()
    {
        try
        {
            if (MauiWinUIApplication.Current is Microsoft.Maui.MauiWinUIApplication mauiApp)
            {
                mauiApp.Services.GetService<UI.TrayIcon.TrayIconService>()?.RequestRestore();
            }
        }
        catch (Exception ex)
        {
            LogDebug($"TryRestoreExistingWindow: {ex.Message}");
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        UIntPtr wParam,
        string lParam,
        uint fuFlags,
        uint uTimeout,
        out UIntPtr lpdwResult);

    private static void BroadcastEnvironmentChange()
    {
        try
        {
            const uint WM_SETTINGCHANGE = 0x001A;
            const uint SMTO_ABORTIFHUNG = 0x0002;
            SendMessageTimeout(
                new IntPtr(0xFFFF),
                WM_SETTINGCHANGE,
                UIntPtr.Zero,
                "Environment",
                SMTO_ABORTIFHUNG,
                1000,
                out _);
        }
        catch
        {
            // Best-effort: Explorer/toast COM children pick up User env on next launch even without this.
        }
    }
}
