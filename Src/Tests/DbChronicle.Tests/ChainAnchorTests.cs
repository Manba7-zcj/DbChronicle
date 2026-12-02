using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System;

using DbChronicle.Common.Enums;
using DbChronicle.Compilation.Checks;
using DbChronicle.Configuration;
using DbChronicle.Diagnostics;
using DbChronicle.Models;
using DbChronicle.Parsing;
using Xunit;

namespace DbChronicle.Tests
{
    public class ChainAnchorTests
    {
        [Fact]
        public void Chain_ShouldReportMissingBaseline_WhenHeadDeclaresBaselineVersion()
        {
            var config = CreateConfig(out var directory);
            WriteUnit(directory, "20190516_000000_legacy01", "2019051600", "0000000000");

            var diagnostics = ChainValidator.Validate(Load(config), config);

            var anchor = diagnostics.Single(x => x.Code == "E131");
            Assert.Equal("20190516_000000_legacy01", anchor.ChangeId);
            Assert.Contains("0000000000_baseline.xml", anchor.Message);
            Assert.Contains("不是基线", anchor.Message);
        }

        [Fact]
        public void Chain_ShouldNotReportMissingBaseline_WhenBaselineUnitExists()
        {
            var config = CreateConfig(out var directory);
            WriteBaseline(directory);
            WriteUnit(directory, "20190516_000000_legacy02", "2019051600", "0000000000");

            var diagnostics = ChainValidator.Validate(Load(config), config);

            Assert.DoesNotContain(diagnostics, x => x.Code == "E131");
        }

        [Fact]
        public void Chain_ShouldAcceptEmptyPreVersion()
        {
            var config = CreateConfig(out var directory);
            WriteBaseline(directory);
            WriteUnit(directory, "20261123_100000_empty01", "2026112310", "");

            var diagnostics = ChainValidator.Validate(Load(config), config);

            Assert.DoesNotContain(diagnostics, x => x.Code == "E128");
            Assert.DoesNotContain(diagnostics, x => x.Code == "E129");
            Assert.DoesNotContain(diagnostics, x => x.Code == "E131");
        }

        [Fact]
        public void Chain_ShouldAllowHeadPreVersion_WhenNoBaseline()
        {
            var config = CreateConfig(out var directory);
            WriteUnit(directory, "20261123_100000_real01", "2026112310", "2026112010");

            var diagnostics = ChainValidator.Validate(Load(config), config);

            Assert.DoesNotContain(diagnostics, x => x.Code == "E129");
            Assert.DoesNotContain(diagnostics, x => x.Code == "E131");
        }

        [Fact]
        public void ChainMismatch_ShouldNamePreviousUnit()
        {
            var config = CreateConfig(out var directory);
            WriteUnit(directory, "20261123_100000_prev10", "2026112310", "0000000000");
            WriteUnit(directory, "20261124_100000_next10", "2026112410", "2026112210");

            var diagnostics = ChainValidator.Validate(Load(config), config);

            var mismatch = diagnostics.Last(x => x.Code == "E129");
            Assert.Equal("20261124_100000_next10", mismatch.ChangeId);
            Assert.Contains("前一个变更单元 20261123_100000_prev10", mismatch.Message);
        }

        [Fact]
        public void Chain_ShouldAcceptContinuousChain()
        {
            var config = CreateConfig(out var directory);
            WriteUnit(directory, "20261123_100000_inc01", "2026112310", "2026112010", Alter("nor_smpinfo", "c1"));
            WriteUnit(directory, "20261124_100000_inc02", "2026112410", "2026112310", Alter("nor_smpinfo", "c2"));

            var diagnostics = ChainValidator.Validate(Load(config), config);

            Assert.DoesNotContain(diagnostics, x => x.Code == "E129");
            Assert.DoesNotContain(diagnostics, x => x.Code == "E131");
        }

        [Fact]
        public void Chain_ShouldStartFromLatestBaseline()
        {
            var config = CreateConfig(out var directory);
            WriteUnit(directory, "0000000000_baseline", "0000000000", "",
                "<table name=\"nor_smpinfo\" action=\"CREATE\"><column name=\"id\" action=\"ADD\" type=\"Int64\" primaryKey=\"true\" nullable=\"false\"/></table>");
            WriteUnit(directory, "2019051600_000000_old01", "2019051600", "", Alter("nor_smpinfo", "c_old"));
            WriteUnit(directory, "2022031212_baseline", "2022031212", "",
                "<table name=\"nor_smpinfo\" action=\"CREATE\"><column name=\"id\" action=\"ADD\" type=\"Int64\" primaryKey=\"true\" nullable=\"false\"/></table>");
            WriteUnit(directory, "2022031300_000000_new01", "2022031300", "2022031212", Alter("nor_smpinfo", "c1"));
            WriteUnit(directory, "2022031400_000000_new02", "2022031400", "2022031300", Alter("nor_smpinfo", "c2"));

            var units = Load(config);
            var latest = ReleaseChecker.LatestBaseline(units);
            Assert.Equal("2022031212_baseline", latest == null ? "<null>" : latest.Id);

            var diagnostics = ChainValidator.Validate(units, config);

            Assert.DoesNotContain(diagnostics, x => x.ChangeId == "2019051600_000000_old01");
            Assert.DoesNotContain(diagnostics, x => x.Code == "E129");
            Assert.DoesNotContain(diagnostics, x => x.Severity == DiagnosticSeverity.Error);
        }

