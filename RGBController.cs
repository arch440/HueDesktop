using System.Runtime.InteropServices;
using System.Diagnostics;

namespace HueDesktop;

public sealed class RGBController : IDisposable
{
    private const ushort VendorId = 0x048D;
    private const ushort ProductId = 0x5702;
    private const ushort UsagePage = 0xFF89;
    private const ushort Usage = 0xCC;

    private IntPtr deviceHandle = Native.InvalidHandleValue;
    private IntPtr pawnIoHandle = IntPtr.Zero;
    private IntPtr pawnIoLibrary = IntPtr.Zero;
    private PawnIoExecuteDelegate? pawnIoExecute;
    private PawnIoCloseDelegate? pawnIoClose;
    private byte activeMemorySlots;

    public bool IsBoardAccentConnected => deviceHandle != Native.InvalidHandleValue;
    public bool IsMemoryRgbAvailable => pawnIoHandle != IntPtr.Zero && activeMemorySlots != 0;
    public bool IsPawnIOAvailable => pawnIoHandle != IntPtr.Zero;
    public bool IsPawnIOInstalled => !string.IsNullOrEmpty(FindPawnIoLibrary());
    public string MemoryRgbDiagnostic { get; private set; } = "Not probed.";
    public static string LastDiagnostic { get; private set; } = "Not probed.";
    private static string CandidateDiagnostic { get; set; } = "";

    public RGBController()
    {
        LastDiagnostic = "Probing...";
        CandidateDiagnostic = "";
        deviceHandle = FindDevice();
        ProbePawnIO();
    }

    public void SetBoardAccent(byte red, byte green, byte blue)
    {
        if (!IsBoardAccentConnected)
        {
            throw new InvalidOperationException("The B550I AORUS PRO AX RGB HID interface is not open.");
        }

        uint zoneMask = 0;

        for (uint led = 0; led < 4; led++)
        {
            uint zone = 1U << (int)led;
            byte[] report = new byte[64];

            report[0] = 0xCC;
            report[1] = (byte)(0x20 + led);
            report[2] = (byte)zone;
            report[3] = (byte)(zone >> 8);
            report[4] = (byte)(zone >> 16);
            report[5] = (byte)(zone >> 24);
            report[11] = 1;
            report[12] = 255;
            report[14] = blue;
            report[15] = green;
            report[16] = red;

            if (!Native.HidD_SetFeature(deviceHandle, report, (uint)report.Length))
            {
                throw new IOException($"Failed to update Board Accent LED {led + 1}.");
            }

            zoneMask |= zone;
        }

        byte[] apply = new byte[64];
        apply[0] = 0xCC;
        apply[1] = 0x28;
        apply[2] = (byte)zoneMask;
        apply[3] = (byte)(zoneMask >> 8);
        apply[4] = (byte)(zoneMask >> 16);
        apply[5] = (byte)(zoneMask >> 24);

        if (!Native.HidD_SetFeature(deviceHandle, apply, (uint)apply.Length))
        {
            throw new IOException("Failed to apply the Board Accent update.");
        }
    }

    public void SetMemoryRgb(byte red, byte green, byte blue)
    {
        if (!IsMemoryRgbAvailable)
        {
            throw new InvalidOperationException(MemoryRgbDiagnostic);
        }

        WriteMemoryByte(HyperXApply, 0x01);
        WriteMemoryByte(HyperXModeIndependent, 0x21);

        for (int slotIndex = 0; slotIndex < 4; slotIndex++)
        {
            int slot = SlotMap[slotIndex];
            if ((activeMemorySlots & (1 << slotIndex)) == 0)
            {
                continue;
            }

            byte baseRegister = SlotBases[slot];
            for (int led = 0; led < 5; led++)
            {
                WriteMemoryByte((byte)(baseRegister + (led * 3)), red);
                WriteMemoryByte((byte)(baseRegister + 1 + (led * 3)), green);
                WriteMemoryByte((byte)(baseRegister + 2 + (led * 3)), blue);
                WriteMemoryByte((byte)(baseRegister + 0x10 + (led * 3)), 0x64);
            }
        }

        WriteMemoryByte(HyperXApply, 0x02);
        WriteMemoryByte(HyperXApply, 0x03);
    }

    public Task SetMemoryRgbAsync(byte red, byte green, byte blue)
    {
        SetMemoryRgb(red, green, blue);
        return Task.CompletedTask;
    }

