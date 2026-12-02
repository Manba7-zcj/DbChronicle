using System;
using System.Collections.Generic;
using System.IO;

using DbChronicle.Models.Operations;

namespace DbChronicle.Models
{
    public sealed class ChangeUnit
    {
        public string Id { get; set; } = "";
        public string Author { get; set; } = "";
        public string CurVersion { get; set; } = "";
        public string PreVersion { get; set; } = "";
        public string Description { get; set; } = "";
        public string SourcePath { get; set; }
        public string Checksum { get; set; }
        public bool LateSubmission { get; set; }
        public List<string> Depends { get; } = new List<string>();
        public List<SchemaOperation> Operations { get; } = new List<SchemaOperation>();
        public List<CompileDiagnostic> Diagnostics { get; } = new List<CompileDiagnostic>();

        public bool IsBaseline
        {
            get
            {
                if (CurVersion == "0000000000"
                    || (Id ?? "").EndsWith("_baseline", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                var name = string.IsNullOrEmpty(SourcePath) ? "" : Path.GetFileNameWithoutExtension(SourcePath);
                return name.EndsWith("_baseline", StringComparison.OrdinalIgnoreCase);
            }
        }

        public override string ToString()
        {
            return Id;
        }
    }
}