        [Fact]
        public void Chain_ShouldLocateLateLowVersionUnit_AsRootCause()
        {
            var config = CreateConfig(out var directory);
            WriteUnit(directory, "20261102_100000_prev01", "2026110214", "", Alter("nor_smpinfo", "c1"));
            WriteUnit(directory, "20261112_080000_late01", "2026111208", "2026110214", Alter("nor_smpinfo", "c2"));
            WriteUnit(directory, "20261112_090000_next01", "2026111209", "2026110214", Alter("nor_smpinfo", "c3"));

            var diagnostics = ChainValidator.Validate(Load(config), config, "2026111209");

            var mismatch = diagnostics.Single(x => x.Code == "E129");
            Assert.Equal("20261112_080000_late01", mismatch.ChangeId);
            Assert.Contains("低于当前数据库版本 2026111209", mismatch.Message);
            Assert.Contains("挡在单元 20261112_090000_next01 前面", mismatch.Message);
        }

        [Fact]
        public void Chain_ShouldUseBaselineFileNameVersion_AsAnchor()
        {
            var config = CreateConfig(out var directory);
            var xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                + "<changeUnit id=\"0000000000_baseline\" curVersion=\"0000000000\">"
                + "<table name=\"nor_smpinfo\" action=\"CREATE\"><column name=\"id\" action=\"ADD\" type=\"Int64\" primaryKey=\"true\" nullable=\"false\"/></table>"
                + "</changeUnit>";
            File.WriteAllText(Path.Combine(directory, "2026070100_baseline.xml"), xml, new UTF8Encoding(false));
            WriteUnit(directory, "2026110214_000000_next01", "2026110214", "2026062500", Alter("nor_smpinfo", "c1"));

            var diagnostics = ChainValidator.Validate(Load(config), config);

            var mismatch = diagnostics.Single(x => x.Code == "E129");
            Assert.Contains("种子库 0000000000_baseline 的版本 2026070100", mismatch.Message);
            Assert.Contains("本单元声明 2026062500", mismatch.Message);
        }

        [Fact]
        public void Chain_ShouldReportBreakAfterLatestBaseline()
        {
            var config = CreateConfig(out var directory);
            WriteUnit(directory, "2022031212_baseline", "2022031212", "",
                "<table name=\"nor_smpinfo\" action=\"CREATE\"><column name=\"id\" action=\"ADD\" type=\"Int64\" primaryKey=\"true\" nullable=\"false\"/></table>");
            WriteUnit(directory, "2022031300_000000_new01", "2022031300", "2022031212", Alter("nor_smpinfo", "c1"));
            WriteUnit(directory, "2022031400_000000_new02", "2022031400", "2020010100", Alter("nor_smpinfo", "c2"));

            var diagnostics = ChainValidator.Validate(Load(config), config);

            var mismatch = diagnostics.Single(x => x.Code == "E129");
            Assert.Equal("2022031400_000000_new02", mismatch.ChangeId);
            Assert.Contains("2022031300_000000_new01", mismatch.Message);
        }

        [Fact]
        public void Chain_ShouldAllowHeadPreVersion_PointingOutsideFolder()
        {
            var config = CreateConfig(out var directory);
            WriteUnit(directory, "20261123_100000_inc02", "2026112310", "2026112010", Alter("nor_smpinfo", "c2"));

            var diagnostics = ChainValidator.Validate(Load(config), config);

            Assert.DoesNotContain(diagnostics, x => x.Code == "E129");
        }

        [Fact]
        public void Chain_ShouldFollowChain_AcrossUnits()
        {
            var config = CreateConfig(out var directory);
            WriteUnit(directory, "20261123_100000_inc03", "2026112310", "2026112010", Alter("nor_smpinfo", "c3"));
            WriteUnit(directory, "20261124_100000_inc04", "2026112410", "2026112310", Alter("nor_smpinfo", "c4"));

            var diagnostics = ChainValidator.Validate(Load(config), config);

            Assert.DoesNotContain(diagnostics, x => x.Code == "E129");
        }