    public void SetBoardAccentAndMemoryRgb(byte red, byte green, byte blue)
    {
        var failures = new List<string>();

        try
        {
            SetBoardAccent(red, green, blue);
        }
        catch (Exception exception)
        {
            failures.Add($"Board Accent: {exception.Message}");
        }

        if (IsMemoryRgbAvailable)
        {
            try
            {
                SetMemoryRgb(red, green, blue);
            }
            catch (Exception exception)
            {
                failures.Add($"Memory RGB: {exception.Message}");
            }
        }

        if (failures.Count > 0)
        {
            throw new IOException(string.Join(Environment.NewLine, failures));
        }
    }

    public static async Task<string> SetMemoryRgbElevatedAsync(byte red, byte green, byte blue)
    {
        string resultPath = Path.Combine(
            Path.GetTempPath(),
            $"HueDesktop-memory-rgb-{Guid.NewGuid():N}.txt");

        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.ProcessPath!,
            Arguments = $"--memory-rgb \"{red},{green},{blue}\" --result \"{resultPath}\"",
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory
        };

        using Process? process = Process.Start(startInfo);
        if (process is null)
        {
            throw new InvalidOperationException("The elevated memory RGB helper could not be started.");
        }

        await process.WaitForExitAsync();

        if (!File.Exists(resultPath))
        {
            return $"Elevated helper exited with code {process.ExitCode}, but did not return a result.";
        }

