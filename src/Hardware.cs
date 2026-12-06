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

        /// <summary>Strips control and non-ASCII junk bytes that some SPD chips report.</summary>
        static string Clean(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in s) sb.Append(ch >= 32 && ch < 127 ? ch : ' ');
            return sb.ToString().Trim();
        }

        static string AssocName(double a)
        {
            switch ((int)a)
            {
                case 3: return "Direct mapped";
                case 4: return "2-way";
                case 5: return "4-way";
                case 6: return "Fully associative";
                case 7: return "8-way";
                case 8: return "16-way";
                case 9: return "12-way";
                case 10: return "24-way";
                default: return a > 0 ? a.ToString("0") : "";
            }
        }

        /// <summary>WMI AdapterRAM is a 32-bit value (max 4 GB); the real size is in the driver registry key.</summary>
        static double GpuMemoryFromRegistry(string name)
        {
            try
            {
                using (var cls = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls == null) return 0;
                    foreach (var sub in cls.GetSubKeyNames())
                    {
                        using (var k = cls.OpenSubKey(sub))
                        {
                            if (k == null || !string.Equals(k.GetValue("DriverDesc") as string, name, StringComparison.OrdinalIgnoreCase)) continue;
                            var v = k.GetValue("HardwareInformation.qwMemorySize");
                            if (v is long l) return l;
                            if (v is byte[] b && b.Length >= 8) return BitConverter.ToInt64(b, 0);
                        }
                    }
                }
            }
            catch { }
            return 0;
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

        static Item SumLine(string text, string tempKey = null) => new Item { Text = text, TempKey = tempKey, InSummary = true, SummaryOnly = true };

        static TableRow Kv(string key, string value, string tempKey = null) => new TableRow
        {
            Cells = new List<string> { key, value ?? "" },
            TempKey = tempKey,
            TempCol = string.IsNullOrEmpty(tempKey) ? -1 : 1
        };

        static TableRow Row(params string[] cells) => new TableRow { Cells = cells.Select(c => c ?? "").ToList() };

        static TableRow TempRow(string tempKey, int tempCol, params string[] cells) => new TableRow
        {
            Cells = cells.Select(c => c ?? "").ToList(),
            TempKey = tempKey,
            TempCol = tempCol
        };

        /// <summary>Indented detail line (sub-item of the previous line).</summary>
        static Item Sub(string text) => new Item { Text = "      " + text };

        // ---------- temperatures ----------

        /// <summary>Fills temperature values into the items and table rows.</summary>
        public static void ApplyTemperatures(List<Section> sections, Dictionary<string, double> values)
        {
            foreach (var sec in sections)
            {
                foreach (var it in sec.Items)
                {
                    if (string.IsNullOrEmpty(it.TempKey)) continue;
                    if (it.TempKey.StartsWith("note:")) it.Hidden = true;
                    else it.Temp = values.TryGetValue(it.TempKey, out var t) ? t : (double?)null;
                }
                if (sec.Tables != null)
                {
                    foreach (var tbl in sec.Tables)
                        foreach (var row in tbl.Rows)
                        {
                            if (string.IsNullOrEmpty(row.TempKey)) continue;
                            row.Temp = values.TryGetValue(row.TempKey, out var t) ? t : (double?)null;
                        }
                }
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

            var tbl = new TableBlock();
            foreach (var o in Query("SELECT Caption,Version,BuildNumber,OSArchitecture,InstallDate,LastBootUpTime,SerialNumber,RegisteredUser,OSLanguage,CodeSet,CountryCode,WindowsDirectory,SystemDrive,TotalVisibleMemorySize,FreePhysicalMemory FROM Win32_OperatingSystem"))
            {
                string title = Join(Str(o, "Caption"), Str(o, "OSArchitecture"));
                os.Items.Add(SumLine(title));
                tbl.Rows.Add(Kv("Operating System", title));
                string build = Str(o, "BuildNumber") + (string.IsNullOrEmpty(ubr) ? "" : "." + ubr);
                tbl.Rows.Add(Kv("Version", Str(o, "Version") + " (Build " + build + ")" + (string.IsNullOrEmpty(displayVer) ? "" : ", " + displayVer)));
                if (!string.IsNullOrEmpty(editionId) || !string.IsNullOrEmpty(productName))
                    tbl.Rows.Add(Kv("Edition", Join(editionId, string.IsNullOrEmpty(productName) ? "" : "(" + productName + ")")));
                tbl.Rows.Add(Kv("Locale", "Language " + Str(o, "OSLanguage") + ", Code page " + Str(o, "CodeSet") + ", Country " + Str(o, "CountryCode")));
                tbl.Rows.Add(Kv("Windows Folder", Str(o, "WindowsDirectory") + " (System drive " + Str(o, "SystemDrive") + ")"));
                var installed = WmiDate(o, "InstallDate");
                if (installed.HasValue) tbl.Rows.Add(Kv("Installed", installed.Value.ToString("yyyy-MM-dd HH:mm")));
                var boot = WmiDate(o, "LastBootUpTime");
                if (boot.HasValue)
                {
                    var up = DateTime.Now - boot.Value;
                    tbl.Rows.Add(Kv("Last Boot", boot.Value.ToString("yyyy-MM-dd HH:mm") + " (Uptime " + (int)up.TotalDays + "d " + up.Hours + "h " + up.Minutes + "m)"));
                }
                tbl.Rows.Add(Kv("Registered User", Str(o, "RegisteredUser")));
                tbl.Rows.Add(Kv("Product ID", Str(o, "SerialNumber")));
            }
            foreach (var cs in Query("SELECT Name,Domain,PartOfDomain,UserName,BootupState,DaylightInEffect,CurrentTimeZone FROM Win32_ComputerSystem"))
            {
                tbl.Rows.Add(Kv("Computer Name", Str(cs, "Name")));
                tbl.Rows.Add(Kv(Bool(cs, "PartOfDomain") ? "Domain" : "Workgroup", Str(cs, "Domain")));
                tbl.Rows.Add(Kv("Logged In", Str(cs, "UserName")));
                tbl.Rows.Add(Kv("Time Zone", "UTC" + (Num(cs, "CurrentTimeZone") >= 0 ? "+" : "") + (Num(cs, "CurrentTimeZone") / 60) + " h, Daylight saving: " + (Bool(cs, "DaylightInEffect") ? "yes" : "no")));
            }
            tbl.Rows.Add(Kv("Architecture", (Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit") + " (" + Environment.GetLogicalDrives().Length + " logical drives)"));
            os.Tables.Add(tbl);
            return os;
        }

        static Section CpuSection()
        {
            var cpu = new Section { Key = "cpu", Title = "CPU" };
            var infoTbl = new TableBlock();
            foreach (var p in Query("SELECT Name,Manufacturer,MaxClockSpeed,CurrentClockSpeed,NumberOfCores,NumberOfLogicalProcessors,L2CacheSize,L3CacheSize,L2CacheSpeed,SocketDesignation,Architecture,Family,Stepping,VirtualizationFirmwareEnabled,VMMonitorModeExtensions,Revision,LoadPercentage,AddressWidth,DataWidth,ProcessorType,Status,CurrentVoltage,PowerManagementSupported,ProcessorId FROM Win32_Processor"))
            {
                string name = Str(p, "Name");
                double maxClock = Num(p, "MaxClockSpeed");
                if (!name.Contains("@") && maxClock > 0) name += " @ " + (maxClock / 1000.0).ToString("0.00") + "GHz";
                cpu.Items.Add(SumLine(name, "cpu"));
                infoTbl.Rows.Add(Kv("Processor", name, "cpu"));
                infoTbl.Rows.Add(Kv("Manufacturer", Str(p, "Manufacturer")));
                infoTbl.Rows.Add(Kv("Socket", Str(p, "SocketDesignation")));
                infoTbl.Rows.Add(Kv("Cores / Threads", Num(p, "NumberOfCores") + " cores, " + Num(p, "NumberOfLogicalProcessors") + " threads"));
                infoTbl.Rows.Add(Kv("Clock Speed", Num(p, "CurrentClockSpeed") + " MHz current / " + Num(p, "MaxClockSpeed") + " MHz max (Load " + Num(p, "LoadPercentage") + "%)"));
                infoTbl.Rows.Add(Kv("Architecture", ArchName(Num(p, "Architecture")) + " (" + Num(p, "AddressWidth") + "-bit address, " + Num(p, "DataWidth") + "-bit data)"));
                infoTbl.Rows.Add(Kv("Family / Stepping", "Family " + Num(p, "Family") + (string.IsNullOrEmpty(Str(p, "Stepping")) ? "" : ", Stepping " + Str(p, "Stepping")) + (string.IsNullOrEmpty(Str(p, "Revision")) ? "" : ", Rev " + Str(p, "Revision"))));
                infoTbl.Rows.Add(Kv("Virtualization", "Firmware: " + (Bool(p, "VirtualizationFirmwareEnabled") ? "Enabled" : "Disabled") + ", VMX: " + (Bool(p, "VMMonitorModeExtensions") ? "Yes" : "No")));
                infoTbl.Rows.Add(Kv("Voltage / Status", (Num(p, "CurrentVoltage") / 10.0).ToString("0.0") + " V, " + Str(p, "Status") + " (Power mgmt: " + (Bool(p, "PowerManagementSupported") ? "yes" : "no") + ")"));
                infoTbl.Rows.Add(Kv("Processor ID", Str(p, "ProcessorId")));
                break;
            }
            if (infoTbl.Rows.Count > 0) cpu.Tables.Add(infoTbl);

            var cacheTbl = new TableBlock
            {
                Title = "Cache",
                Columns = new List<string> { "Level", "Installed", "Max Size", "Associativity" }
            };
            foreach (var c in Query("SELECT Level,InstalledSize,MaxCacheSize,Associativity,CacheType,WritePolicy FROM Win32_CacheMemory"))
            {
                int lvl = (int)Num(c, "Level") - 2; // WMI: 3 = L1, 4 = L2, 5 = L3
                cacheTbl.Rows.Add(Row("L" + lvl, Num(c, "InstalledSize") + " KB", Num(c, "MaxCacheSize") + " KB", AssocName(Num(c, "Associativity"))));
            }
            if (cacheTbl.Rows.Count > 0) cpu.Tables.Add(cacheTbl);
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
            string summaryText = totalGb.ToString("0.0") + "GB " + channel + " " + type + (speed > 0 ? " @ " + speed + "MHz" : "");
            ram.Items.Add(SumLine(summaryText));

            var sumTbl = new TableBlock();
            sumTbl.Rows.Add(Kv("Total Memory", summaryText));
            foreach (var os in Query("SELECT TotalVisibleMemorySize,FreePhysicalMemory FROM Win32_OperatingSystem"))
            {
                double total = Num(os, "TotalVisibleMemorySize") * 1024, free = Num(os, "FreePhysicalMemory") * 1024;
                string pct = total > 0 ? " (" + ((total - free) / total * 100).ToString("0") + "%)" : "";
                sumTbl.Rows.Add(Kv("Usage", Size(total - free) + " in use" + pct + ", " + Size(free) + " free of " + Size(total) + " usable"));
            }
            foreach (var arr in Query("SELECT MaxCapacity,MemoryDevices,Use FROM Win32_PhysicalMemoryArray"))
                sumTbl.Rows.Add(Kv("Maximum Supported", (Num(arr, "MaxCapacity") / 1048576.0).ToString("0") + " GB in " + Num(arr, "MemoryDevices") + " slots"));
            sumTbl.Rows.Add(Kv("Modules Installed", modules.Count + (string.IsNullOrEmpty(type) ? "" : " (" + type + ")")));
            ram.Tables.Add(sumTbl);

            var modTbl = new TableBlock
            {
                Title = "Memory Modules",
                Columns = new List<string> { "Slot", "Capacity", "Manufacturer", "Speed", "Voltage", "Width", "Part Number", "Serial" }
            };
            foreach (var m in modules)
            {
                string slot = Join(Str(m, "DeviceLocator"), Str(m, "BankLabel"));
                string cap = (Num(m, "Capacity") / GiB).ToString("0") + " GB";
                string spd = Num(m, "ConfiguredClockSpeed") + " / " + Num(m, "Speed") + " MT/s";
                double vCfg = Num(m, "ConfiguredVoltage");
                string volt = vCfg > 0 ? (vCfg / 1000.0).ToString("0.00") + " V" : "n/a";
                modTbl.Rows.Add(Row(slot, cap, Str(m, "Manufacturer"), spd, volt, Num(m, "DataWidth") + " bit", Clean(Str(m, "PartNumber")), Clean(Str(m, "SerialNumber"))));
            }
            if (modTbl.Rows.Count > 0) ram.Tables.Add(modTbl);
            return ram;
        }

        static Section MotherboardSection()
        {
            var mb = new Section { Key = "mb", Title = "Motherboard" };
            var boardTbl = new TableBlock { Title = "Board" };
            foreach (var b in Query("SELECT Manufacturer,Product,Version,SerialNumber FROM Win32_BaseBoard"))
            {
                string title = Join(Str(b, "Manufacturer"), Str(b, "Product"));
                mb.Items.Add(SumLine(title));
                boardTbl.Rows.Add(Kv("Model", title));
                if (!string.IsNullOrEmpty(Str(b, "Version")))
                    boardTbl.Rows.Add(Kv("Version", Str(b, "Version")));
            }
            foreach (var e in Query("SELECT ChassisTypes,Manufacturer,Model,SerialNumber,SMBIOSAssetTag,SecurityStatus FROM Win32_SystemEnclosure"))
            {
                string extra = Join(Str(e, "Manufacturer"), Str(e, "Model"));
                boardTbl.Rows.Add(Kv("Chassis", ChassisName(e) + (string.IsNullOrEmpty(extra) ? "" : " (" + extra + ")")));
            }
            if (boardTbl.Rows.Count > 0) mb.Tables.Add(boardTbl);

            var biosTbl = new TableBlock { Title = "BIOS / UEFI" };
            foreach (var bios in Query("SELECT Manufacturer,SMBIOSBIOSVersion,ReleaseDate,SMBIOSMajorVersion,SMBIOSMinorVersion,Version,PrimaryBIOS,CurrentLanguage,BIOSVersion FROM Win32_BIOS"))
            {
                var rel = WmiDate(bios, "ReleaseDate");
                biosTbl.Rows.Add(Kv("BIOS", Join(Str(bios, "Manufacturer"), Str(bios, "SMBIOSBIOSVersion")) + (rel.HasValue ? " (" + rel.Value.ToString("yyyy-MM-dd") + ")" : "")));
                biosTbl.Rows.Add(Kv("SMBIOS", Str(bios, "SMBIOSMajorVersion") + "." + Str(bios, "SMBIOSMinorVersion") + " (Primary: " + (Bool(bios, "PrimaryBIOS") ? "yes" : "no") + ")"));
                if (!string.IsNullOrEmpty(Str(bios, "CurrentLanguage")))
                    biosTbl.Rows.Add(Kv("Language", Str(bios, "CurrentLanguage")));
            }
            int secureBoot = RegDword(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
            biosTbl.Rows.Add(Kv("Firmware Mode", secureBoot >= 0 ? "UEFI" : "Legacy BIOS / unknown"));
            biosTbl.Rows.Add(Kv("Secure Boot", secureBoot == 1 ? "On" : secureBoot == 0 ? "Off" : "Unknown"));
            foreach (var t in Query("SELECT SpecVersion,IsActivated_InitialValue,IsEnabled_InitialValue,ManufacturerIdTxt,ManufacturerVersion FROM Win32_Tpm", @"root\CIMV2\Security\MicrosoftTpm"))
                biosTbl.Rows.Add(Kv("TPM " + Str(t, "SpecVersion"), (Bool(t, "IsEnabled_InitialValue") ? "Enabled" : "Disabled") + ", " + (Bool(t, "IsActivated_InitialValue") ? "activated" : "not activated") + " (" + Join(Str(t, "ManufacturerIdTxt"), Str(t, "ManufacturerVersion")) + ")"));
            if (biosTbl.Rows.Count > 0) mb.Tables.Add(biosTbl);

            var batTbl = new TableBlock { Title = "Battery" };
            foreach (var bat in Query("SELECT Name,EstimatedChargeRemaining,BatteryStatus,EstimatedRunTime,DesignCapacity,FullChargeCapacity,DeviceID,Chemistry,DesignVoltage FROM Win32_Battery"))
            {
                batTbl.Rows.Add(Kv("Battery", Str(bat, "Name")));
                batTbl.Rows.Add(Kv("Charge / Status", Num(bat, "EstimatedChargeRemaining") + "% (" + BatteryStatus(Num(bat, "BatteryStatus")) + ")"));
                batTbl.Rows.Add(Kv("Capacity", "Design " + Num(bat, "DesignCapacity") + " mWh, Full " + Num(bat, "FullChargeCapacity") + " mWh"));
                batTbl.Rows.Add(Kv("Voltage / Runtime", Num(bat, "DesignVoltage") + " mV, " + (Num(bat, "EstimatedRunTime") == 71582788 ? "on AC power" : Num(bat, "EstimatedRunTime") + " min")));
            }
            if (batTbl.Rows.Count > 0) mb.Tables.Add(batTbl);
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
                double realRam = GpuMemoryFromRegistry(name);
                if (realRam > ram1) ram1 = realRam;
                bool discrete = name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("Arc", StringComparison.OrdinalIgnoreCase) >= 0;
                string title = name + (ram1 > 0 ? " (" + Size(ram1) + ")" : "");
                string tempKey = discrete ? "gpu" : null;
                gpu.Items.Add(SumLine(title, tempKey));

                var cardTbl = new TableBlock { Title = name };
                cardTbl.Rows.Add(Kv("Adapter", title, tempKey));
                cardTbl.Rows.Add(Kv("Vendor / Processor", Str(v, "AdapterCompatibility") + " / " + Str(v, "VideoProcessor")));
                var dd = WmiDate(v, "DriverDate");
                cardTbl.Rows.Add(Kv("Driver", Str(v, "DriverVersion") + (dd.HasValue ? " (" + dd.Value.ToString("yyyy-MM-dd") + ")" : "") + " - " + Str(v, "Status")));
                cardTbl.Rows.Add(Kv("Memory Type", VideoMemoryName(Num(v, "VideoMemoryType"))));
                if (Num(v, "CurrentHorizontalResolution") > 0)
                {
                    double minHz = Num(v, "MinRefreshRate"), maxHz = Num(v, "MaxRefreshRate");
                    string range = (minHz > 0 || maxHz > 0) ? " (range " + minHz + "-" + maxHz + " Hz)" : "";
                    cardTbl.Rows.Add(Kv("Mode", Num(v, "CurrentHorizontalResolution") + "x" + Num(v, "CurrentVerticalResolution") + " @ " + Num(v, "CurrentRefreshRate") + " Hz, " + Num(v, "CurrentBitsPerPixel") + " bpp" + range));
                }
                cardTbl.Rows.Add(Kv("PNP ID", Str(v, "PNPDeviceID")));
                gpu.Tables.Add(cardTbl);
            }

            var monTbl = new TableBlock
            {
                Title = "Monitors",
                Columns = new List<string> { "Monitor", "Resolution", "DPI", "Manufacturer", "Status" }
            };
            foreach (var mon in monitors)
            {
                double mw = Num(mon, "ScreenWidth"), mh = Num(mon, "ScreenHeight");
                string res = (mw > 0 && mh > 0) ? mw + "x" + mh : "n/a";
                monTbl.Rows.Add(Row(Str(mon, "Name"), res, Num(mon, "PixelsPerXLogicalInch") + "x" + Num(mon, "PixelsPerYLogicalInch"), Str(mon, "MonitorManufacturer"), Str(mon, "Status")));
            }
            if (monTbl.Rows.Count > 0) gpu.Tables.Add(monTbl);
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

            var drivesTbl = new TableBlock
            {
                Title = "Drives",
                Columns = new List<string> { "Model", "Capacity", "Type", "Bus", "Health", "Temp", "Firmware", "Serial" }
            };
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
                string cap = Size(Num(d, "Size"));
                string kind = ssd ? "SSD" : "HDD";
                string tKey = "disk" + diskIndex;
                storage.Items.Add(SumLine(cap + " " + model + " (" + bus + ", " + kind + ")", tKey));
                drivesTbl.Rows.Add(TempRow(tKey, 5, model, cap, kind, bus, string.IsNullOrEmpty(health) ? Str(d, "Status") : health, "", Str(d, "FirmwareRevision"), Str(d, "SerialNumber").TrimEnd('.', ' ')));
                diskIndex++;
            }
            if (diskIndex == 0) storage.Items.Add(Line("No drives detected", true));
            else storage.Tables.Add(drivesTbl);

            var volTbl = new TableBlock
            {
                Title = "Volumes",
                Columns = new List<string> { "Drive", "Label", "FS", "Used", "Free", "Total", "Usage" }
            };
            foreach (var vol in Query("SELECT DeviceID,VolumeName,FileSystem,Size,FreeSpace,DriveType FROM Win32_LogicalDisk WHERE DriveType=3"))
            {
                double size = Num(vol, "Size"), free = Num(vol, "FreeSpace");
                string pct = size > 0 ? ((size - free) / size * 100).ToString("0") + "%" : "";
                volTbl.Rows.Add(Row(Str(vol, "DeviceID"), Str(vol, "VolumeName"), Str(vol, "FileSystem"), Size(size - free), Size(free), Size(size), pct));
            }
            if (volTbl.Rows.Count > 0) storage.Tables.Add(volTbl);

            var partTbl = new TableBlock
            {
                Title = "Partitions",
                Columns = new List<string> { "Partition", "Size", "Type" }
            };
            foreach (var pt in Query("SELECT Name,Size,Type,BootPartition,DiskIndex,Index FROM Win32_DiskPartition"))
                partTbl.Rows.Add(Row(Str(pt, "Name"), Size(Num(pt, "Size")), Str(pt, "Type") + (Bool(pt, "BootPartition") ? " (boot)" : "")));
            if (partTbl.Rows.Count > 0) storage.Tables.Add(partTbl);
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
            var tbl = new TableBlock
            {
                Columns = new List<string> { "Device", "Manufacturer", "Status" }
            };
            foreach (var a in Query("SELECT Name,Manufacturer,Status,ProductName,StatusInfo FROM Win32_SoundDevice"))
            {
                audio.Items.Add(SumLine(Str(a, "Name")));
                tbl.Rows.Add(Row(Str(a, "Name"), Str(a, "Manufacturer"), Str(a, "Status")));
            }
            if (tbl.Rows.Count == 0) audio.Items.Add(Line("No audio devices detected", true));
            else audio.Tables.Add(tbl);
            return audio;
        }

        static Section PeripheralsSection()
        {
            var per = new Section { Key = "peripherals", Title = "Peripherals" };
            var inputTbl = new TableBlock
            {
                Title = "Input Devices",
                Columns = new List<string> { "Type", "Device", "Details", "Status" }
            };
            foreach (var k in Query("SELECT Name,Layout,NumberOfFunctionKeys,Status,DeviceID FROM Win32_Keyboard").GroupBy(m => Str(m, "Name")))
            {
                var kb = k.First();
                inputTbl.Rows.Add(Row("Keyboard", k.Key, "Layout " + Str(kb, "Layout") + ", " + Num(kb, "NumberOfFunctionKeys") + " F-keys", Str(kb, "Status")));
            }
            foreach (var p in Query("SELECT Name,Manufacturer,NumberOfButtons,Status,DeviceID FROM Win32_PointingDevice").GroupBy(m => Str(m, "Name")))
            {
                var pd = p.First();
                inputTbl.Rows.Add(Row("Pointing", p.Key, Join(Str(pd, "Manufacturer"), Num(pd, "NumberOfButtons") > 0 ? "(" + Num(pd, "NumberOfButtons") + " buttons)" : ""), Str(pd, "Status")));
            }
            if (inputTbl.Rows.Count > 0) per.Tables.Add(inputTbl);

            var presentPnp = Query("SELECT Name,PNPClass FROM Win32_PnPEntity WHERE Present=TRUE");
            var usbNames = presentPnp.Where(m => Str(m, "PNPClass") == "USB").Select(m => Str(m, "Name")).Where(s => s != "").Distinct().ToList();
            if (usbNames.Count > 0)
            {
                var usbTbl = new TableBlock
                {
                    Title = "USB Devices (" + usbNames.Count + ")",
                    Columns = new List<string> { "Device" }
                };
                foreach (var u in usbNames) usbTbl.Rows.Add(Row(u));
                per.Tables.Add(usbTbl);
            }

            var problems = Query("SELECT Name,ConfigManagerErrorCode,PNPClass FROM Win32_PnPEntity WHERE ConfigManagerErrorCode<>0");
            if (problems.Count > 0)
            {
                var errTbl = new TableBlock
                {
                    Title = "Driver / Configuration Errors (" + problems.Count + ")",
                    Columns = new List<string> { "Device", "Class", "Error Code" }
                };
                foreach (var pr in problems)
                    errTbl.Rows.Add(Row(Str(pr, "Name"), Str(pr, "PNPClass"), "Code " + Num(pr, "ConfigManagerErrorCode")));
                per.Tables.Add(errTbl);
            }

            per.Items.Add(Line("Total PnP devices: " + presentPnp.Count + "   |   Driver errors: " + problems.Count));
            return per;
        }

        static Section NetworkSection()
        {
            var net = new Section { Key = "network", Title = "Network" };
            var configs = new Dictionary<int, Dictionary<string, object>>();
            foreach (var c in Query("SELECT Index,IPAddress,IPSubnet,DefaultIPGateway,DNSServerSearchOrder,DHCPEnabled,DHCPServer,MACAddress,IPEnabled FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled=TRUE"))
                configs[(int)Num(c, "Index")] = c;

            var adapterTbl = new TableBlock
            {
                Title = "Adapters",
                Columns = new List<string> { "Adapter", "Connection", "Status", "Speed", "MAC" }
            };
            var ipTbl = new TableBlock
            {
                Title = "IP Configuration",
                Columns = new List<string> { "Connection", "IP Address", "Subnet", "Gateway", "DNS", "DHCP" }
            };

            foreach (var n in Query("SELECT Index,Name,NetConnectionID,MACAddress,NetConnectionStatus,Speed,AdapterType,Manufacturer,PhysicalAdapter FROM Win32_NetworkAdapter WHERE PhysicalAdapter=TRUE OR NetConnectionStatus=2"))
            {
                bool up = Num(n, "NetConnectionStatus") == 2;
                string name = Str(n, "Name");
                string conn = Str(n, "NetConnectionID");
                string spd = Num(n, "Speed") > 0 ? (Num(n, "Speed") / 1000000.0).ToString("0") + " Mbps" : "n/a";
                if (up) net.Items.Add(SumLine(name + " - Connected"));
                adapterTbl.Rows.Add(Row(name, conn, up ? "Connected" : "Not connected", spd, Str(n, "MACAddress")));

                if (configs.TryGetValue((int)Num(n, "Index"), out var cfg))
                {
                    string dhcp = Bool(cfg, "DHCPEnabled") ? "Yes (" + Str(cfg, "DHCPServer") + ")" : "No";
                    ipTbl.Rows.Add(Row(string.IsNullOrEmpty(conn) ? name : conn, StrArr(cfg, "IPAddress"), StrArr(cfg, "IPSubnet"), StrArr(cfg, "DefaultIPGateway"), StrArr(cfg, "DNSServerSearchOrder"), dhcp));
                }
            }
            if (adapterTbl.Rows.Count == 0) net.Items.Add(Line("No network adapters detected"));
            else
            {
                net.Tables.Add(adapterTbl);
                if (ipTbl.Rows.Count > 0) net.Tables.Add(ipTbl);
            }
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