        [Fact]
        public void Chain_ShouldReportBreakBetweenUnits()
        {
            var config = CreateConfig(out var directory);
            WriteUnit(directory, "20261123_100000_inc05", "2026112310", "2026112010", Alter("nor_smpinfo", "c5"));
            WriteUnit(directory, "20261124_100000_inc06", "2026112410", "2026112209", Alter("nor_smpinfo", "c6"));

            var diagnostics = ChainValidator.Validate(Load(config), config);

            var mismatch = diagnostics.Single(x => x.Code == "E129");
            Assert.Equal("20261124_100000_inc06", mismatch.ChangeId);
            Assert.Contains("前一个变更单元 20261123_100000_inc05", mismatch.Message);
        }

        [Fact]
        public void Chain_ShouldScopeReferenceCheck_ToUnitsAfterBaseVersion()
        {
            var config = CreateConfig(out var directory);
            WriteUnit(directory, "20261120_100000_legacy01", "2026112010", "",
                "<table name=\"nor_ctx\" action=\"CREATE\"><column name=\"id\" action=\"ADD\" type=\"Int64\" primaryKey=\"true\" nullable=\"false\"/></table>"
                + "<table name=\"nor_ctx\" action=\"ALTER\"><column name=\"id\" action=\"ADD\" type=\"Int64\" nullable=\"true\"/></table>");
            WriteUnit(directory, "20261123_100000_pending01", "2026112310", "2026112010", Alter("nor_ctx", "c2"));

            var withBase = ChainValidator.Validate(Load(config), config, "2026112010");
            var withoutBase = ChainValidator.Validate(Load(config), config);

            Assert.DoesNotContain(withBase, x => x.Code == "E113");
            Assert.Contains(withoutBase, x => x.Code == "E113");
        }

        [Fact]
        public void Chain_ShouldReportDuplicateUnitId()
        {
            var config = CreateConfig(out var directory);
            WriteUnit(directory, "20261123_100000_dup01", "2026112310", "2026112010", Alter("nor_smpinfo", "c1"));
            WriteUnit(directory, "20261123_100000_dup01", "2026112410", "2026112310", Alter("nor_smpinfo", "c2"));

            var diagnostics = ChainValidator.Validate(Load(config), config, "2026112010");

            Assert.Contains(diagnostics, x => x.Code == "E110");
        }

        [Fact]
        public void Chain_ShouldReportMissingDependsTarget()
        {
            var config = CreateConfig(out var directory);
            var body = "  <depends on=\"20261101_000000_missing\"/>\n" + Alter("nor_smpinfo", "c1");
            WriteUnit(directory, "20261123_100000_dep01", "2026112310", "2026112010", body);

            var diagnostics = ChainValidator.Validate(Load(config), config, "2026112010");

            Assert.Contains(diagnostics, x => x.Code == "E107");
        }

        [Fact]
        public void Chain_ShouldRequireDepends_ForPatchFile()
        {
            var config = CreateConfig(out var directory);
            var xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"
                + "<changeUnit id=\"2026112310\" author=\"tester\" curVersion=\"2026112310\" lateSubmission=\"true\">\n"
                + "  <description>patch</description>\n"
                + Alter("nor_smpinfo", "c1")
                + "\n</changeUnit>\n";
            File.WriteAllText(Path.Combine(directory, "2026112310_fix_.xml"), xml, new UTF8Encoding(false));

            var diagnostics = ChainValidator.Validate(Load(config), config, "2026112010");

            Assert.Contains(diagnostics, x => x.Code == "E108");
        }

        [Fact]
        public void Chain_ShouldUseEarlierUnits_AsModelContext()
        {
            var config = CreateConfig(out var directory);
            WriteUnit(directory, "20261120_100000_ctx01", "2026112010", "",
                "<table name=\"nor_ctx\" action=\"CREATE\"><column name=\"id\" action=\"ADD\" type=\"Int64\" primaryKey=\"true\" nullable=\"false\"/></table>");
            WriteUnit(directory, "20261123_100000_ctx02", "2026112310", "2026112010", Alter("nor_ctx", "c1"));

            var diagnostics = ChainValidator.Validate(Load(config), config);

            Assert.DoesNotContain(diagnostics, x => x.Code == "E111");
            Assert.DoesNotContain(diagnostics, x => x.Severity == DiagnosticSeverity.Error);
        }

        [Fact]
        public void Loader_ShouldIgnoreNonChangeUnitXml()
        {
            var config = CreateConfig(out var directory);
            File.WriteAllText(Path.Combine(directory, "notes.xml"),
                "<?xml version=\"1.0\" encoding=\"utf-8\"?><root><item/></root>", new UTF8Encoding(false));
            WriteUnit(directory, "20261123_100000_valid01", "2026112310", "");

            var units = Load(config);

            Assert.Single(units);
            Assert.DoesNotContain(ChainValidator.Validate(units, config), x => x.Code == "E002");
        }

