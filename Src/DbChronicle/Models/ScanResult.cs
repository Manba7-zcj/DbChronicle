using System.Collections.Generic;

namespace DbChronicle.Models
{
    public sealed class ScanResult
    {
        public List<ScannedTable> Tables { get; } = new List<ScannedTable>();
        public string Dialect { get; set; }

        public List<string> Warnings { get; } = new List<string>();
    }
}