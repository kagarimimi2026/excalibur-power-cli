using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace ExcaliburPowerCli
{
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct SmiPacket
    {
        public ushort a0;
        public ushort a1;
        public uint a2;
        public uint a3;
        public uint a4;
        public uint a5;
        public uint a6;
        public uint rev0;
        public uint rev1;
    }

    internal enum PowerProfile : uint
    {
        HighPerformance = 0,
        Gaming = 1,
        Office = 2
    }

    internal sealed class ProfileSpec
    {
        public PowerProfile Profile;
        public string CanonicalName;
        public string DisplayName;
        public uint EcMode;
        public Guid PlanGuid;
        public string[] Aliases;
    }

    internal static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

        [DllImport("kernel32.dll")]
        public static extern IntPtr LocalFree(IntPtr hMem);

        [DllImport("powrprof.dll")]
        public static extern uint PowerGetActiveScheme(IntPtr UserRootPowerKey, out IntPtr ActivePolicyGuid);

        [DllImport("powrprof.dll")]
        public static extern uint PowerSetActiveScheme(IntPtr UserRootPowerKey, ref Guid ActivePolicyGuid);

        [DllImport("powrprof.dll", CharSet = CharSet.Unicode)]
        public static extern uint PowerReadFriendlyName(
            IntPtr RootPowerKey,
            ref Guid SchemeGuid,
            IntPtr SubGroupOfPowerSettingGuid,
            IntPtr PowerSettingGuid,
            StringBuilder Buffer,
            ref uint BufferSize);
    }

    internal static class RwGmWmiDriver
    {
        private const string WmiNamespace = @"root\wmi";
        private const string WmiClass = "RW_GMWMI";
        private const int BufferSize = 32;

        private const ushort CmdGet = 0xFA00; // 64000
        private const ushort CmdSet = 0xFB00; // 64256

        private const ushort SubCmdHwInfo = 0x0200;     // 512
        private const ushort SubCmdBiosInfo = 0x0201;   // 513
        private const ushort SubCmdPowerMode = 0x0300;  // 768

        public const ushort MinBiosVersionSupported = 260;
        public const ushort MinBiosVersionPowerMode = 262;

        public static byte[] MarshalToBytes(SmiPacket pkt)
        {
            int size = Marshal.SizeOf(typeof(SmiPacket));
            if (size != BufferSize)
            {
                throw new InvalidOperationException("Unexpected SmiPacket size: " + size);
            }

            byte[] bytes = new byte[BufferSize];
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(pkt, ptr, false);
                Marshal.Copy(ptr, bytes, 0, size);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
            return bytes;
        }

        public static SmiPacket BytesToMarshal(byte[] bytes)
        {
            if (bytes == null || bytes.Length != BufferSize)
            {
                throw new InvalidOperationException("Invalid RW_GMWMI BufferBytes length.");
            }

            int size = Marshal.SizeOf(typeof(SmiPacket));
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.Copy(bytes, 0, ptr, size);
                return (SmiPacket)Marshal.PtrToStructure(ptr, typeof(SmiPacket));
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        private static byte[] ReadBuffer()
        {
            ManagementScope scope = new ManagementScope(WmiNamespace);
            SelectQuery query = new SelectQuery(WmiClass);
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, query))
            using (ManagementObjectCollection results = searcher.Get())
            {
                foreach (ManagementObject mo in results)
                {
                    using (mo)
                    {
                        byte[] data = mo["BufferBytes"] as byte[];
                        if (data == null || data.Length != BufferSize)
                        {
                            throw new InvalidOperationException("RW_GMWMI returned invalid BufferBytes.");
                        }
                        byte[] copy = new byte[BufferSize];
                        Buffer.BlockCopy(data, 0, copy, 0, BufferSize);
                        return copy;
                    }
                }
            }
            throw new InvalidOperationException("WMI class root\\wmi:RW_GMWMI instance not found.");
        }

        private static void WriteBuffer(byte[] data)
        {
            if (data == null || data.Length != BufferSize)
            {
                throw new ArgumentException("BufferBytes must be 32 bytes.");
            }

            ManagementScope scope = new ManagementScope(WmiNamespace);
            SelectQuery query = new SelectQuery(WmiClass);
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, query))
            using (ManagementObjectCollection results = searcher.Get())
            {
                foreach (ManagementObject mo in results)
                {
                    using (mo)
                    {
                        mo.SetPropertyValue("BufferBytes", data);
                        mo.Put();
                        return;
                    }
                }
            }
            throw new InvalidOperationException("WMI class root\\wmi:RW_GMWMI instance not found.");
        }

        public static SmiPacket PerformSmi(SmiPacket request)
        {
            byte[] inBytes = MarshalToBytes(request);
            WriteBuffer(inBytes);
            byte[] outBytes = ReadBuffer();
            return BytesToMarshal(outBytes);
        }

        public static void QueryBiosInfo(out ushort biosVersion, out uint modelSkuId)
        {
            SmiPacket req = new SmiPacket();
            req.a0 = CmdGet;
            req.a1 = SubCmdBiosInfo;

            SmiPacket res = PerformSmi(req);
            biosVersion = res.a0;
            modelSkuId = res.a2;
        }

        public static void QueryHardwareInfo(
            out byte cpuTempC,
            out byte gpuTempC,
            out ushort cpuFanRpm,
            out ushort gpuFanRpm,
            out byte kbBrightness)
        {
            SmiPacket req = new SmiPacket();
            req.a0 = CmdGet;
            req.a1 = SubCmdHwInfo;

            SmiPacket res = PerformSmi(req);
            cpuTempC = (byte)(res.a2 & 0xFF);
            gpuTempC = (byte)(res.a3 & 0xFF);
            cpuFanRpm = (ushort)(res.a4 & 0xFFFF);
            gpuFanRpm = (ushort)(res.a5 & 0xFFFF);
            byte alpha = (byte)(res.a6 & 0xFF);
            if (alpha == 3)
            {
                alpha = 2;
            }
            kbBrightness = alpha;
        }

        public static void SetPowerMode(uint mode, out ushort biosVersion, out uint modelSkuId)
        {
            if (mode > 2)
            {
                throw new ArgumentOutOfRangeException("mode", "Mode must be 0, 1, or 2.");
            }

            QueryBiosInfo(out biosVersion, out modelSkuId);
            if (biosVersion < MinBiosVersionSupported)
            {
                throw new NotSupportedException(
                    string.Format("BIOS version {0} is below minimum supported version {1}.", biosVersion, MinBiosVersionSupported));
            }
            if (biosVersion < MinBiosVersionPowerMode)
            {
                throw new NotSupportedException(
                    string.Format("BIOS version {0} does not support EC power mode switching (requires >= {1}).", biosVersion, MinBiosVersionPowerMode));
            }

            SmiPacket req = new SmiPacket();
            req.a0 = CmdSet;
            req.a1 = SubCmdPowerMode;
            req.a2 = mode;
            PerformSmi(req);
        }
    }

    internal static class WindowsPowerHelper
    {
        private const uint ErrorSuccess = 0;
        private const uint ErrorMoreData = 234;
        private const string RegSubKey = @"SOFTWARE\CASPER EXCALIBUR\ControlCenter";
        private const string RegModeValue = "ModeBeforeDC";

        public static bool IsOnAcPower(out string statusText)
        {
            NativeMethods.SYSTEM_POWER_STATUS sps;
            if (!NativeMethods.GetSystemPowerStatus(out sps))
            {
                statusText = "unknown";
                return true;
            }
            if (sps.ACLineStatus == 0)
            {
                statusText = "battery";
                return false;
            }
            if (sps.ACLineStatus == 1)
            {
                statusText = "ac";
                return true;
            }
            statusText = "unknown";
            return true;
        }

        public static bool TryGetActiveScheme(out Guid guid, out string friendlyName)
        {
            guid = Guid.Empty;
            friendlyName = null;

            IntPtr ptr;
            uint err = NativeMethods.PowerGetActiveScheme(IntPtr.Zero, out ptr);
            if (err != ErrorSuccess || ptr == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                guid = (Guid)Marshal.PtrToStructure(ptr, typeof(Guid));
            }
            finally
            {
                NativeMethods.LocalFree(ptr);
            }

            friendlyName = ReadFriendlyName(guid);
            return true;
        }

        public static string ReadFriendlyName(Guid schemeGuid)
        {
            uint size = 0;
            StringBuilder sb = new StringBuilder();
            uint err = NativeMethods.PowerReadFriendlyName(IntPtr.Zero, ref schemeGuid, IntPtr.Zero, IntPtr.Zero, sb, ref size);
            if (err == ErrorMoreData && size > 0)
            {
                sb.EnsureCapacity((int)size);
                err = NativeMethods.PowerReadFriendlyName(IntPtr.Zero, ref schemeGuid, IntPtr.Zero, IntPtr.Zero, sb, ref size);
            }
            if (err == ErrorSuccess)
            {
                return sb.ToString();
            }
            return null;
        }

        public static bool SchemeExists(Guid schemeGuid)
        {
            return ReadFriendlyName(schemeGuid) != null;
        }

        public static bool TrySetActiveScheme(Guid schemeGuid, out uint win32Error)
        {
            win32Error = NativeMethods.PowerSetActiveScheme(IntPtr.Zero, ref schemeGuid);
            return win32Error == ErrorSuccess;
        }

        public static bool TryReadModeBeforeDc(out uint mode)
        {
            mode = 0;
            try
            {
                using (RegistryKey hklm32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                using (RegistryKey key = hklm32.OpenSubKey(RegSubKey, false))
                {
                    if (key == null)
                    {
                        return false;
                    }
                    object val = key.GetValue(RegModeValue);
                    if (val == null)
                    {
                        return false;
                    }
                    mode = Convert.ToUInt32(val);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool TryWriteModeBeforeDc(uint mode, out string error)
        {
            error = null;
            try
            {
                using (RegistryKey hklm32 = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                using (RegistryKey key = hklm32.CreateSubKey(RegSubKey))
                {
                    if (key == null)
                    {
                        error = "Could not open registry key.";
                        return false;
                    }
                    key.SetValue(RegModeValue, mode, RegistryValueKind.DWord);
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }

    internal static class Program
    {
        private static readonly ProfileSpec[] Profiles = new ProfileSpec[]
        {
            new ProfileSpec
            {
                Profile = PowerProfile.HighPerformance,
                CanonicalName = "high",
                DisplayName = "High Performance",
                EcMode = 0,
                PlanGuid = new Guid("a9932169-f1fb-4dff-9034-fe1c4ca1886e"),
                Aliases = new string[] { "high", "highperformance", "high-performance", "performance", "perf", "turbo", "0" }
            },
            new ProfileSpec
            {
                Profile = PowerProfile.Gaming,
                CanonicalName = "gaming",
                DisplayName = "Gaming",
                EcMode = 1,
                PlanGuid = new Guid("653fbb7f-248b-41d0-aa49-03fabbfd5e8e"),
                Aliases = new string[] { "gaming", "game", "1" }
            },
            new ProfileSpec
            {
                Profile = PowerProfile.Office,
                CanonicalName = "office",
                DisplayName = "Office",
                EcMode = 2,
                PlanGuid = new Guid("5da85d85-eb0c-4710-a805-6da8bbcf1f02"),
                Aliases = new string[] { "office", "audio", "powersaving", "power-saving", "saving", "eco", "silent", "2" }
            }
        };

        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                PrintHelp();
                return 2;
            }

            bool ecOnly = false;
            bool noReg = false;
            bool quiet = false;
            bool json = false;
            List<string> positional = new List<string>();

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                string lower = arg.ToLowerInvariant();
                if (lower == "-h" || lower == "--help" || lower == "/?" || lower == "/h" || lower == "help")
                {
                    PrintHelp();
                    return 0;
                }
                else if (lower == "--ec-only" || lower == "/ec-only")
                {
                    ecOnly = true;
                }
                else if (lower == "--no-reg" || lower == "/no-reg")
                {
                    noReg = true;
                }
                else if (lower == "-q" || lower == "--quiet" || lower == "/q")
                {
                    quiet = true;
                }
                else if (lower == "--json" || lower == "/json")
                {
                    json = true;
                }
                else if (arg.StartsWith("-") || arg.StartsWith("/"))
                {
                    Console.Error.WriteLine("Unknown option: " + arg);
                    return 2;
                }
                else
                {
                    positional.Add(arg);
                }
            }

            if (positional.Count == 0)
            {
                PrintHelp();
                return 2;
            }

            string cmd = positional[0].ToLowerInvariant();

            if (cmd == "list")
            {
                return HandleList(json);
            }
            if (cmd == "status")
            {
                return HandleStatus(json);
            }
            if (cmd == "info" || cmd == "sensors")
            {
                return HandleInfo(json);
            }
            if (cmd == "set")
            {
                if (positional.Count < 2)
                {
                    Console.Error.WriteLine("Missing profile name. Expected: office, gaming, or high.");
                    return 2;
                }
                return HandleSet(positional[1], ecOnly, noReg, quiet, json);
            }

            ProfileSpec direct = ResolveProfile(cmd);
            if (direct != null && positional.Count == 1)
            {
                return HandleSet(cmd, ecOnly, noReg, quiet, json);
            }

            Console.Error.WriteLine("Unknown command or profile: " + positional[0]);
            Console.Error.WriteLine("Run with --help for usage.");
            return 2;
        }

        private static ProfileSpec ResolveProfile(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return null;
            }
            string key = input.Trim().ToLowerInvariant();
            for (int i = 0; i < Profiles.Length; i++)
            {
                string[] aliases = Profiles[i].Aliases;
                for (int j = 0; j < aliases.Length; j++)
                {
                    if (aliases[j] == key)
                    {
                        return Profiles[i];
                    }
                }
            }
            return null;
        }

        private static ProfileSpec FindByGuid(Guid guid)
        {
            for (int i = 0; i < Profiles.Length; i++)
            {
                if (Profiles[i].PlanGuid == guid)
                {
                    return Profiles[i];
                }
            }
            return null;
        }

        private static ProfileSpec FindByEcMode(uint mode)
        {
            for (int i = 0; i < Profiles.Length; i++)
            {
                if (Profiles[i].EcMode == mode)
                {
                    return Profiles[i];
                }
            }
            return null;
        }

        private static int HandleList(bool json)
        {
            if (json)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("[");
                for (int i = 0; i < Profiles.Length; i++)
                {
                    if (i > 0) sb.Append(",");
                    ProfileSpec p = Profiles[i];
                    sb.AppendFormat(
                        "{{\"name\":\"{0}\",\"displayName\":\"{1}\",\"ecMode\":{2},\"powerPlanGuid\":\"{3}\"}}",
                        JsonEscape(p.CanonicalName),
                        JsonEscape(p.DisplayName),
                        p.EcMode,
                        p.PlanGuid.ToString("D"));
                }
                sb.Append("]");
                Console.WriteLine(sb.ToString());
                return 0;
            }

            Console.WriteLine("Available EC Power Profiles:");
            for (int i = 0; i < Profiles.Length; i++)
            {
                ProfileSpec p = Profiles[i];
                Console.WriteLine(
                    "  {0,-8} (EC mode {1})  {2,-18}  Plan GUID: {3}",
                    p.CanonicalName,
                    p.EcMode,
                    p.DisplayName,
                    p.PlanGuid.ToString("D"));
            }
            return 0;
        }

        private static int HandleStatus(bool json)
        {
            string powerSource;
            bool onAc = WindowsPowerHelper.IsOnAcPower(out powerSource);

            Guid activeGuid;
            string activeName;
            bool hasActive = WindowsPowerHelper.TryGetActiveScheme(out activeGuid, out activeName);
            ProfileSpec matchedPlan = hasActive ? FindByGuid(activeGuid) : null;

            uint regMode;
            bool hasReg = WindowsPowerHelper.TryReadModeBeforeDc(out regMode);
            ProfileSpec regProfile = hasReg ? FindByEcMode(regMode) : null;

            if (json)
            {
                Console.WriteLine(
                    "{{\"powerSource\":\"{0}\",\"activePowerPlanGuid\":{1},\"activePowerPlanName\":{2},\"matchedProfile\":{3},\"registryModeBeforeDC\":{4},\"registryProfile\":{5}}}",
                    JsonEscape(powerSource),
                    hasActive ? "\"" + activeGuid.ToString("D") + "\"" : "null",
                    activeName != null ? "\"" + JsonEscape(activeName) + "\"" : "null",
                    matchedPlan != null ? "\"" + JsonEscape(matchedPlan.CanonicalName) + "\"" : "null",
                    hasReg ? regMode.ToString() : "null",
                    regProfile != null ? "\"" + JsonEscape(regProfile.CanonicalName) + "\"" : "null");
                return 0;
            }

            Console.WriteLine("Power Source       : " + (onAc ? "AC" : (powerSource == "battery" ? "Battery (DC)" : "Unknown")));
            if (hasActive)
            {
                Console.WriteLine("Active Power Plan  : {0} ({1})", activeName ?? "Unknown", activeGuid.ToString("D"));
                Console.WriteLine("Matched Profile    : " + (matchedPlan != null ? matchedPlan.CanonicalName + " (EC mode " + matchedPlan.EcMode + ")" : "custom/other"));
            }
            else
            {
                Console.WriteLine("Active Power Plan  : unavailable");
            }

            if (hasReg)
            {
                Console.WriteLine("Registry Preference: {0} (ModeBeforeDC={1})", regProfile != null ? regProfile.CanonicalName : "unknown", regMode);
            }
            else
            {
                Console.WriteLine("Registry Preference: not set");
            }
            return 0;
        }

        private static int HandleInfo(bool json)
        {
            try
            {
                ushort biosVer;
                uint modelSku;
                RwGmWmiDriver.QueryBiosInfo(out biosVer, out modelSku);

                byte cpuTemp, gpuTemp, kbBrightness;
                ushort cpuFanRpm, gpuFanRpm;
                RwGmWmiDriver.QueryHardwareInfo(out cpuTemp, out gpuTemp, out cpuFanRpm, out gpuFanRpm, out kbBrightness);

                if (json)
                {
                    Console.WriteLine(
                        "{{\"biosVersion\":{0},\"newPowerModeSupported\":{1},\"modelSkuId\":{2},\"cpuTempC\":{3},\"gpuTempC\":{4},\"cpuFanRpm\":{5},\"gpuFanRpm\":{6},\"keyboardBrightness\":{7}}}",
                        biosVer,
                        biosVer >= RwGmWmiDriver.MinBiosVersionPowerMode ? "true" : "false",
                        modelSku,
                        cpuTemp,
                        gpuTemp,
                        cpuFanRpm,
                        gpuFanRpm,
                        kbBrightness);
                    return 0;
                }

                Console.WriteLine("BIOS Version       : {0} (NewPowerMode: {1})", biosVer, biosVer >= RwGmWmiDriver.MinBiosVersionPowerMode ? "supported" : "unsupported");
                Console.WriteLine("Model SKU ID       : {0}", modelSku);
                Console.WriteLine("CPU Temperature    : {0} C", cpuTemp);
                Console.WriteLine("GPU Temperature    : {0} C", gpuTemp);
                Console.WriteLine("CPU Fan Speed      : {0} RPM", cpuFanRpm);
                Console.WriteLine("GPU Fan Speed      : {0} RPM", gpuFanRpm);
                Console.WriteLine("Keyboard Backlight : {0}", kbBrightness);
                return 0;
            }
            catch (Exception ex)
            {
                return HandleDriverError(ex, json);
            }
        }

        private static int HandleSet(string profileArg, bool ecOnly, bool noReg, bool quiet, bool json)
        {
            ProfileSpec spec = ResolveProfile(profileArg);
            if (spec == null)
            {
                Console.Error.WriteLine("Unknown profile: " + profileArg + ". Valid profiles: office, gaming, high (or 2, 1, 0).");
                return 2;
            }

            ushort biosVer;
            uint modelSku;
            try
            {
                RwGmWmiDriver.SetPowerMode(spec.EcMode, out biosVer, out modelSku);
            }
            catch (Exception ex)
            {
                return HandleDriverError(ex, json);
            }

            bool planSynced = false;
            string planNote = "skipped";
            if (!ecOnly)
            {
                if (WindowsPowerHelper.SchemeExists(spec.PlanGuid))
                {
                    uint winErr;
                    if (WindowsPowerHelper.TrySetActiveScheme(spec.PlanGuid, out winErr))
                    {
                        planSynced = true;
                        planNote = "synced";
                    }
                    else
                    {
                        planNote = "failed (win32=" + winErr + ")";
                    }
                }
                else
                {
                    planNote = "scheme not installed";
                }
            }

            bool regSynced = false;
            string regNote = "skipped";
            if (!ecOnly && !noReg)
            {
                string powerSource;
                bool onAc = WindowsPowerHelper.IsOnAcPower(out powerSource);
                if (spec.Profile == PowerProfile.Office && !onAc)
                {
                    regNote = "preserved (on battery)";
                }
                else
                {
                    string regErr;
                    if (WindowsPowerHelper.TryWriteModeBeforeDc(spec.EcMode, out regErr))
                    {
                        regSynced = true;
                        regNote = "updated";
                    }
                    else
                    {
                        regNote = "not updated (" + regErr + ")";
                    }
                }
            }

            if (json)
            {
                Console.WriteLine(
                    "{{\"ok\":true,\"profile\":\"{0}\",\"displayName\":\"{1}\",\"ecMode\":{2},\"biosVersion\":{3},\"modelSkuId\":{4},\"powerPlanSynced\":{5},\"powerPlanStatus\":\"{6}\",\"registrySynced\":{7},\"registryStatus\":\"{8}\"}}",
                    JsonEscape(spec.CanonicalName),
                    JsonEscape(spec.DisplayName),
                    spec.EcMode,
                    biosVer,
                    modelSku,
                    planSynced ? "true" : "false",
                    JsonEscape(planNote),
                    regSynced ? "true" : "false",
                    JsonEscape(regNote));
                return 0;
            }

            if (!quiet)
            {
                Console.WriteLine(
                    "EC power profile set to {0} (mode {1}, BIOS {2}, SKU {3}; power plan: {4}; registry: {5}).",
                    spec.DisplayName,
                    spec.EcMode,
                    biosVer,
                    modelSku,
                    planNote,
                    regNote);
            }
            return 0;
        }

        private static int HandleDriverError(Exception ex, bool json)
        {
            string message = ex.Message;
            string hint = null;

            ManagementException mex = ex as ManagementException;
            if (mex != null)
            {
                if (mex.ErrorCode == ManagementStatus.AccessDenied)
                {
                    hint = "Access denied to root\\wmi:RW_GMWMI. Run from an elevated (Administrator) cmd prompt.";
                }
                else if (mex.ErrorCode == ManagementStatus.InvalidClass || mex.ErrorCode == ManagementStatus.NotFound)
                {
                    hint = "WMI class root\\wmi:RW_GMWMI not found. Ensure the Excalibur ACPI-WMI driver is installed.";
                }
            }
            else if (ex is UnauthorizedAccessException)
            {
                hint = "Access denied. Run from an elevated (Administrator) cmd prompt.";
            }

            if (json)
            {
                Console.Error.WriteLine(
                    "{{\"ok\":false,\"error\":\"{0}\",\"hint\":{1}}}",
                    JsonEscape(message),
                    hint != null ? "\"" + JsonEscape(hint) + "\"" : "null");
            }
            else
            {
                Console.Error.WriteLine("Error: " + message);
                if (hint != null)
                {
                    Console.Error.WriteLine("Hint : " + hint);
                }
            }
            return 1;
        }

        private static string JsonEscape(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
        }

        private static void PrintHelp()
        {
            Console.WriteLine("Excalibur Power CLI - Casper Excalibur G770 EC Power Profile Tool");
            Console.WriteLine();
            Console.WriteLine("Usage:");
            Console.WriteLine("  excalibur-power set <profile> [options]");
            Console.WriteLine("  excalibur-power <profile> [options]");
            Console.WriteLine("  excalibur-power status [--json]");
            Console.WriteLine("  excalibur-power info [--json]");
            Console.WriteLine("  excalibur-power list [--json]");
            Console.WriteLine();
            Console.WriteLine("Profiles:");
            Console.WriteLine("  high     High Performance  (EC mode 0, aliases: performance, perf, turbo, 0)");
            Console.WriteLine("  gaming   Gaming            (EC mode 1, aliases: game, 1)");
            Console.WriteLine("  office   Office            (EC mode 2, aliases: audio, powersaving, eco, 2)");
            Console.WriteLine();
            Console.WriteLine("Options:");
            Console.WriteLine("  --ec-only   Send only the EC power mode command to the ACPI-WMI driver");
            Console.WriteLine("              (do not switch Windows power plan or update registry)");
            Console.WriteLine("  --no-reg    Do not update Control Center ModeBeforeDC registry value");
            Console.WriteLine("  -q, --quiet Suppress stdout on success");
            Console.WriteLine("  --json      Output machine-readable JSON");
            Console.WriteLine("  -h, --help  Show this help");
            Console.WriteLine();
            Console.WriteLine("Exit codes:");
            Console.WriteLine("  0  Success");
            Console.WriteLine("  1  Driver / WMI / runtime error");
            Console.WriteLine("  2  Invalid arguments");
        }
    }
}
