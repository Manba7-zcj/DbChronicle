using System.Collections.Generic;

namespace DbChronicle.Models
{
    public sealed class TableDdlState
    {
        public TableDdlState(string table)
        {
            Table = table ?? "";
        }

        public string Table { get; }

        public string Engine { get; set; }

        public string Charset { get; set; }

        public string Collation { get; set; }

        public string RowFormat { get; set; }
        public string Tablespace { get; set; }

        public HashSet<string> Columns { get; } = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
    }
}
