using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using MostaqlK.Core;
using MostaqlK.Core.Diagnostics;
using MostaqlK.Core.Platform;

namespace MostaqlK.Services.Diagnostics;

// S2486: every catch in this file is an intentionally empty best-effort path on the native SEH
// crash route - logging or rethrowing here could recurse into the very failure path being handled.
#pragma warning disable S2486, EPC12 // EPC12: crash paths avoid full exception formatting on purpose - touching it can recurse into the failure being handled.

public static partial class CrashReporter
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int UnhandledExceptionFilterDelegate(IntPtr exceptionPointers);

    private static UnhandledExceptionFilterDelegate? _nativeFilterDelegate;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr SetUnhandledExceptionFilter(UnhandledExceptionFilterDelegate lpTopLevelExceptionFilter);

    [DllImport("dbghelp.dll", SetLastError = true)]
    private static extern bool MiniDumpWriteDump(
        IntPtr hProcess,
        uint processId,
        SafeFileHandle hFile,
        uint dumpType,
        ref MinidumpExceptionInformation exceptionParam,
        IntPtr userStreamParam,
        IntPtr callbackParam);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct MinidumpExceptionInformation
    {
        public uint ThreadId;
        public IntPtr ExceptionPointers;
        [MarshalAs(UnmanagedType.Bool)]
        public bool ClientPointers;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExceptionRecord
    {
        public uint ExceptionCode;
        public uint ExceptionFlags;
        public IntPtr InnerExceptionRecord;
        public IntPtr ExceptionAddress;
        public uint NumberParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExceptionPointers
    {
        public IntPtr ExceptionRecord;
        public IntPtr ContextRecord;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentProcessId();

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    static partial void RegisterNativeExceptionFilter()
    {
        try
        {
            _nativeFilterDelegate = NativeUnhandledExceptionCallback;
            _ = SetUnhandledExceptionFilter(_nativeFilterDelegate);
        }
        catch
        {
            // Fail-safe: native handler registration should never crash startup
        }
    }

    private static int NativeUnhandledExceptionCallback(IntPtr exceptionPointers)
    {
        try
        {
            uint exceptionCode = 0;
            IntPtr exceptionAddress = IntPtr.Zero;

            if (exceptionPointers != IntPtr.Zero)
            {
                try
                {
                    var pointers = Marshal.PtrToStructure<ExceptionPointers>(exceptionPointers);
                    if (pointers.ExceptionRecord != IntPtr.Zero)
                    {
                        var record = Marshal.PtrToStructure<ExceptionRecord>(pointers.ExceptionRecord);
                        exceptionCode = record.ExceptionCode;
                        exceptionAddress = record.ExceptionAddress;
                    }
                }
                catch
                {
                    // Best-effort path: a failure here must never mask the primary outcome or fault the host.
                }
            }

            if (!NativeExceptionPolicy.ShouldWriteMinidump(exceptionCode).Value)
            {
                return 0; // EXCEPTION_CONTINUE_SEARCH
            }

            var sb = new StringBuilder();
            var timestamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
            var codeName = NativeExceptionPolicy.NameFor(exceptionCode);

            sb.AppendLine("================================================================================");
            sb.AppendLine($"[{timestamp} UTC] [FATAL/NATIVE_SEH_CRASH] Source: Win32.UnhandledExceptionFilter");
            sb.AppendLine("================================================================================");
            sb.AppendLine("-- NATIVE EXCEPTION CONTEXT --");
            sb.AppendLine($"  Exception Code: {codeName}");
            sb.AppendLine($"  Fault Address: 0x{exceptionAddress.ToInt64():X16}");
            sb.AppendLine($"  Current Thread ID: {GetCurrentThreadId()}");
            sb.AppendLine($"  Process ID: {GetCurrentProcessId()}");

            AppendEnvironmentTelemetry(sb);

            sb.AppendLine("================================================================================");
            sb.AppendLine();

            var logText = sb.ToString();

            lock (WriteLock)
            {
                try
                {
                    var logFilePath = AppPaths.CrashLogFilePath;
                    var logDir = Path.GetDirectoryName(logFilePath);
                    if (!string.IsNullOrEmpty(logDir) && !Directory.Exists(logDir))
                    {
                        Directory.CreateDirectory(logDir);
                    }
                    File.AppendAllText(logFilePath, logText, Encoding.UTF8);
                }
                catch
                {
                    // Best-effort path: a failure here must never mask the primary outcome or fault the host.
                }
            }

            // Write MiniDump
            try
            {
                var dumpPath = AppPaths.CrashDumpFilePath;
                var dumpDir = Path.GetDirectoryName(dumpPath);
                if (!string.IsNullOrEmpty(dumpDir) && !Directory.Exists(dumpDir))
                {
                    Directory.CreateDirectory(dumpDir);
                }

                using var fs = new FileStream(dumpPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
                var dumpExceptionInfo = new MinidumpExceptionInformation
                {
                    ThreadId = GetCurrentThreadId(),
                    ExceptionPointers = exceptionPointers,
                    ClientPointers = false
                };

                // MiniDumpWithIndirectlyReferencedMemory (0x40) | MiniDumpWithThreadInfo (0x1000)
                uint dumpFlags = 0x00000000 | 0x00000040 | 0x00001000;
                MiniDumpWriteDump(
                    GetCurrentProcess(),
                    GetCurrentProcessId(),
                    fs.SafeFileHandle,
                    dumpFlags,
                    ref dumpExceptionInfo,
                    IntPtr.Zero,
                    IntPtr.Zero);
            }
            catch
            {
                // Best-effort path: a failure here must never mask the primary outcome or fault the host.
            }
        }
        catch
        {
            // Best-effort path: a failure here must never mask the primary outcome or fault the host.
        }

        // EXCEPTION_CONTINUE_SEARCH (0) allows Windows Error Reporting / OS default crash handling to proceed
        return 0;
    }
}
