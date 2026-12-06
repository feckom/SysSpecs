using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using Microsoft.Win32;
using System.Security.Principal;
using System.Threading.Tasks;
using LibreHardwareMonitor.Hardware;

namespace SysSpecs
{
    /// <summary>Collects hardware information through WMI. Sections are scanned in parallel.</summary>
    public static class HardwareInfo
    {
        const double GiB = 1073741824.0;
        const double MiB = 1048576.0;

        static readonly Lazy<bool> _isAdmin = new Lazy<bool>(() =>
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        });

        public static bool IsAdmin() => _isAdmin.Value;

        /// <summary>Stable machine identity used to decide whether the cache is still valid.</summary>
        public static string Fingerprint()
        {
            foreach (var o in Query("SELECT UUID FROM Win32_ComputerSystemProduct"))
                return Str(o, "UUID");
            return Environment.MachineName;
        }

        // ---------- WMI helpers ----------

        static List<Dictionary<string, object>> Query(string wql, string scope = @"root\cimv2")
        {
            var list = new List<Dictionary<string, object>>();
            try
            {
                using (var s = new ManagementObjectSearcher(scope, wql, new EnumerationOptions { DirectRead = true, ReturnImmediately = false }))
                using (var results = s.Get())
                {
                    foreach (ManagementBaseObject m in results)
                    {
                        try
                        {
                            var row = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                            foreach (PropertyData prop in m.Properties)
                                row[prop.Name] = prop.Value;
                            list.Add(row);
                        }
                        finally
                        {
                            m.Dispose();
                        }
                    }
                }
            }
            catch { }
            return list;
        }

        static object Val(Dictionary<string, object> o, string p) => o != null && o.TryGetValue(p, out var v) ? v : null;

        static string Str(Dictionary<string, object> o, string p)
        {
            try { return (Val(o, p)?.ToString() ?? "").Trim(); } catch { return ""; }
        }

        static string StrArr(Dictionary<string, object> o, string p)
        {
            try
            {
                if (Val(o, p) is string[] arr) return string.Join(", ", arr.Where(a => !string.IsNullOrWhiteSpace(a)));
                return Str(o, p);
            }
            catch { return ""; }
        }

        static double Num(Dictionary<string, object> o, string p)
        {
            try { var v = Val(o, p); return v == null ? 0 : Convert.ToDouble(v); } catch { return 0; }
        }

        static bool Bool(Dictionary<string, object> o, string p)
        {
            try { var v = Val(o, p); return v != null && Convert.ToBoolean(v); } catch { return false; }
        }

        static DateTime? WmiDate(Dictionary<string, object> o, string p)
        {
            try { var v = Val(o, p); return v == null ? (DateTime?)null : ManagementDateTimeConverter.ToDateTime(v.ToString()); }
            catch { return null; }
        }

        static string Join(params string[] parts) => string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

        static string Size(double bytes)
        {
            if (bytes >= GiB) return (bytes / GiB).ToString("0.0") + " GB";
            return (bytes / MiB).ToString("0") + " MB";
        }

        static Item Line(string text, bool summary = false) => new Item { Text = text, InSummary = summary };

        /// <summary>Indented detail line (sub-item of the previous line).</summary>
        static Item Sub(string text) => new Item { Text = "      " + text };

        // ---------- temperatures ----------

        /// <summary>Fills temperature values into the items.</summary>
        public static void ApplyTemperatures(List<Section> sections, Dictionary<string, double> values)
        {
            foreach (var sec in sections)
                foreach (var it in sec.Items)
                {
                    if (string.IsNullOrEmpty(it.TempKey)) continue;
                    if (it.TempKey.StartsWith("note:")) it.Hidden = true;
                    else it.Temp = values.TryGetValue(it.TempKey, out var t) ? t : (double?)null;
                }
        }

        // ---------- collection ----------

        /// <summary>Scans all sections in parallel. Each section is independent, so this is the main speed-up.</summary>
        public static List<Section> Collect()
        {
            Func<Section>[] scanners =
            {
                OsSection, CpuSection, RamSection, MotherboardSection, GraphicsSection,
                StorageSection, OpticalSection, AudioSection, PeripheralsSection, NetworkSection,
            };
            var results = new Section[scanners.Length];
            Parallel.For(0, scanners.Length, i => results[i] = scanners[i]());
            return results.ToList();
        }

