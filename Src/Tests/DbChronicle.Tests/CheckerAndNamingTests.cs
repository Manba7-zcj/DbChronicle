using System.IO;

using DbChronicle.Compilation.Checks;
using DbChronicle.Migrations.Templates;
using DbChronicle.Parsing;
using Xunit;

namespace DbChronicle.Tests
{
    public class CheckerAndNamingTests
    {
        [Fact]
        public void Checker_ShouldReportDuplicateAdd()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var first = TestSupport.WriteUnit(directory, "20261022_100000_aaaaaa",
                "  <table name=\"t\" action=\"ALTER\">\n"
                + "    <column name=\"c\" action=\"ADD\" type=\"Int32\" nullable=\"true\"/>\n"
                + "  </table>");
            var second = TestSupport.WriteUnit(directory, "20261022_110000_bbbbbb",
                "  <table name=\"t\" action=\"ALTER\">\n"
                + "    <column name=\"c\" action=\"ADD\" type=\"Int32\" nullable=\"true\"/>\n"
                + "  </table>");

            var config = TestSupport.CreateConfig(true);
            var parser = new ChangeUnitParser(config);
            var units = new[]
            {
                parser.Parse(first),
                parser.Parse(second)
            };

            var diagnostics = new ChangeChecker().Check(units);
            Assert.Contains(diagnostics, x => x.Code == "E101");
        }

        [Fact]
        public void Checker_ShouldReportDropOfUnknownColumn()
        {
            var create = TestSupport.ParseSingle(
                "  <table name=\"t\" action=\"CREATE\">\n"
                + "    <column name=\"id\" action=\"ADD\" type=\"Int64\" primaryKey=\"true\" nullable=\"false\"/>\n"
                + "  </table>");
            var unit = TestSupport.ParseSingle(
                "  <table name=\"t\" action=\"ALTER\">\n"
                + "    <column name=\"nope\" action=\"DROP\"/>\n"
                + "  </table>");

            var diagnostics = new ChangeChecker().Check(new[] { create, unit });

            Assert.Contains(diagnostics, x => x.Message.Contains("DROP 不存在的列"));
        }

        [Fact]
        public void Checker_ShouldReportMissingDependency()
        {
            var unit = TestSupport.ParseSingle(
                "  <table name=\"t\" action=\"ALTER\">\n"
                + "    <column name=\"c\" action=\"ADD\" type=\"Int32\" nullable=\"true\"/>\n"
                + "  </table>");
            unit.Depends.Add("20990101_000000_zzzzzz");

            var diagnostics = new ChangeChecker().Check(new[] { unit });
            Assert.Contains(diagnostics, x => x.Message.Contains("depends"));
        }

        [Fact]
        public void Checker_ShouldReportForeignKeyToLaterCreatedTable()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var first = TestSupport.WriteUnit(directory, "20261022_100000_aaaaaa",
                "  <table name=\"child\" action=\"ALTER\">\n"
                + "    <foreignKey name=\"fk_child_parent\" action=\"ADD\" columns=\"pid\" refTable=\"parent\" refColumns=\"id\"/>\n"
                + "  </table>");
            var second = TestSupport.WriteUnit(directory, "20261022_110000_bbbbbb",
                "  <table name=\"parent\" action=\"CREATE\">\n"
                + "    <column name=\"id\" action=\"ADD\" type=\"Int64\" primaryKey=\"true\" nullable=\"false\"/>\n"
                + "  </table>");

            var parser = new ChangeUnitParser(TestSupport.CreateConfig(true));
            var units = new[]
            {
                parser.Parse(first),
                parser.Parse(second)
            };

            var diagnostics = new ChangeChecker().Check(units);
            Assert.Contains(diagnostics, x => x.Code == "E109");
        }

        [Fact]
        public void Checker_ShouldReportReferenceAfterDropTable()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var first = TestSupport.WriteUnit(directory, "20261022_100000_cccccc",
                "  <table name=\"t\" action=\"DROP\"/>\n");
            var second = TestSupport.WriteUnit(directory, "20261022_110000_dddddd",
                "  <table name=\"t\" action=\"ALTER\">\n"
                + "    <column name=\"c\" action=\"ADD\" type=\"Int32\" nullable=\"true\"/>\n"
                + "  </table>");

            var parser = new ChangeUnitParser(TestSupport.CreateConfig(true));
            var units = new[]
            {
                parser.Parse(first),
                parser.Parse(second)
            };

            var diagnostics = new ChangeChecker().Check(units);
            Assert.Contains(diagnostics, x => x.Code == "E109");
        }

        [Fact]
        public void Checker_ShouldWarnCrossDayRelease()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            TestSupport.WriteUnit(directory, "20261022_100000_eeeeee",
                "  <table name=\"t\" action=\"ALTER\">\n"
                + "    <column name=\"c\" action=\"ADD\" type=\"Int32\" nullable=\"true\"/>\n"
                + "  </table>");

            var path = Path.Combine(directory, "2026102310.xml");
            File.WriteAllText(path,
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"
                + "<changeUnit id=\"20261023_100000_ffffff\" author=\"tester\" curVersion=\"2026102210\">\n"
                + "  <description>test</description>\n"
                + "  <table name=\"t2\" action=\"ALTER\">\n"
                + "    <column name=\"c\" action=\"ADD\" type=\"Int32\" nullable=\"true\"/>\n"
                + "  </table>\n"
                + "</changeUnit>\n",
                new System.Text.UTF8Encoding(false));

            var parser = new ChangeUnitParser(TestSupport.CreateConfig(true));
            var units = new[]
            {
                parser.Parse(Path.Combine(directory, "2026102210.xml")),
                parser.Parse(path)
            };

            var diagnostics = new ChangeChecker().Check(units);
            Assert.Contains(diagnostics, x => x.Code == "W013");
        }

        [Fact]
        public void Parser_ShouldAllowEmptyAuthor()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var path = Path.Combine(directory, "2026112010.xml");
            File.WriteAllText(path,
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"
                + "<changeUnit id=\"20261120_100000_author_empty\" author=\"\" curVersion=\"2026112010\" preVersion=\"2026111209\">\n"
                + "  <description>author is optional</description>\n"
                + "</changeUnit>\n",
                new System.Text.UTF8Encoding(false));

            var parser = new ChangeUnitParser(TestSupport.CreateConfig(true));
            var unit = parser.Parse(path);

            Assert.Equal("", unit.Author);
            Assert.DoesNotContain(unit.Diagnostics,
                x => x.Severity == DbChronicle.Common.Enums.DiagnosticSeverity.Error);
        }

        [Fact]
        public void Factory_ShouldCreateFileWithStandardName()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var path = ChangeUnitFactory.Create(directory, "add phone", "2026102210", "tester");
            var name = Path.GetFileName(path);
            var text = File.ReadAllText(path);

            Assert.Matches(@"^\d{10}\.xml$", name);
            Assert.Contains("add phone", text);
            Assert.Contains("curVersion=\"2026102210\"", text);
            Assert.Contains("id=\"" + name.Substring(0, name.Length - 4) + "\"", text);
        }

        [Fact]
        public void Factory_ShouldRejectSameHourVersion()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            ChangeUnitFactory.Create(directory, "add phone", "2026102210", "tester");

            Assert.Throws<System.InvalidOperationException>(() =>
                ChangeUnitFactory.Create(directory, "add phone", "2026102210", "tester"));
            Assert.Single(Directory.GetFiles(directory, "*.xml"));
        }
    }
}