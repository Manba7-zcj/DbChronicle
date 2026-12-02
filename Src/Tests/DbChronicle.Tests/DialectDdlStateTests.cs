using System.Collections.Generic;
using System.Linq;

using DbChronicle.Compilation.Checks;
using DbChronicle.Models;
using DbChronicle.Parsing;
using Xunit;

namespace DbChronicle.Tests
{
    public class DialectDdlStateTests
    {
        private static List<ChangeUnit> ParseUnits(params string[] bodies)
        {
            var ids = new[]
            {
                "00000000_000000_baseline",
                "20261201_100000_a1",
                "20261201_110000_a2",
                "20261201_120000_a3",
                "20261201_130000_a4"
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

        private static List<string> Codes(List<ChangeUnit> units, string dialect)
        {
            return new ChangeChecker().Check(units, null, dialect)
                .Select(x => x.Code)
                .ToList();
        }

        private const string CreateTable =
            "  <table name=\"t\" action=\"CREATE\">\n"
            + "    <column name=\"id\" action=\"ADD\" type=\"Int64\" nullable=\"false\" primaryKey=\"true\"/>\n"
            + "  </table>\n";

        private const string MyIsamRawSql =
            "  <rawSql name=\"t\">\n"
            + "    <sql dialect=\"mysql\">ALTER TABLE `t` ENGINE=MyISAM;</sql>\n"
            + "  </rawSql>";

        private const string InnoDbRawSql =
            "  <rawSql name=\"t\">\n"
            + "    <sql dialect=\"mysql\">ALTER TABLE `t` ENGINE=InnoDB;</sql>\n"
            + "  </rawSql>";

        private const string ForeignKeyBody =
            "  <table name=\"t\" action=\"ALTER\">\n"
            + "    <foreignKey action=\"ADD\" name=\"fk_self\" columns=\"id\" refTable=\"t\" refColumns=\"id\"/>\n"
            + "  </table>";

        [Fact]
        public void MySqlChain_MyIsamThenForeignKey_ShouldWarn()
        {
            var units = ParseUnits(CreateTable + MyIsamRawSql, ForeignKeyBody);

            Assert.Contains("W048", Codes(units, "mysql"));
        }

        [Fact]
        public void MySqlChain_InnoDbThenForeignKey_ShouldNotWarn()
        {
            var units = ParseUnits(CreateTable + InnoDbRawSql, ForeignKeyBody);

            Assert.DoesNotContain("W048", Codes(units, "mysql"));
        }

        [Fact]
        public void DdlState_ShouldFollowChainOrder()
        {
            var units = ParseUnits(
                CreateTable + MyIsamRawSql,
                ForeignKeyBody,
                InnoDbRawSql,
                ForeignKeyBody);

            Assert.Equal(1, Codes(units, "mysql").Count(x => x == "W048"));
        }

        [Fact]
        public void PgChain_ShouldSkipMySqlOnlyRawSql_Silently()
        {
            var units = ParseUnits(CreateTable + MyIsamRawSql, ForeignKeyBody);

            var codes = Codes(units, "postgresql");
            Assert.DoesNotContain("W047", codes);
            Assert.DoesNotContain("W048", codes);
        }

        [Fact]
        public void UnresolvableRawSql_ShouldWarn()
        {
            var units = ParseUnits(
                CreateTable
                + "  <rawSql name=\"t\">\n"
                + "    <sql dialect=\"mysql\">ALTER TABLE `t` FROBNICATE WIDGETS;</sql>\n"
                + "  </rawSql>");

            Assert.Contains("W047", Codes(units, "mysql"));
        }

        [Fact]
        public void AnyRawSqlWithUnknownStatement_ShouldWarnOnEveryDialect()
        {
            var units = ParseUnits(
                CreateTable
                + "  <rawSql name=\"t\">\n"
                + "    <sql dialect=\"any\">FOO BAR BAZ;</sql>\n"
                + "  </rawSql>");

            Assert.Contains("W047", Codes(units, "mysql"));
            Assert.Contains("W047", Codes(units, "postgresql"));
        }
    }
}