        [Fact]
        public void Baseline_ShouldBeRecognized_ByFileName()
        {
            var config = CreateConfig(out var directory);
            var xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                + "<changeUnit id=\"2022031212\" curVersion=\"2022031212\">"
                + "<table name=\"t\" action=\"CREATE\"><column name=\"id\" action=\"ADD\" type=\"Int64\" primaryKey=\"true\" nullable=\"false\"/></table>"
                + "</changeUnit>";
            File.WriteAllText(Path.Combine(directory, "2022031212_baseline.xml"), xml, new UTF8Encoding(false));

            var units = Load(config);

            var unit = Assert.Single(units);
            Assert.True(unit.IsBaseline);
            Assert.Same(unit, ReleaseChecker.LatestBaseline(units));
        }

        [Fact]
        public void Diagnostic_ShouldLocateChangeUnitAndTarget()
        {
            var diagnostic = Error("E113", "20190516_000000_legacy01", "nor_smpinfo", "patientclass");

            Assert.Equal("error [20190516_000000_legacy01] nor_smpinfo.patientclass: 重复 ADD：该列已存在",
                diagnostic.ToString());
        }

        [Fact]
        public void Diagnostic_ShouldKeepFormat_WhenNoChangeIdAndNoTarget()
        {
            var diagnostic = new CompileDiagnostic
            {
                Code = "E042",
                Severity = DiagnosticSeverity.Error,
                Message = "语句拆分失败"
            };

            Assert.Equal("error: 语句拆分失败", diagnostic.ToString());
        }

        [Fact]
        public void Summary_ShouldPointToPrimaryProblem_WithoutCodes()
        {
            var diagnostics = new List<CompileDiagnostic>
            {
                Error("E113", "20190516_000000_legacy01", "nor_smpinfo", "patientclass"),
                Error("E113", "20190516_000000_legacy01", "nor_iteminfo", "used"),
                new CompileDiagnostic
                {
                    Code = "E131",
                    Severity = DiagnosticSeverity.Error,
                    ChangeId = "20190516_000000_legacy01",
                    Message = "变更链缺少基线锚点"
                }
            };

            var text = DiagnosticSummary.Describe(diagnostics);

            Assert.Contains("共 3 个错误", text);
            Assert.Contains("首要问题：error [20190516_000000_legacy01]: 变更链缺少基线锚点", text);
            Assert.DoesNotContain("E113", text);
            Assert.DoesNotContain("E131", text);
        }

        private static CompileDiagnostic Error(string code, string changeId, string table, string column)
        {
            return new CompileDiagnostic
            {
                Code = code,
                Severity = DiagnosticSeverity.Error,
                ChangeId = changeId,
                Table = table,
                Column = column,
                Message = "重复 ADD：该列已存在"
            };
        }

        private static DbChronicleConfig CreateConfig(out string directory)
        {
            directory = TestSupport.CreateMigrationsDirectory();
            var config = TestSupport.CreateConfig(true);
            config.Paths.Migrations = directory;
            config.Paths.Releases = Path.Combine(directory, "releases");
            return config;
        }

        private static IReadOnlyList<ChangeUnit> Load(DbChronicleConfig config)
        {
            return new ChangeUnitLoader(config).LoadAll();
        }

        private static void WriteBaseline(string directory)
        {
            var xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"
                + "<changeUnit id=\"0000000000_baseline\" author=\"tester\" curVersion=\"0000000000\">\n"
                + "  <description>baseline</description>\n"
                + "  <table name=\"nor_smpinfo\" action=\"CREATE\">\n"
                + "    <column name=\"id\" action=\"ADD\" type=\"Int64\" primaryKey=\"true\" nullable=\"false\"/>\n"
                + "  </table>\n"
                + "</changeUnit>\n";
            File.WriteAllText(Path.Combine(directory, "0000000000_baseline.xml"), xml, new UTF8Encoding(false));
        }

        private static void WriteUnit(string directory, string id, string curVersion, string preVersion)
        {
            WriteUnit(directory, id, curVersion, preVersion, Alter("nor_smpinfo", "flag"));
        }

        private static void WriteUnit(string directory, string id, string curVersion, string preVersion, string body)
        {
            var xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"
                + "<changeUnit id=\"" + id + "\" author=\"tester\" curVersion=\"" + curVersion + "\" preVersion=\"" + preVersion + "\">\n"
                + "  <description>test</description>\n"
                + body
                + "\n</changeUnit>\n";
            File.WriteAllText(Path.Combine(directory, curVersion + ".xml"), xml, new UTF8Encoding(false));
        }

        private static string Alter(string table, string column)
        {
            return "  <table name=\"" + table + "\" action=\"ALTER\">\n"
                + "    <column name=\"" + column + "\" action=\"ADD\" type=\"Int32\" nullable=\"true\"/>\n"
                + "  </table>";
        }
    }
}