        string result = await File.ReadAllTextAsync(resultPath);
        File.Delete(resultPath);
        return result;
    }

    public void Dispose()
    {
        if (deviceHandle != Native.InvalidHandleValue)
        {
            Native.CloseHandle(deviceHandle);
            deviceHandle = Native.InvalidHandleValue;
        }

        if (pawnIoHandle != IntPtr.Zero)
        {
            pawnIoClose?.Invoke(pawnIoHandle);
            pawnIoHandle = IntPtr.Zero;
        }

        if (pawnIoLibrary != IntPtr.Zero)
        {
            NativeLibrary.Free(pawnIoLibrary);
            pawnIoLibrary = IntPtr.Zero;
        }

        GC.SuppressFinalize(this);
    }

    private const byte HyperXApply = 0xE1;
    private const byte HyperXModeIndependent = 0xE5;
    private static readonly byte[] SlotBases = [0x11, 0x41, 0x71, 0xA1];
    private static readonly int[] SlotMap = [0, 2, 1, 3];

    private delegate int PawnIoVersionDelegate(out uint version);
    private delegate int PawnIoOpenDelegate(out IntPtr handle);
    private delegate int PawnIoLoadDelegate(IntPtr handle, IntPtr blob, nuint size);
    private delegate int PawnIoExecuteDelegate(
        IntPtr handle,
        [MarshalAs(UnmanagedType.LPStr)] string name,
        ulong[] input,
        nuint inputSize,
        ulong[] output,
        nuint outputSize,
        out nuint returnSize);
    private delegate int PawnIoCloseDelegate(IntPtr handle);

    private void ProbePawnIO()
    {
        string? libraryPath = FindPawnIoLibrary();
        string? modulePath = FindPawnIoModule();

        if (libraryPath is null)
        {
            MemoryRgbDiagnostic = "PawnIO is not installed.";
            return;
        }

        if (modulePath is null)
        {
            MemoryRgbDiagnostic = "PawnIO is installed, but the PIIX4 SMBus module is unavailable.";
            return;
        }

        try
        {
            pawnIoLibrary = NativeLibrary.Load(libraryPath);
            var version = Marshal.GetDelegateForFunctionPointer<PawnIoVersionDelegate>(
                NativeLibrary.GetExport(pawnIoLibrary, "pawnio_version"));
            var open = Marshal.GetDelegateForFunctionPointer<PawnIoOpenDelegate>(
                NativeLibrary.GetExport(pawnIoLibrary, "pawnio_open"));
            var load = Marshal.GetDelegateForFunctionPointer<PawnIoLoadDelegate>(
                NativeLibrary.GetExport(pawnIoLibrary, "pawnio_load"));
            pawnIoExecute = Marshal.GetDelegateForFunctionPointer<PawnIoExecuteDelegate>(
                NativeLibrary.GetExport(pawnIoLibrary, "pawnio_execute"));
            pawnIoClose = Marshal.GetDelegateForFunctionPointer<PawnIoCloseDelegate>(
                NativeLibrary.GetExport(pawnIoLibrary, "pawnio_close"));

            int versionResult = version(out uint pawnIoVersion);
            if (versionResult != 0)
            {
                MemoryRgbDiagnostic = $"PawnIO version check failed: 0x{unchecked((uint)versionResult):X8}.";
                return;
            }

            int openResult = open(out pawnIoHandle);
            if (openResult != 0)
            {
                pawnIoHandle = IntPtr.Zero;
                MemoryRgbDiagnostic = IsPawnIOInstalled
                    ? $"PawnIO is installed, but elevated access is required for memory RGB: 0x{unchecked((uint)openResult):X8}."
                    : $"PawnIO is unavailable: 0x{unchecked((uint)openResult):X8}.";
                return;
            }

            byte[] module = File.ReadAllBytes(modulePath);
            IntPtr moduleBuffer = Marshal.AllocHGlobal(module.Length);
            try
            {
                Marshal.Copy(module, 0, moduleBuffer, module.Length);
                int loadResult = load(pawnIoHandle, moduleBuffer, (nuint)module.Length);
                if (loadResult != 0)
                {
                    MemoryRgbDiagnostic = $"The PIIX4 SMBus module failed to load: 0x{unchecked((uint)loadResult):X8}.";
                    return;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(moduleBuffer);
            }

            ulong[] portInput = [0];
            ulong[] portOutput = new ulong[1];
            int portResult = ExecutePawnIo("ioctl_piix4_port_sel", portInput, portOutput);
            if (portResult != 0)
            {
                MemoryRgbDiagnostic = $"The PIIX4 primary SMBus port could not be selected: HRESULT 0x{unchecked((uint)portResult):X8}.";
                return;
            }

            int memoryAddress = ReadMemoryByte(0x27, 0);
            if (memoryAddress < 0)
            {
                MemoryRgbDiagnostic = "PawnIO is ready, but no HyperX RGB controller responded at SMBus address 0x27.";
                return;
            }

            activeMemorySlots = DetectActiveMemorySlots();
            MemoryRgbDiagnostic = activeMemorySlots == 0
                ? "PawnIO and the HyperX controller responded, but no active DIMM slots were detected."
                : $"HyperX memory RGB controller found on SMBus address 0x27; active slots: {activeMemorySlots}.";
        }
        catch (Exception exception)
        {
            MemoryRgbDiagnostic = $"PawnIO probe failed: {exception.Message}";
        }
    }

    private static string? FindPawnIoLibrary()
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "pawnio", "PawnIOLib.dll"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PawnIO", "PawnIOLib.dll")
        ];

        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? FindPawnIoModule()
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "pawnio", "SmbusPIIX4.bin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PawnIO", "SmbusPIIX4.bin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenRGB", "SmbusPIIX4.bin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "OpenRGB", "SmbusPIIX4.bin")
        ];

        return candidates.FirstOrDefault(File.Exists);
    }

    private byte DetectActiveMemorySlots()
    {
        byte slots = 0;

        for (int slotIndex = 0; slotIndex < 4; slotIndex++)
        {
            int spdAddress = 0x50 + SlotMap[slotIndex];
            if (ReadMemoryByte((byte)spdAddress, 6) >= 0)
            {
                slots |= (byte)(1 << slotIndex);
            }
        }

        return slots;
    }

    private int ReadMemoryByte(byte address, byte command)
    {
        ulong[] input = new ulong[9];
        ulong[] output = new ulong[5];

        input[0] = address;
        input[1] = 1;
        input[2] = command;
        input[3] = 2;

        int result = ExecutePawnIo("ioctl_smbus_xfer", input, output);
        return result == 0 ? (int)(output[0] & 0xFF) : -1;
    }

    private void WriteMemoryByte(byte register, byte value)
    {
        ulong[] input = new ulong[9];
        ulong[] output = new ulong[5];

        input[0] = 0x27;
        input[1] = 0;
        input[2] = register;
        input[3] = 2;
        input[4] = value;

        int result = ExecutePawnIo("ioctl_smbus_xfer", input, output);
        if (result != 0)
        {
            throw new IOException($"SMBus write to register 0x{register:X2} failed: 0x{unchecked((uint)result):X8}.");
        }
    }

    private int ExecutePawnIo(string operation, ulong[] input, ulong[] output)
    {
        if (pawnIoHandle == IntPtr.Zero || pawnIoExecute is null)
        {
            return unchecked((int)0x80004005);
        }

        int result = pawnIoExecute(
            pawnIoHandle,
            operation,
            input,
            (nuint)input.Length,
            output,
            (nuint)output.Length,
            out _);

        return result;
    }

    private static IntPtr FindDevice()
    {
        Native.HidD_GetHidGuid(out Guid hidGuid);

        uint interfaceCount = 0;
        int result = Native.CM_Get_Device_Interface_List_Size(
            ref interfaceCount,
            ref hidGuid,
            null,
            Native.CmGetDeviceInterfaceListPresent);

        if (result != Native.CrSuccess || interfaceCount == 0)
        {
            LastDiagnostic = $"HID interface enumeration returned {result}; count={interfaceCount}.";
            return Native.InvalidHandleValue;
        }

        char[] interfaceBuffer = new char[interfaceCount];
        result = Native.CM_Get_Device_Interface_List(
            ref hidGuid,
            null,
            interfaceBuffer,
            ref interfaceCount,
            Native.CmGetDeviceInterfaceListPresent);

        if (result != Native.CrSuccess)
        {
            LastDiagnostic = $"HID interface list returned {result}; count={interfaceCount}.";
            return Native.InvalidHandleValue;
        }

        foreach (string path in InterfaceBufferToStrings(interfaceBuffer))
        {
            IntPtr candidate = Native.CreateFile(
                path,
                Native.GenericWrite,
                Native.FileShareReadWrite,
                IntPtr.Zero,
                Native.OpenExisting,
                0,
                IntPtr.Zero);

            if (candidate == Native.InvalidHandleValue)
            {
                continue;
            }

            if (IsRequestedDevice(candidate))
            {
                LastDiagnostic = "Matching HID interface found.";
                return candidate;
            }

            Native.CloseHandle(candidate);
        }

        LastDiagnostic = $"No HID interface matched VID 048D/PID 5702 and usage FF89/CC. {CandidateDiagnostic}";
        return Native.InvalidHandleValue;
    }

    private static IEnumerable<string> InterfaceBufferToStrings(char[] buffer)
    {
        int start = 0;

        for (int index = 0; index < buffer.Length; index++)
        {
            if (buffer[index] != '\0')
            {
                continue;
            }

            if (index > start)
            {
                yield return new string(buffer, start, index - start);
            }

            start = index + 1;
            if (start >= buffer.Length || buffer[start] == '\0')
            {
                yield break;
            }
        }
    }

    private static bool IsRequestedDevice(IntPtr device)
    {
        var attributes = new Native.HiddAttributes
        {
            Size = (uint)Marshal.SizeOf<Native.HiddAttributes>()
        };

        if (!Native.HidD_GetAttributes(device, ref attributes)
            || attributes.VendorId != VendorId
            || attributes.ProductId != ProductId)
        {
            if (attributes.VendorId == VendorId)
            {
                CandidateDiagnostic = $"HID candidate did not match PID: 048D:{attributes.ProductId:X4}.";
            }
            return false;
        }

        if (!Native.HidD_GetPreparsedData(device, out IntPtr preparsedData))
        {
            CandidateDiagnostic = "HID candidate matched VID/PID but preparsed data was unavailable.";
            return false;
        }

        try
        {
            var capabilities = new Native.HidpCaps();
            int status = Native.HidP_GetCaps(preparsedData, ref capabilities);

            CandidateDiagnostic = $"HID candidate matched VID/PID; usage={capabilities.Usage:X4}, usagePage={capabilities.UsagePage:X4}, status={status}.";

            return status >= 0
                && capabilities.UsagePage == UsagePage
                && capabilities.Usage == Usage;
        }
        finally
        {
            Native.HidD_FreePreparsedData(preparsedData);
        }
    }

    private static class Native
    {
        public const int CrSuccess = 0;
        public const uint CmGetDeviceInterfaceListPresent = 0;
        public const uint GenericWrite = 0x40000000;
        public const uint FileShareReadWrite = 3;
        public const uint OpenExisting = 3;

        public static readonly IntPtr InvalidHandleValue = new(-1);

        [StructLayout(LayoutKind.Sequential)]
        public struct HiddAttributes
        {
            public uint Size;
            public ushort VendorId;
            public ushort ProductId;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HidpCaps
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
        public static extern int CM_Get_Device_Interface_List_Size(
            ref uint bufferSize,
            ref Guid interfaceClassGuid,
            string? deviceId,
            uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_ListW")]
        public static extern int CM_Get_Device_Interface_List(
            ref Guid interfaceClassGuid,
            string? deviceId,
            [Out] char[] buffer,
            ref uint bufferSize,
            uint flags);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern void HidD_GetHidGuid(out Guid hidGuid);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_GetAttributes(
            IntPtr device,
            ref HiddAttributes attributes);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_GetPreparsedData(
            IntPtr device,
            out IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_SetFeature(
            IntPtr device,
            byte[] report,
            uint reportLength);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern int HidP_GetCaps(
            IntPtr preparsedData,
            ref HidpCaps capabilities);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateFile(
            string fileName,
            uint desiredAccess,
            uint shareMode,
            IntPtr securityAttributes,
            uint creationDisposition,
            uint flagsAndAttributes,
            IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr handle);
    }
}
