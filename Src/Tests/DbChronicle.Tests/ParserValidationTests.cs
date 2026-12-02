using System;
using System.IO;
using System.Linq;
using System.Text;

using DbChronicle.Configuration;
using DbChronicle.Models;
using DbChronicle.Parsing;
using Xunit;

namespace DbChronicle.Tests
{
    public class ParserValidationTests
    {
        [Fact]
        public void Parser_ShouldRejectBadFileName()
        {
            var unit = Parse("bad-name.xml", Xml("2026102310", ""));

            Assert.Contains(unit.Diagnostics, x => x.Code == "E003");
        }

        [Fact]
        public void Parser_ShouldRejectMissingCurVersion()
        {
            var xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"
                + "<changeUnit id=\"20261023_100000_a1\" author=\"tester\">\n"
                + "  <description>x</description>\n"
                + "</changeUnit>\n";
            var unit = Parse("2026102310.xml", xml);

            Assert.Contains(unit.Diagnostics, x => x.Code == "E005");
        }

        [Fact]
        public void Parser_ShouldRejectBadCurVersionFormat()
        {
            var unit = Parse("2026102310.xml", Xml("20261023", ""));

            Assert.Contains(unit.Diagnostics, x => x.Code == "E006");
        }

        [Fact]
        public void Parser_ShouldRejectFutureCurVersion()
        {
            var parser = NewParser(out var directory);
            parser.Clock = () => new DateTime(2026, 11, 28, 10, 0, 0);
            var future = new DateTime(2026, 11, 28, 12, 0, 0).ToString("yyyyMMddHH");

            var unit = parser.Parse(Write(directory, "2026112812.xml", Xml(future, "")));

            Assert.Contains(unit.Diagnostics, x => x.Code == "E007");
        }

        [Fact]
        public void Parser_ShouldAcceptCurVersionWithinOneHour()
        {
            var parser = NewParser(out var directory);
            parser.Clock = () => new DateTime(2026, 11, 28, 10, 0, 0);
            var near = new DateTime(2026, 11, 28, 10, 30, 0).ToString("yyyyMMddHH");

            var unit = parser.Parse(Write(directory, "2026112810.xml", Xml(near, "")));

            Assert.DoesNotContain(unit.Diagnostics, x => x.Code == "E007");
        }

        [Fact]
        public void Parser_ShouldRejectBadPreVersionFormat()
        {
            var unit = Parse("2026102310.xml", Xml("2026102310", "abc"));

            Assert.Contains(unit.Diagnostics, x => x.Code == "E128");
        }

        [Fact]
        public void Parser_ShouldRejectPreVersionNotEarlierThanCurVersion()
        {
            var unit = Parse("2026102310.xml", Xml("2026102310", "2026102310"));

            Assert.Contains(unit.Diagnostics, x => x.Code == "E128");
        }

        [Fact]
        public void Parser_ShouldWarnUtf8Bom()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var path = Path.Combine(directory, "2026102310.xml");
            File.WriteAllText(path, Xml("2026102310", ""), new UTF8Encoding(true));

            var unit = new ChangeUnitParser(TestSupport.CreateConfig(true)).Parse(path);

            Assert.Contains(unit.Diagnostics, x => x.Code == "W009" && x.Message.Contains("BOM"));
        }

        [Fact]
        public void Parser_ShouldWarnCrlfLineEnding()
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var path = Path.Combine(directory, "2026102310.xml");
            File.WriteAllText(path, Xml("2026102310", "").Replace("\n", "\r\n"), new UTF8Encoding(false));

            var unit = new ChangeUnitParser(TestSupport.CreateConfig(true)).Parse(path);

            Assert.Contains(unit.Diagnostics, x => x.Code == "W009" && x.Message.Contains("CRLF"));
        }

        [Fact]
        public void Parser_ShouldFreezeBaseline_WhenConfigured()
        {
            var config = TestSupport.CreateConfig(true);
            config.Baseline.Frozen = true;
            var directory = TestSupport.CreateMigrationsDirectory();
            var xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"
                + "<changeUnit id=\"0000000000_baseline\" author=\"tester\" curVersion=\"0000000000\">\n"
                + "  <description>baseline</description>\n"
                + "  <table name=\"t\" action=\"ALTER\">\n"
                + "    <column name=\"c\" action=\"MODIFY\" type=\"Int32\" nullable=\"true\"/>\n"
                + "  </table>\n"
                + "</changeUnit>\n";
            var path = Path.Combine(directory, "0000000000_baseline.xml");
            File.WriteAllText(path, xml, new UTF8Encoding(false));

            var unit = new ChangeUnitParser(config).Parse(path);

            Assert.True(unit.IsBaseline);
            Assert.Contains(unit.Diagnostics, x => x.Code == "E040");
        }

        [Fact]
        public void Parser_ShouldRejectDuplicateColumnInSameUnit()
        {
            var unit = Parse("2026102310.xml",
                Xml("2026102310", "",
                    "  <table name=\"t\" action=\"ALTER\">\n"
                    + "    <column name=\"c\" action=\"ADD\" type=\"Int32\" nullable=\"true\"/>\n"
                    + "    <column name=\"c\" action=\"ADD\" type=\"Int32\" nullable=\"true\"/>\n"
                    + "  </table>"));

            Assert.Contains(unit.Diagnostics, x => x.Code == "E029");
        }

        private static ChangeUnitParser NewParser(out string directory)
        {
            directory = TestSupport.CreateMigrationsDirectory();
            var config = TestSupport.CreateConfig(true);
            config.Paths.Migrations = directory;
            return new ChangeUnitParser(config);
        }

        private static string Write(string directory, string fileName, string xml)
        {
            var path = Path.Combine(directory, fileName);
            File.WriteAllText(path, xml, new UTF8Encoding(false));
            return path;
        }

        private static ChangeUnit Parse(string fileName, string xml)
        {
            var directory = TestSupport.CreateMigrationsDirectory();
            var path = Path.Combine(directory, fileName);
            File.WriteAllText(path, xml, new UTF8Encoding(false));
            return new ChangeUnitParser(TestSupport.CreateConfig(true)).Parse(path);
        }

        private static string Xml(string curVersion, string preVersion)
        {
            return Xml(curVersion, preVersion,
                "  <table name=\"t\" action=\"ALTER\">\n"
                + "    <column name=\"c\" action=\"ADD\" type=\"Int32\" nullable=\"true\"/>\n"
                + "  </table>");
        }

        private static string Xml(string curVersion, string preVersion, string body)
        {
            var pre = string.IsNullOrEmpty(preVersion) ? "" : " preVersion=\"" + preVersion + "\"";
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n"
                + "<changeUnit id=\"20261023_100000_a1\" author=\"tester\" curVersion=\"" + curVersion + "\"" + pre + ">\n"
                + "  <description>x</description>\n"
                + body
                + "\n</changeUnit>\n";
        }
    }
}
