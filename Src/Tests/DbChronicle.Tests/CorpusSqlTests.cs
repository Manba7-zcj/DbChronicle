using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using DbChronicle.Compilation.Checks;
using DbChronicle.Models;
using DbChronicle.Models.Operations;
using Xunit;

namespace DbChronicle.Tests
{
    public class CorpusSqlTests
    {
        private static string CorpusDirectory()
        {
            return Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "TestData", "corpus"));
        }

        private static (string dialect, string version, string sql)? ParseLine(string line)
        {
            var parts = line.Split(new[] { '|' }, 2);
            if (parts.Length < 2)
            {
                return null;
            }
            var version = parts[0].Trim();
            var dialect = version == "18.0" ? "postgresql" : "mysql";
            return (dialect, version, parts[1]);
        }

        [Fact]
        public void Corpus_Report()
        {
            var dir = CorpusDirectory();
            Assert.True(Directory.Exists(dir), "corpus directory missing: " + dir);

            var w049 = new List<string>();
            var w047 = new List<string>();
            var silent = new List<string>();
            var total = 0;

            foreach (var file in Directory.GetFiles(dir, "*.txt").OrderBy(x => x))
            {
                foreach (var raw in File.ReadAllLines(file))
                {
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        continue;
                    }
                    var item = ParseLine(raw);
                    if (item == null)
                    {
                        continue;
                    }
                    total++;

                    var operation = new RawSqlOperation { Table = "corpus" };
                    operation.SqlByDialect[item.Value.dialect] = item.Value.sql;
                    var model = new DialectDdlModel(item.Value.dialect, item.Value.version);
                    var sink = new List<CompileDiagnostic>();
                    DialectDdlTracker.ApplyRawSql(model, operation, "corpus", sink);

                    if (sink.Any(x => x.Code == "W049"))
                    {
                        w049.Add(item.Value.sql);
                    }
                    else if (sink.Any(x => x.Code == "W047"))
                    {
                        w047.Add(item.Value.sql);
                    }
                    else
                    {
                        silent.Add(item.Value.sql);
                    }
                }
            }

            var report = Path.Combine(Path.GetTempPath(), "dbchronicle-corpus-report.txt");
            var lines = new List<string>
            {
                "total=" + total,
                "W049=" + w049.Count,
                "W047=" + w047.Count,
                "silent=" + silent.Count,
                "--- W049 ---"
            };
            lines.AddRange(w049);
            lines.Add("--- W047 ---");
            lines.AddRange(w047);
            lines.Add("--- silent ---");
            lines.AddRange(silent);
            File.WriteAllLines(report, lines);

            Assert.True(total > 250, "corpus too small: " + total + " report=" + report);
        }
    }
}