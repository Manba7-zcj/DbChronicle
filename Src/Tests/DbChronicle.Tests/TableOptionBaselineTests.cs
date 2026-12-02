using System.Linq;

using DbChronicle.Models;
using Xunit;

namespace DbChronicle.Tests
{
    public class TableOptionBaselineTests
    {
        private const string Body =
            "  <table name=\"useraccess\" action=\"CREATE\">\n"
            + "    <column name=\"id\" action=\"ADD\" type=\"Int64\" nullable=\"false\" primaryKey=\"true\"/>\n"
            + "  </table>\n"
            + "  <rawSql name=\"useraccess\">\n"
            + "    <sql dialect=\"mysql\">ALTER TABLE `useraccess` ENGINE=MyISAM DEFAULT CHARSET=utf8 COLLATE=utf8_bin;</sql>\n"
            + "    <sql dialect=\"mariadb\">ALTER TABLE `useraccess` ENGINE=MyISAM DEFAULT CHARSET=utf8 COLLATE=utf8_bin;</sql>\n"
            + "  </rawSql>";

        [Fact]
        public void MySql_ShouldEmitDialectTableOptions()
        {
            var unit = TestSupport.ParseSingle(Body, false);

            var result = TestSupport.CompileWith("mysql", unit, false, null);

            Assert.Contains("CREATE TABLE IF NOT EXISTS `useraccess`", result.Sql);
            Assert.Contains("ALTER TABLE `useraccess` ENGINE=MyISAM DEFAULT CHARSET=utf8 COLLATE=utf8_bin;", result.Sql);
        }

        [Fact]
        public void PostgreSql_ShouldSkipMissingDialectSql_WithWarning()
        {
            var unit = TestSupport.ParseSingle(Body, false);

            var result = TestSupport.CompileWith("postgresql", unit, false, null);

            Assert.Contains("CREATE TABLE IF NOT EXISTS", result.Sql);
            Assert.DoesNotContain("ENGINE=MyISAM", result.Sql);
            Assert.Contains(result.Diagnostics, x => x.Code == "W032");
        }

        [Fact]
        public void MariaDb_ShouldEmitDialectTableOptions()
        {
            var unit = TestSupport.ParseSingle(Body, false);

            var result = TestSupport.CompileWith("mariadb", unit, false, null);

            Assert.Contains("CREATE TABLE IF NOT EXISTS `useraccess`", result.Sql);
            Assert.Contains("ALTER TABLE `useraccess` ENGINE=MyISAM DEFAULT CHARSET=utf8 COLLATE=utf8_bin;", result.Sql);
        }
    }
}
