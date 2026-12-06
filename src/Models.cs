using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace SysSpecs
{
    /// <summary>One line of hardware information (optionally with a temperature).</summary>
    public sealed class Item
    {
        public string Text { get; set; } = "";

        /// <summary>Sensor key: "cpu", "gpu", "disk0"... or "note:cpu" for an admin hint line.</summary>
        public string TempKey { get; set; }

        public double? Temp { get; set; }

        /// <summary>Hidden lines are not drawn (used for admin hints when data is available).</summary>
        public bool Hidden { get; set; }

        /// <summary>Line is an admin hint: clicking it offers to restart elevated.</summary>
        public bool NeedsAdmin { get; set; }

        /// <summary>Line is shown in the Summary view.</summary>
        public bool InSummary { get; set; }

        /// <summary>Line is only shown in the Summary view (detail view uses Tables instead).</summary>
        public bool SummaryOnly { get; set; }
    }

    public sealed class TableRow
    {
        public List<string> Cells { get; set; } = new List<string>();
        public string TempKey { get; set; }
        public double? Temp { get; set; }
        public int TempCol { get; set; } = -1;
    }

    public sealed class TableBlock
    {
        public string Title { get; set; } = "";
        public List<string> Columns { get; set; } = new List<string>();
        public List<TableRow> Rows { get; set; } = new List<TableRow>();
    }

    public sealed class Section
    {
        public string Key { get; set; } = "";
        public string Title { get; set; } = "";
        public List<Item> Items { get; set; } = new List<Item>();
        public List<TableBlock> Tables { get; set; } = new List<TableBlock>();

        [JsonIgnore]
        public string Icon => IconFor(Key);

        public static string IconFor(string key)
        {
            switch (key)
            {
                case "summary": return "nav_summary";
                case "os": return "sec_os";
                case "cpu": return "sec_cpu";
                case "ram": return "sec_ram";
                case "mb": return "sec_motherboard";
                case "gpu": return "sec_graphics";
                case "storage": return "sec_storage";
                case "optical": return "sec_optical";
                case "audio": return "sec_audio";
                case "peripherals": return "nav_peripherals";
                case "network": return "nav_network";
                case "about": return "app_title";
                default: return "nav_summary";
            }
        }
    }

    public sealed class CacheFile
    {
        public string Fingerprint { get; set; } = "";
        public DateTime Taken { get; set; }
        public List<Section> Sections { get; set; } = new List<Section>();
    }

    public sealed class Settings
    {
        public bool HasBounds { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool Maximized { get; set; }
        public string Section { get; set; } = "summary";
    }
}