        static Section OsSection()
        {
            var os = new Section { Key = "os", Title = "Operating System" };
            string ubr = "", displayVer = "", editionId = "", productName = "";
            try
            {
                using (var cv = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (cv != null)
                    {
                        ubr = cv.GetValue("UBR")?.ToString() ?? "";
                        displayVer = cv.GetValue("DisplayVersion")?.ToString() ?? "";
                        editionId = cv.GetValue("EditionID")?.ToString() ?? "";
                        productName = cv.GetValue("ProductName")?.ToString() ?? "";
                    }
                }
            }
            catch { }

            foreach (var o in Query("SELECT Caption,Version,BuildNumber,OSArchitecture,InstallDate,LastBootUpTime,SerialNumber,RegisteredUser,OSLanguage,CodeSet,CountryCode,WindowsDirectory,SystemDrive,TotalVisibleMemorySize,FreePhysicalMemory FROM Win32_OperatingSystem"))
            {
                os.Items.Add(Line(Join(Str(o, "Caption"), Str(o, "OSArchitecture")), true));
                string build = Str(o, "BuildNumber") + (string.IsNullOrEmpty(ubr) ? "" : "." + ubr);
                string feat = string.IsNullOrEmpty(displayVer) ? "" : "   Feature update: " + displayVer;
                os.Items.Add(Line("Version " + Str(o, "Version") + "   Build " + build + feat));
                os.Items.Add(Line("Edition: " + editionId + "   Product name: " + productName));
                os.Items.Add(Line("Language code: " + Str(o, "OSLanguage") + "   Code page: " + Str(o, "CodeSet") + "   Country code: " + Str(o, "CountryCode")));
                os.Items.Add(Line("Windows folder: " + Str(o, "WindowsDirectory") + "   System drive: " + Str(o, "SystemDrive")));
                var installed = WmiDate(o, "InstallDate");
                if (installed.HasValue) os.Items.Add(Line("Installed: " + installed.Value.ToString("yyyy-MM-dd HH:mm")));
                var boot = WmiDate(o, "LastBootUpTime");
                if (boot.HasValue)
                {
                    var up = DateTime.Now - boot.Value;
                    os.Items.Add(Line("Last boot: " + boot.Value.ToString("yyyy-MM-dd HH:mm") + "   Uptime: " + (int)up.TotalDays + "d " + up.Hours + "h " + up.Minutes + "m"));
                }
                os.Items.Add(Line("Registered user: " + Str(o, "RegisteredUser")));
                os.Items.Add(Line("Product ID: " + Str(o, "SerialNumber")));
            }
            foreach (var cs in Query("SELECT Name,Domain,PartOfDomain,UserName,BootupState,DaylightInEffect,CurrentTimeZone FROM Win32_ComputerSystem"))
            {
                os.Items.Add(Line("Computer name: " + Str(cs, "Name")));
                os.Items.Add(Line((Bool(cs, "PartOfDomain") ? "Domain: " : "Workgroup: ") + Str(cs, "Domain")));
                os.Items.Add(Line("Logged in: " + Str(cs, "UserName")));
                os.Items.Add(Line("Time zone offset: " + Num(cs, "CurrentTimeZone") / 60 + " h   Daylight saving: " + (Bool(cs, "DaylightInEffect") ? "yes" : "no")));
            }
            os.Items.Add(Line("Process architecture: " + (Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit") + "   Logical drives: " + Environment.GetLogicalDrives().Length));
            return os;
        }

        static Section CpuSection()
        {
            var cpu = new Section { Key = "cpu", Title = "CPU" };
            foreach (var p in Query("SELECT Name,Manufacturer,MaxClockSpeed,CurrentClockSpeed,NumberOfCores,NumberOfLogicalProcessors,L2CacheSize,L3CacheSize,L2CacheSpeed,SocketDesignation,Architecture,Family,Stepping,VirtualizationFirmwareEnabled,VMMonitorModeExtensions,Revision,LoadPercentage,AddressWidth,DataWidth,ProcessorType,Status,CurrentVoltage,PowerManagementSupported,ProcessorId FROM Win32_Processor"))
            {
                string name = Str(p, "Name");
                double maxClock = Num(p, "MaxClockSpeed");
                if (!name.Contains("@") && maxClock > 0) name += " @ " + (maxClock / 1000.0).ToString("0.00") + "GHz";
                cpu.Items.Add(new Item { Text = name, TempKey = "cpu", InSummary = true });
                cpu.Items.Add(Line("Manufacturer: " + Str(p, "Manufacturer") + "   Socket: " + Str(p, "SocketDesignation")));
                cpu.Items.Add(Line("Architecture: " + ArchName(Num(p, "Architecture")) + "   Address width: " + Num(p, "AddressWidth") + "-bit   Data width: " + Num(p, "DataWidth") + "-bit"));
                cpu.Items.Add(Line("Family " + Num(p, "Family") + "   Model/stepping: " + Str(p, "Stepping") + "   Revision: " + Str(p, "Revision")));
                cpu.Items.Add(Line(Num(p, "NumberOfCores") + " cores, " + Num(p, "NumberOfLogicalProcessors") + " threads"));
                cpu.Items.Add(Line("Clock: " + Num(p, "CurrentClockSpeed") + " MHz now, " + Num(p, "MaxClockSpeed") + " MHz max   Load: " + Num(p, "LoadPercentage") + "%"));
                cpu.Items.Add(Line("Cache: L2 " + (Num(p, "L2CacheSize") / 1024.0).ToString("0.#") + " MB, L3 " + (Num(p, "L3CacheSize") / 1024.0).ToString("0.#") + " MB   (L2 speed " + Num(p, "L2CacheSpeed") + " MHz)"));
                cpu.Items.Add(Line("Virtualization in firmware: " + (Bool(p, "VirtualizationFirmwareEnabled") ? "Enabled" : "Disabled") + "   VM monitor extensions: " + (Bool(p, "VMMonitorModeExtensions") ? "Yes" : "No")));
                cpu.Items.Add(Line("Power management: " + (Bool(p, "PowerManagementSupported") ? "supported" : "not supported") + "   Voltage: " + (Num(p, "CurrentVoltage") / 10.0).ToString("0.0") + " V   Status: " + Str(p, "Status")));
                cpu.Items.Add(Line("Processor ID: " + Str(p, "ProcessorId")));
                break;
            }
            foreach (var c in Query("SELECT Level,InstalledSize,MaxCacheSize,Associativity,CacheType,WritePolicy FROM Win32_CacheMemory"))
            {
                int lvl = (int)Num(c, "Level") - 2; // WMI: 3 = L1, 4 = L2, 5 = L3
                cpu.Items.Add(Sub("L" + lvl + " cache: " + Num(c, "InstalledSize") + " KB installed, " + Num(c, "MaxCacheSize") + " KB max, associativity " + Num(c, "Associativity")));
            }
            return cpu;
        }

        static Section RamSection()
        {
            var ram = new Section { Key = "ram", Title = "RAM" };
            var modules = Query("SELECT Capacity,ConfiguredClockSpeed,Speed,SMBIOSMemoryType,DeviceLocator,BankLabel,Manufacturer,PartNumber,SerialNumber,FormFactor,ConfiguredVoltage,MinVoltage,MaxVoltage,DataWidth,TotalWidth,TypeDetail,Tag FROM Win32_PhysicalMemory");
            double totalGb = modules.Sum(m => Num(m, "Capacity")) / GiB;
            int memType = modules.Count > 0 ? (int)Num(modules[0], "SMBIOSMemoryType") : 0;
            string type = MemoryTypeName(memType);
            int speed = modules.Count > 0 ? (int)Num(modules[0], "ConfiguredClockSpeed") : 0;
            if (speed == 0 && modules.Count > 0) speed = (int)Num(modules[0], "Speed");
            // DDR transfer rate (MT/s) is shown as the real clock (half), like Speccy does.
            if (speed > 0 && memType >= 21) speed /= 2;
            string channel = modules.Count >= 2 ? "Dual-Channel" : "Single-Channel";
            ram.Items.Add(Line(totalGb.ToString("0.0") + "GB " + channel + " " + type + (speed > 0 ? " @ " + speed + "MHz" : ""), true));

            foreach (var os in Query("SELECT TotalVisibleMemorySize,FreePhysicalMemory FROM Win32_OperatingSystem"))
            {
                double total = Num(os, "TotalVisibleMemorySize") * 1024, free = Num(os, "FreePhysicalMemory") * 1024;
                string pct = total > 0 ? " (" + ((total - free) / total * 100).ToString("0") + "%)" : "";
                ram.Items.Add(Line("Usable: " + Size(total) + "   In use: " + Size(total - free) + pct + "   Free: " + Size(free)));
            }
            foreach (var arr in Query("SELECT MaxCapacity,MemoryDevices,Use FROM Win32_PhysicalMemoryArray"))
                ram.Items.Add(Line("Maximum supported: " + (Num(arr, "MaxCapacity") / 1048576.0).ToString("0") + " GB in " + Num(arr, "MemoryDevices") + " slots"));
            ram.Items.Add(Line("Modules installed: " + modules.Count + " (" + type + ")"));

            foreach (var m in modules)
            {
                ram.Items.Add(Line(Str(m, "DeviceLocator") + " " + Str(m, "BankLabel") + ": " + (Num(m, "Capacity") / GiB).ToString("0") + " GB " + Str(m, "Manufacturer")));
                ram.Items.Add(Sub("Part number: " + Str(m, "PartNumber") + "   Serial: " + Str(m, "SerialNumber")));
                ram.Items.Add(Sub("Speed: " + Num(m, "ConfiguredClockSpeed") + " MT/s configured, " + Num(m, "Speed") + " MT/s rated"));
                double vCfg = Num(m, "ConfiguredVoltage"), vMin = Num(m, "MinVoltage"), vMax = Num(m, "MaxVoltage");
                string voltStr = vCfg > 0
                    ? "Voltage: " + (vCfg / 1000.0).ToString("0.00") + " V" + (vMin > 0 || vMax > 0 ? " (min " + (vMin / 1000.0).ToString("0.00") + ", max " + (vMax / 1000.0).ToString("0.00") + ")" : "") + "   "
                    : "";
                ram.Items.Add(Sub(voltStr + "Data width: " + Num(m, "DataWidth") + " bit"));
            }
            return ram;
        }

        static Section MotherboardSection()
        {
            var mb = new Section { Key = "mb", Title = "Motherboard" };
            foreach (var b in Query("SELECT Manufacturer,Product,Version,SerialNumber FROM Win32_BaseBoard"))
            {
                mb.Items.Add(Line(Join(Str(b, "Manufacturer"), Str(b, "Product")), true));
                mb.Items.Add(Line("Version: " + Str(b, "Version")));
            }
            foreach (var e in Query("SELECT ChassisTypes,Manufacturer,Model,SerialNumber,SMBIOSAssetTag,SecurityStatus FROM Win32_SystemEnclosure"))
            {
                string extra = Join(Str(e, "Manufacturer"), Str(e, "Model"));
                mb.Items.Add(Line("Chassis: " + ChassisName(e) + (string.IsNullOrEmpty(extra) ? "" : " (" + extra + ")")));
            }
            foreach (var bios in Query("SELECT Manufacturer,SMBIOSBIOSVersion,ReleaseDate,SMBIOSMajorVersion,SMBIOSMinorVersion,Version,PrimaryBIOS,CurrentLanguage,BIOSVersion FROM Win32_BIOS"))
            {
                var rel = WmiDate(bios, "ReleaseDate");
                mb.Items.Add(Line("BIOS: " + Str(bios, "Manufacturer") + " " + Str(bios, "SMBIOSBIOSVersion") + (rel.HasValue ? "   (" + rel.Value.ToString("yyyy-MM-dd") + ")" : "")));
                mb.Items.Add(Sub("SMBIOS " + Str(bios, "SMBIOSMajorVersion") + "." + Str(bios, "SMBIOSMinorVersion") + "   Language: " + Str(bios, "CurrentLanguage") + "   Primary: " + (Bool(bios, "PrimaryBIOS") ? "yes" : "no")));
            }
            int secureBoot = RegDword(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
            mb.Items.Add(Line("Firmware mode: " + (secureBoot >= 0 ? "UEFI" : "Legacy BIOS or unknown") + "   Secure Boot: " + (secureBoot == 1 ? "on" : secureBoot == 0 ? "off" : "unknown")));
            foreach (var t in Query("SELECT SpecVersion,IsActivated_InitialValue,IsEnabled_InitialValue,ManufacturerIdTxt,ManufacturerVersion FROM Win32_Tpm", @"root\CIMV2\Security\MicrosoftTpm"))
                mb.Items.Add(Line("TPM " + Str(t, "SpecVersion") + ": " + (Bool(t, "IsEnabled_InitialValue") ? "enabled" : "disabled") + ", " + (Bool(t, "IsActivated_InitialValue") ? "activated" : "not activated") + ", vendor " + Str(t, "ManufacturerIdTxt") + " " + Str(t, "ManufacturerVersion")));
            foreach (var bat in Query("SELECT Name,EstimatedChargeRemaining,BatteryStatus,EstimatedRunTime,DesignCapacity,FullChargeCapacity,DeviceID,Chemistry,DesignVoltage FROM Win32_Battery"))
            {
                mb.Items.Add(Line("Battery: " + Str(bat, "Name") + "   Charge: " + Num(bat, "EstimatedChargeRemaining") + "%   Status: " + BatteryStatus(Num(bat, "BatteryStatus"))));
                mb.Items.Add(Sub("Design capacity: " + Num(bat, "DesignCapacity") + " mWh   Full charge: " + Num(bat, "FullChargeCapacity") + " mWh   Voltage: " + Num(bat, "DesignVoltage") + " mV"));
                mb.Items.Add(Sub("Estimated runtime: " + (Num(bat, "EstimatedRunTime") == 71582788 ? "on AC power" : Num(bat, "EstimatedRunTime") + " min")));
            }
            return mb;
        }

        static Section GraphicsSection()
        {
            var gpu = new Section { Key = "gpu", Title = "Graphics" };
            var monitors = Query("SELECT Name,MonitorManufacturer,ScreenWidth,ScreenHeight,PixelsPerXLogicalInch,PixelsPerYLogicalInch,DisplayType,PNPDeviceID,Status FROM Win32_DesktopMonitor");
            foreach (var v in Query("SELECT Name,AdapterRAM,AdapterCompatibility,VideoProcessor,DriverVersion,DriverDate,CurrentHorizontalResolution,CurrentVerticalResolution,CurrentRefreshRate,CurrentBitsPerPixel,CurrentNumberOfColors,VideoModeDescription,Status,PNPDeviceID,VideoArchitecture,VideoMemoryType,MaxRefreshRate,MinRefreshRate FROM Win32_VideoController"))
            {
                string name = Str(v, "Name");
                double ram1 = Num(v, "AdapterRAM");
                bool discrete = name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("Arc", StringComparison.OrdinalIgnoreCase) >= 0;
                gpu.Items.Add(new Item { Text = name + (ram1 > 0 ? " (" + Size(ram1) + ")" : ""), TempKey = discrete ? "gpu" : null, InSummary = true });
                gpu.Items.Add(Line("Vendor: " + Str(v, "AdapterCompatibility") + "   Processor: " + Str(v, "VideoProcessor")));
                gpu.Items.Add(Line("Driver: " + Str(v, "DriverVersion") + "   Status: " + Str(v, "Status") + "   Memory type: " + VideoMemoryName(Num(v, "VideoMemoryType"))));
                var dd = WmiDate(v, "DriverDate");
                if (dd.HasValue) gpu.Items.Add(Sub("Driver date: " + dd.Value.ToString("yyyy-MM-dd")));
                if (Num(v, "CurrentHorizontalResolution") > 0)
                    gpu.Items.Add(Line("Mode: " + Num(v, "CurrentHorizontalResolution") + "x" + Num(v, "CurrentVerticalResolution") + " @ " + Num(v, "CurrentRefreshRate") + " Hz, " + Num(v, "CurrentBitsPerPixel") + " bpp"));
                double minHz = Num(v, "MinRefreshRate"), maxHz = Num(v, "MaxRefreshRate");
                string hzPart = (minHz > 0 || maxHz > 0) ? "Refresh range: " + minHz + "-" + maxHz + " Hz   " : "";
                gpu.Items.Add(Sub(hzPart + "PNP ID: " + Str(v, "PNPDeviceID")));
            }
            foreach (var mon in monitors)
            {
                double mw = Num(mon, "ScreenWidth"), mh = Num(mon, "ScreenHeight");
                string res = (mw > 0 && mh > 0) ? " (" + mw + "x" + mh + ")" : "";
                gpu.Items.Add(Line("Monitor: " + Str(mon, "Name") + res));
                gpu.Items.Add(Sub("Manufacturer: " + Str(mon, "MonitorManufacturer") + "   DPI: " + Num(mon, "PixelsPerXLogicalInch") + "x" + Num(mon, "PixelsPerYLogicalInch") + "   Status: " + Str(mon, "Status")));
            }
            return gpu;
        }

        static Section StorageSection()
        {
            var storage = new Section { Key = "storage", Title = "Storage" };
            // MediaType: 3 = HDD, 4 = SSD. BusType: 11 = SATA, 17 = NVMe, 10 = SAS, 7 = USB.
            var physical = new Dictionary<string, (string Media, double Bus, string Health, string Op)>(StringComparer.OrdinalIgnoreCase);
            foreach (var pd in Query("SELECT FriendlyName,MediaType,BusType,HealthStatus,OperationalStatus,Size FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage"))
            {
                string fn = Str(pd, "FriendlyName");
                if (!string.IsNullOrEmpty(fn) && !physical.ContainsKey(fn))
                    physical[fn] = (Str(pd, "MediaType"), Num(pd, "BusType"), HealthName(Num(pd, "HealthStatus")), Str(pd, "OperationalStatus"));
            }

            int diskIndex = 0;
            foreach (var d in Query("SELECT Model,Size,InterfaceType,FirmwareRevision,Partitions,SerialNumber,MediaType,BytesPerSector,TotalSectors,Manufacturer,Index,Status,Capabilities FROM Win32_DiskDrive"))
            {
                string model = Str(d, "Model");
                bool ssd = model.IndexOf("SSD", StringComparison.OrdinalIgnoreCase) >= 0;
                string bus = Str(d, "InterfaceType");
                string health = "";
                if (physical.TryGetValue(model, out var info))
                {
                    if (info.Media == "4") ssd = true;
                    if (info.Media == "3") ssd = false;
                    health = info.Health;
                    switch ((int)info.Bus)
                    {
                        case 11: bus = "SATA"; break;
                        case 17: bus = "NVMe"; break;
                        case 10: bus = "SAS"; break;
                        case 7: bus = "USB"; break;
                    }
                }
                storage.Items.Add(new Item { Text = Size(Num(d, "Size")) + " " + model + " (" + bus + (ssd ? ", SSD" : ", HDD") + ")", TempKey = "disk" + diskIndex, InSummary = true });
                storage.Items.Add(Sub("Manufacturer: " + Str(d, "Manufacturer") + "   Firmware: " + Str(d, "FirmwareRevision") + "   Serial: " + Str(d, "SerialNumber")));
                storage.Items.Add(Sub("Health: " + (health == "" ? "unknown" : health) + "   Status: " + Str(d, "Status") + "   Partitions: " + Num(d, "Partitions") + "   Sector: " + Num(d, "BytesPerSector") + " B"));
                diskIndex++;
            }
            if (diskIndex == 0) storage.Items.Add(Line("No drives detected", true));

            foreach (var pt in Query("SELECT Name,Size,Type,BootPartition,DiskIndex,Index FROM Win32_DiskPartition"))
                storage.Items.Add(Sub("Partition " + Str(pt, "Name") + ": " + Size(Num(pt, "Size")) + ", " + Str(pt, "Type") + (Bool(pt, "BootPartition") ? " (boot)" : "")));
            foreach (var vol in Query("SELECT DeviceID,VolumeName,FileSystem,Size,FreeSpace,DriveType FROM Win32_LogicalDisk WHERE DriveType=3"))
            {
                double size = Num(vol, "Size"), free = Num(vol, "FreeSpace");
                string pct = size > 0 ? ((size - free) / size * 100).ToString("0") + "%" : "";
                storage.Items.Add(Line("Volume " + Str(vol, "DeviceID") + " " + Str(vol, "VolumeName") + " [" + Str(vol, "FileSystem") + "]: " + Size(size - free) + " used of " + Size(size) + ", " + Size(free) + " free (" + pct + ")"));
            }
            return storage;
        }

        static Section OpticalSection()
        {
            var optical = new Section { Key = "optical", Title = "Optical Drives" };
            foreach (var o in Query("SELECT Name,Drive,MediaType,Manufacturer,Capabilities,Status FROM Win32_CDROMDrive"))
            {
                optical.Items.Add(Line(Str(o, "Name"), true));
                optical.Items.Add(Sub("Drive letter: " + Str(o, "Drive") + "   Media: " + Str(o, "MediaType") + "   Manufacturer: " + Str(o, "Manufacturer") + "   Status: " + Str(o, "Status")));
            }
            if (optical.Items.Count == 0) optical.Items.Add(Line("No optical disk drives detected", true));
            return optical;
        }

        static Section AudioSection()
        {
            var audio = new Section { Key = "audio", Title = "Audio" };
            foreach (var a in Query("SELECT Name,Manufacturer,Status,ProductName,StatusInfo FROM Win32_SoundDevice"))
            {
                audio.Items.Add(Line(Str(a, "Name"), true));
                audio.Items.Add(Sub("Manufacturer: " + Str(a, "Manufacturer") + "   Product: " + Str(a, "ProductName") + "   Status: " + Str(a, "Status")));
            }
            if (audio.Items.Count == 0) audio.Items.Add(Line("No audio devices detected", true));
            return audio;
        }

        static Section PeripheralsSection()
        {
            var per = new Section { Key = "peripherals", Title = "Peripherals" };
            foreach (var k in Query("SELECT Name,Layout,NumberOfFunctionKeys,Status,DeviceID FROM Win32_Keyboard").GroupBy(m => Str(m, "Name")))
            {
                var kb = k.First();
                per.Items.Add(Line("Keyboard: " + k.Key));
                per.Items.Add(Sub("Layout: " + Str(kb, "Layout") + "   Function keys: " + Num(kb, "NumberOfFunctionKeys") + "   Status: " + Str(kb, "Status")));
            }
            foreach (var p in Query("SELECT Name,Manufacturer,NumberOfButtons,Status,DeviceID FROM Win32_PointingDevice").GroupBy(m => Str(m, "Name")))
            {
                var pd = p.First();
                per.Items.Add(Line("Pointing device: " + p.Key));
                per.Items.Add(Sub("Manufacturer: " + Str(pd, "Manufacturer") + "   Buttons: " + Num(pd, "NumberOfButtons") + "   Status: " + Str(pd, "Status")));
            }
            var presentPnp = Query("SELECT Name,PNPClass FROM Win32_PnPEntity WHERE Present=TRUE");
            var usbNames = presentPnp.Where(m => Str(m, "PNPClass") == "USB").Select(m => Str(m, "Name")).Where(s => s != "").Distinct().ToList();
            per.Items.Add(Line("USB devices connected: " + usbNames.Count));
            foreach (var u in usbNames) per.Items.Add(Sub(u));
            var problems = Query("SELECT Name,ConfigManagerErrorCode,PNPClass FROM Win32_PnPEntity WHERE ConfigManagerErrorCode<>0");
            per.Items.Add(Line("Devices with driver/configuration errors: " + problems.Count, problems.Count == 0));
            foreach (var pr in problems) per.Items.Add(Sub(Str(pr, "Name") + " (code " + Num(pr, "ConfigManagerErrorCode") + ", class " + Str(pr, "PNPClass") + ")"));
            per.Items.Add(Line("Total PnP devices: " + presentPnp.Count));
            if (per.Items.Count == 0) per.Items.Add(Line("No peripherals detected"));
            return per;
        }

        static Section NetworkSection()
        {
            var net = new Section { Key = "network", Title = "Network" };
            var configs = new Dictionary<int, Dictionary<string, object>>();
            foreach (var c in Query("SELECT Index,IPAddress,IPSubnet,DefaultIPGateway,DNSServerSearchOrder,DHCPEnabled,DHCPServer,MACAddress,IPEnabled FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled=TRUE"))
                configs[(int)Num(c, "Index")] = c;
            foreach (var n in Query("SELECT Index,Name,NetConnectionID,MACAddress,NetConnectionStatus,Speed,AdapterType,Manufacturer,PhysicalAdapter FROM Win32_NetworkAdapter WHERE PhysicalAdapter=TRUE OR NetConnectionStatus=2"))
            {
                bool up = Num(n, "NetConnectionStatus") == 2;
                net.Items.Add(Line(Str(n, "Name") + " - " + (up ? "Connected" : "Not connected"), up));
                net.Items.Add(Sub("Connection name: " + Str(n, "NetConnectionID") + "   Manufacturer: " + Str(n, "Manufacturer") + "   Type: " + Str(n, "AdapterType")));
                net.Items.Add(Sub("MAC: " + Str(n, "MACAddress")));
                net.Items.Add(Sub("Link speed: " + (Num(n, "Speed") > 0 ? (Num(n, "Speed") / 1000000.0).ToString("0") + " Mbps" : "n/a")));
                if (configs.TryGetValue((int)Num(n, "Index"), out var cfg))
                {
                    net.Items.Add(Sub("IP: " + StrArr(cfg, "IPAddress") + "   Subnet: " + StrArr(cfg, "IPSubnet")));
                    net.Items.Add(Sub("Gateway: " + StrArr(cfg, "DefaultIPGateway") + "   DNS: " + StrArr(cfg, "DNSServerSearchOrder")));
                    net.Items.Add(Sub("DHCP: " + (Bool(cfg, "DHCPEnabled") ? "Yes (server " + Str(cfg, "DHCPServer") + ")" : "No")));
                }
            }
            if (net.Items.Count == 0) net.Items.Add(Line("No network adapters detected"));
            return net;
        }

        // ---------- name lookups ----------

        static string MemoryTypeName(int code)
        {
            switch (code)
            {
                case 20: return "DDR";
                case 21: return "DDR2";
                case 24: return "DDR3";
                case 26: return "DDR4";
                case 34: return "DDR5";
                default: return "";
            }
        }

        static string VideoMemoryName(double code)
        {
            switch ((int)code)
            {
                case 1: return "Other";
                case 2: return "Unknown";
                case 3: return "VRAM";
                case 4: return "DRAM";
                case 5: return "SRAM";
                case 6: return "WRAM";
                case 7: return "EDO RAM";
                case 8: return "Burst SynchLink";
                case 9: return "Pipelined Burst";
                case 10: return "CDRAM";
                case 11: return "3DRAM";
                case 12: return "SDRAM";
                case 13: return "SGRAM";
                default: return "";
            }
        }

        static string HealthName(double code)
        {
            switch ((int)code)
            {
                case 0: return "Healthy";
                case 1: return "Warning";
                case 2: return "Unhealthy";
                default: return "";
            }
        }

        static string BatteryStatus(double code)
        {
            switch ((int)code)
            {
                case 1: return "discharging";
                case 2: return "on AC power";
                case 3: return "fully charged";
                case 4: return "low";
                case 5: return "critical";
                case 6: return "charging";
                case 7: return "charging and high";
                case 8: return "charging and low";
                case 9: return "charging and critical";
                default: return "unknown";
            }
        }

        /// <summary>Reads a value from HKLM. Returns "" when missing.</summary>
        static string RegValue(string path, string name)
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(path))
                    return k?.GetValue(name)?.ToString() ?? "";
            }
            catch { return ""; }
        }

        static int RegDword(string path, string name)
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(path))
                    return k?.GetValue(name) is int v ? v : -1;
            }
            catch { return -1; }
        }

        static string ArchName(double code)
        {
            switch ((int)code)
            {
                case 0: return "x86";
                case 1: return "MIPS";
                case 2: return "Alpha";
                case 3: return "PowerPC";
                case 5: return "ARM";
                case 6: return "ia64";
                case 9: return "x64";
                case 12: return "ARM64";
                default: return "unknown";
            }
        }

        static string ChassisName(Dictionary<string, object> e)
        {
            try
            {
                var types = Val(e, "ChassisTypes") as ushort[];
                if (types == null || types.Length == 0) return "unknown";
                switch (types[0])
                {
                    case 3: return "Desktop";
                    case 4: return "Low-profile desktop";
                    case 6: return "Mini tower";
                    case 7: return "Tower";
                    case 8: return "Portable";
                    case 9: return "Laptop";
                    case 10: return "Notebook";
                    case 11: return "Hand-held";
                    case 13: return "All-in-one";
                    case 30: return "Tablet";
                    case 31: return "Convertible";
                    case 32: return "Detachable";
                    default: return "type " + types[0];
                }
            }
            catch { return "unknown"; }
        }
    }

    /// <summary>Reads temperatures through LibreHardwareMonitor. Keeps the sensor tree open between reads.</summary>
    public sealed class SensorReader : IDisposable
    {
        readonly Computer _computer;
        readonly object _lock = new object();
        bool _disposed;
        public bool Available { get; private set; }

        public SensorReader()
        {
            _computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsStorageEnabled = true,
            };
            try { _computer.Open(); Available = true; }
            catch { Available = false; }
        }

        public Dictionary<string, double> Read()
        {
            var result = new Dictionary<string, double>();
            lock (_lock)
            {
                if (!Available || _disposed) return result;
                int disk = 0;
                try
                {
                    foreach (var hw in _computer.Hardware)
                    {
                        hw.Update();
                        Walk(hw, result, ref disk);
                    }
                }
                catch { }
            }

            // CPU and drive temperatures need administrator rights; without them, don't show them.
            if (!HardwareInfo.IsAdmin())
            {
                result.Remove("cpu");
                foreach (var k in result.Keys.Where(k => k.StartsWith("disk")).ToList())
                    result.Remove(k);
            }
            return result;
        }

        static void Walk(IHardware hw, Dictionary<string, double> r, ref int disk)
        {
            foreach (var sub in hw.SubHardware)
            {
                sub.Update();
                Walk(sub, r, ref disk);
            }

            switch (hw.HardwareType)
            {
                case HardwareType.Cpu:
                    {
                        var temps = hw.Sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue).ToList();
                        var pick = temps.FirstOrDefault(s => s.Name.Contains("Package")) ?? temps.OrderByDescending(s => s.Value.Value).FirstOrDefault();
                        if (pick != null && !r.ContainsKey("cpu")) r["cpu"] = pick.Value.Value;
                        break;
                    }
                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd:
                case HardwareType.GpuIntel:
                    {
                        var pick = hw.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Value.HasValue && s.Name.Contains("Core"))
                                   ?? hw.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Value.HasValue);
                        if (pick != null && !r.ContainsKey("gpu")) r["gpu"] = pick.Value.Value;
                        break;
                    }
                case HardwareType.Storage:
                    {
                        var pick = hw.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Value.HasValue);
                        if (pick != null) r["disk" + disk] = pick.Value.Value;
                        disk++;
                        break;
                    }
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                try { _computer.Close(); } catch { }
            }
        }
    }
}
