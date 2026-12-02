using System.Collections.Generic;
using System.Linq;

using DbChronicle.Compilation.Checks;
using DbChronicle.Models;
using DbChronicle.Parsing;
using Xunit;

namespace DbChronicle.Tests
{
    public class RawDdlSeedTests
    {
        private static List<ChangeUnit> ParseUnits(params string[] bodies)
        {
            var ids = new[]
            {
                "0000000000_baseline",
                "20261202_100000_a1",
                "20261202_110000_a2"
            };
            var directory = TestSupport.CreateMigrationsDirectory();
            var parser = new ChangeUnitParser(TestSupport.CreateConfig(false));
            var units = new List<ChangeUnit>();
            for (var i = 0; i < bodies.Length; i++)
            {
                units.Add(parser.Parse(TestSupport.WriteUnit(directory, ids[i], bodies[i])));
            }
            return units;
        }

        private const string RawSeedBody =
            "  <rawSql name=\"useraccess\">\n"
            + "    <sql dialect=\"mysql\">CREATE TABLE `useraccess` ("
            + "`id` bigint(20) NOT NULL AUTO_INCREMENT,"
            + "`loginname` varchar(255) NOT NULL,"
            + "`password` varchar(255) NOT NULL,"
            + "`isdeleted` tinyint(1) NOT NULL DEFAULT 0,"
            + "PRIMARY KEY (`id`) USING BTREE"
            + ") ENGINE=MyISAM DEFAULT CHARSET=utf8 COLLATE=utf8_bin ROW_FORMAT=DYNAMIC;</sql>\n"
            + "  </rawSql>";

        [Fact]
        public void RawSqlSeed_PopulatesStructureModel()
        {
            var units = ParseUnits(RawSeedBody);

            var model = new StructureModelBuilder("mysql", "5.7").Build(units, null);

            TableModel table;
            Assert.True(model.Tables.TryGetValue("useraccess", out table));
            Assert.Equal(4, table.Columns.Count);
            Assert.True(table.Columns.ContainsKey("id"));
            Assert.True(table.Columns.ContainsKey("loginname"));
            Assert.True(table.Columns.ContainsKey("password"));
            Assert.True(table.Columns.ContainsKey("isdeleted"));
        }

        [Fact]
        public void RawSqlSeed_ChainCheck_ColumnExistenceWorks()
        {
            var seed = RawSeedBody;

            var rawAlter =
                "  <rawSql name=\"useraccess\">\n"
                + "    <sql dialect=\"mysql\">ALTER TABLE `useraccess` ADD COLUMN ext VARCHAR(20) NULL;</sql>\n"
                + "  </rawSql>";

            var okModify =
                "  <table name=\"useraccess\" action=\"ALTER\">\n"
                + "    <column name=\"ext\" action=\"MODIFY\" type=\"String\" length=\"50\" nullable=\"true\"/>\n"
                + "  </table>";

            var badModify =
                "  <table name=\"useraccess\" action=\"ALTER\">\n"
                + "    <column name=\"no_such_col\" action=\"MODIFY\" type=\"String\" length=\"50\" nullable=\"true\"/>\n"
                + "  </table>";

            var ok = new ChangeChecker().Check(ParseUnits(seed, rawAlter, okModify), null, "mysql", "5.7");
            Assert.DoesNotContain(ok, x => x.Code != null && x.Code.StartsWith("E"));

            var bad = new ChangeChecker().Check(ParseUnits(seed, rawAlter, badModify), null, "mysql", "5.7");
            Assert.Contains(bad, x => x.Code != null && x.Code.StartsWith("E")
                && x.Message.Contains("no_such_col"));
        }
    }
}